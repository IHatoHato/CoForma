using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CoForma.MRUI
{
    /// <summary>
    /// Message bar behaviour (Figma "Frame 15"):
    /// <list type="bullet">
    /// <item>Tap the field: type with the Quest system keyboard (PC keyboard in the Editor).</item>
    /// <item>Tap "+": a tray of your wall points springs open above the bar; tap chips to attach several.</item>
    /// <item>The blue button turns into a send arrow when there is something to send; sending posts a message card
    /// above the bar with "Track The Marks →" and one chip per attached point (tap a chip: track that point).</item>
    /// </list>
    /// Everything is laid out in Figma frame coordinates (1 px = 1 mm) inside the message toolbar group.
    /// </summary>
    [AddComponentMenu("CoForma/UI/Message Composer")]
    public class MessageComposer : MonoBehaviour
    {
        [Header("Scene refs")]
        public BackTraceUIController controller;
        public WallPointManager points;
        public RectTransform layer;              // full-frame group the tray / cards are created in
        public RayButton fieldButton, plusButton, sendButton;
        public Text fieldText;
        public CanvasGroup placeholder;
        public Transform plusIcon;
        public CanvasGroup voiceIcon, sendIcon;
        public Image badge; public Text badgeText; public CanvasGroup badgeGroup;

        [Header("Look")]
        public Font font;
        public Material shapeMat, glassMat, textMat;
        public string author = "Soy Guo", authorInitials = "SG";
        public string placeholderText = "Message All";
        public Rect barRect = new Rect(2157, 1473, 572, 96);
        public float listBottom = 1440f, listTop = 520f, listX = 2213f;

        class Chip { public WallPoint point; public RectTransform root; public FigmaRect fill; public Text label; public Text initial; public bool selected; public Spring pop; }
        class Card { public RectTransform root; public CanvasGroup group; public float height; public Spring y; public Spring a; public bool dying; }

        string m_Text = "";
        TouchScreenKeyboard m_Keyboard;
        bool m_Typing;
        readonly List<Chip> m_Chips = new List<Chip>();
        readonly HashSet<WallPoint> m_Selected = new HashSet<WallPoint>();
        readonly List<Card> m_Cards = new List<Card>();
        int m_Skip;
        RectTransform m_HistoryControls;
        Text m_PageLabel;
        RectTransform m_Tray; CanvasGroup m_TrayGroup; FigmaRect m_TrayGlass; Text m_TrayEmpty;
        Spring m_TraySpring = new Spring(0.4f, 0.8f, 0f);
        Spring m_PlusRot = new Spring(0.35f, 0.75f, 0f);
        Spring m_Send = new Spring(0.3f, 0.85f, 0f);
        Spring m_Badge = new Spring(0.3f, 0.6f, 0f);
        Spring m_ListAlpha = new Spring(0.35f, 1f, 1f);
        RectTransform m_List; CanvasGroup m_ListGroup;
        bool m_TrayOpen;

        void Start()
        {
            if (fieldButton) fieldButton.onClick.AddListener(StartTyping);
            if (plusButton) plusButton.onClick.AddListener(() => SetTray(!m_TrayOpen));
            if (sendButton) sendButton.onClick.AddListener(Send);
            if (points) points.PointsChanged += RebuildChips;

            m_List = NewGroup("Messages", layer);
            m_ListGroup = m_List.gameObject.AddComponent<CanvasGroup>();
            m_HistoryControls = NewGroup("Room history", m_List);
            for (int i=0;i<2;i++)
            {
                int step = i==0 ? 1 : -1;
                float y = listBottom - 232 + i*156;
                var bg = NewRect("History",m_HistoryControls,listX-92,y,76,76,
                    new Color(.09f,.13f,.17f,.9f),38,shapeMat);
                var col = bg.gameObject.AddComponent<BoxCollider>();
                col.isTrigger = true;
                col.size = new Vector3(76,76,16);
                col.center = new Vector3(38,-38,0);
                var button = bg.gameObject.AddComponent<RayButton>();
                button.onClick.AddListener(() =>
                {
                    m_Skip = Mathf.Clamp(m_Skip+step,0,Mathf.Max(0,m_Cards.Count-1));
                    LayoutCards(false);
                });
                NewText("Direction",bg.transform,0,0,76,76,34,Color.white,TextAnchor.MiddleCenter).text = step>0?"↑":"↓";
            }
            m_PageLabel = NewText("Position",m_HistoryControls,listX-101,listBottom-154,94,74,23,Color.white,TextAnchor.MiddleCenter);
            m_HistoryControls.gameObject.SetActive(false);
            BuildTray();
            RebuildChips();
            RefreshField();
            m_Badge.Snap(0f);
        }

        void OnDestroy()
        {
            if (points) points.PointsChanged -= RebuildChips;
            WallPointManager.InputBlocked = false;
        }

        // ------------------------------------------------------------------ typing

        void StartTyping()
        {
            m_Typing = true;
            WallPointManager.InputBlocked = true;
            if (TouchScreenKeyboard.isSupported)
                m_Keyboard = TouchScreenKeyboard.Open(m_Text, TouchScreenKeyboardType.Default, false, true, false, false, placeholderText);
        }

        void StopTyping()
        {
            m_Typing = false;
            WallPointManager.InputBlocked = false;
            if (m_Keyboard != null) { m_Keyboard.active = false; m_Keyboard = null; }
        }

        void SetText(string t)
        {
            m_Text = t ?? "";
            if (points && points.RoomChat && m_Text.Length > 1024) m_Text = m_Text.Substring(0,1024);
            RefreshField();
        }

        void RefreshField()
        {
            bool empty = string.IsNullOrEmpty(m_Text);
            if (placeholder) placeholder.alpha = empty ? 1f : 0f;
            if (fieldText)
            {
                fieldText.text = m_Text;
                // Keep the end of long messages visible in the single-line field.
                fieldText.alignment = fieldText.preferredWidth > fieldText.rectTransform.rect.width ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
            }
        }

        bool HasContent => !string.IsNullOrWhiteSpace(m_Text) || m_Selected.Count > 0;

        // ------------------------------------------------------------------ attach tray

        void SetTray(bool open)
        {
            m_TrayOpen = open;
            m_TraySpring.target = open ? 1f : 0f;
            m_PlusRot.target = open ? 1f : 0f;
            if (open) RebuildChips();
        }

        void BuildTray()
        {
            m_Tray = NewGroup("AttachTray", layer);
            m_TrayGroup = m_Tray.gameObject.AddComponent<CanvasGroup>();
            m_TrayGlass = NewRect("Glass", m_Tray, 0, 0, 10, 10, Color.white, 36, glassMat);
            m_TrayEmpty = NewText("Empty", m_Tray, 0, 0, 600, 60, 26, new Color(1, 1, 1, 0.85f), TextAnchor.MiddleLeft);
            m_TrayEmpty.text = "No marks yet. Aim at a surface and hold the trigger to add one.";
        }

        void RebuildChips()
        {
            foreach (var c in m_Chips) if (c.root) Destroy(c.root.gameObject);
            m_Chips.Clear();
            m_Selected.RemoveWhere(p => p == null);
            if (points == null || m_Tray == null) return;

            // Your own points, newest last.
            var mine = new List<WallPoint>();
            foreach (var p in points.ChatPoints)
                if (p != null && (points.RoomChat || string.IsNullOrEmpty(p.author) || p.author == author)) mine.Add(p);
            m_Selected.IntersectWith(mine);

            const float padX = 14f, padY = 12f, gap = 10f, chipH = 56f;
            float maxW = barRect.width + 120f; // tray may reach over the round button area
            float x = padX, y = padY, rowW = 0f;
            foreach (var p in mine)
            {
                var chip = MakeChip(m_Tray, p, chipH, out float w);
                if (x + w > maxW - padX && x > padX) { x = padX; y += chipH + gap; }
                Place(chip.root, x, y, w, chipH);
                x += w + gap;
                rowW = Mathf.Max(rowW, x - gap + padX);
                chip.selected = m_Selected.Contains(p);
                StyleChip(chip);
                m_Chips.Add(chip);
            }
            bool empty = mine.Count == 0;
            m_TrayEmpty.gameObject.SetActive(empty);
            float trayW = empty ? 640f : Mathf.Max(rowW, 200f);
            float trayH = empty ? 80f : y + chipH + padY;
            Place(m_TrayEmpty.rectTransform, 24, 10, 600, 60);
            // Tray sits right above the search field, left-aligned with it.
            // Pivot at the bottom-left so the open/close spring grows the tray up out of the bar.
            m_Tray.anchorMin = m_Tray.anchorMax = new Vector2(0, 1);
            m_Tray.pivot = new Vector2(0, 0);
            m_Tray.sizeDelta = new Vector2(trayW, trayH);
            m_Tray.anchoredPosition = new Vector2(barRect.x, -(barRect.y - 16f));
            Place(m_TrayGlass.rectTransform, 0, 0, trayW, trayH);
            m_TrayGlass.radius = Mathf.Min(36f, trayH * 0.5f);
            UpdateBadge();
        }

        Chip MakeChip(RectTransform parent, WallPoint p, float h, out float width)
        {
            var go = new GameObject("Chip_" + p.pointName, typeof(RectTransform)) { layer = 5 };
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            var chip = new Chip { point = p, root = rt, pop = new Spring(0.3f, 0.55f, 1f) };
            float marker = h - 12f;
            var nameT = NewText("Name", rt, 0, 0, 10, h, 24, Color.white, TextAnchor.MiddleLeft);
            nameT.text = p.pointName;
            float nameW = Mathf.Ceil(nameT.preferredWidth);
            width = 8f + marker + 10f + nameW + 18f;

            chip.fill = NewRect("Fill", rt, 0, 0, width, h, Color.white, h * 0.5f, shapeMat);
            chip.fill.transform.SetAsFirstSibling();
            NewRect("Marker", rt, 8, 6, marker, marker, new Color(1, 1, 1, 0.8f), marker * 0.5f, shapeMat);
            var inner = NewRect("MarkerShade", rt, 8, 6, marker, marker, new Color(0, 0, 0, 0.22f), marker * 0.5f, shapeMat);
            inner.mode = FigmaRect.ShapeMode.InnerShadow; inner.offset = new Vector2(3, 3); inner.blur = 6; inner.gammaAlphaFix = true;
            chip.initial = NewText("Initial", rt, 8, 6, marker, marker, 24, new Color(0.2f, 0.2f, 0.2f), TextAnchor.MiddleCenter);
            chip.initial.fontStyle = FontStyle.Bold;
            chip.initial.text = WallPoint.InitialOf(p.pointName);
            nameT.transform.SetAsLastSibling();
            Place(nameT.rectTransform, 8f + marker + 10f, 0, nameW + 4f, h);
            chip.label = nameT;

            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(width, h, 20f);
            col.center = new Vector3(width * 0.5f, -h * 0.5f, 0f);
            var btn = go.AddComponent<RayButton>();
            btn.visual = rt;
            btn.hoverScale = 1.04f;
            btn.onClick.AddListener(() => ToggleChip(chip));
            rt.pivot = new Vector2(0, 1);
            return chip;
        }

        void ToggleChip(Chip c)
        {
            c.selected = !c.selected;
            if (points && points.RoomChat && m_Selected.Count >= 32) c.selected = false;
            if (c.selected) m_Selected.Add(c.point); else m_Selected.Remove(c.point);
            c.pop.velocity += c.selected ? 3f : -2f;
            StyleChip(c);
            UpdateBadge();
        }

        static void StyleChip(Chip c)
        {
            // Selected: solid light chip with dark text (iOS selected token); otherwise clear glass chip.
            c.fill.color = c.selected ? new Color(1f, 1f, 1f, 0.92f) : new Color(217 / 255f, 217 / 255f, 217 / 255f, 0.2f);
            c.label.color = c.selected ? new Color(0.1f, 0.1f, 0.1f) : new Color(1f, 1f, 1f, 0.92f);
        }

        void UpdateBadge()
        {
            int n = m_Selected.Count;
            if (badgeText) badgeText.text = n.ToString();
            m_Badge.target = n > 0 ? 1f : 0f;
            if (n > 0) m_Badge.velocity += 2f;
        }

        // ------------------------------------------------------------------ send / message cards

        void TrackMark(WallPoint target)
        {
            if (!target) return;
            if (points && points.RoomChat && !points.SharedSurface) SessionRoleManager.Instance.ToggleWim();
            if (TrackingController.Instance) TrackingController.Instance.Toggle(target);
            else target.Pulse();
        }

        void Send()
        {
            if (!HasContent) { StartTyping(); return; }
            var attached = new List<WallPoint>();
            foreach (var p in points ? points.ChatPoints : (IReadOnlyList<WallPoint>)new WallPoint[0])
                if (p != null && m_Selected.Contains(p)) attached.Add(p);
            string text = string.IsNullOrWhiteSpace(m_Text)
                ? (attached.Count == 1 ? "I marked a point." : "I marked " + attached.Count + " points.")
                : m_Text.Trim();
            if (points && points.RoomChat) points.SendChat(text, attached);
            else PostCard(text, attached);

            StopTyping();
            SetText("");
            m_Selected.Clear();
            foreach (var c in m_Chips) { c.selected = false; StyleChip(c); }
            UpdateBadge();
            SetTray(false);
        }

        internal void ClearCards()
        {
            if (m_Typing) StopTyping();
            foreach (var card in m_Cards) if (card.root) Destroy(card.root.gameObject);
            m_Cards.Clear();
            m_Skip = 0;
            if (m_HistoryControls) m_HistoryControls.gameObject.SetActive(false);
            m_Selected.Clear();
            m_Text = "";
            RefreshField();
            RebuildChips();
        }

        internal void PostCard(string text, List<WallPoint> attached, string sender = null)
        {
            const float cardW = 672f, textW = 639f, pad = 23f, chipH = 50f;
            var root = NewGroup("Message", m_List);
            root.anchorMin = root.anchorMax = new Vector2(0, 1);
            root.pivot = new Vector2(0, 1);
            var group = root.gameObject.AddComponent<CanvasGroup>();

            var body = NewText("Text", root, 63 + pad, 25, textW, 10, 25, Color.white, TextAnchor.UpperLeft);
            body.lineSpacing = 1.15f; // Figma: 25 px text on ~35 px lines
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            body.supportRichText = false;
            body.text = text;
            float textH = Mathf.Ceil(body.preferredHeight); // wraps at the 639 px text width
            textH = Mathf.Max(textH, 34f);
            Place(body.rectTransform, 63 + pad, 25, textW, textH);

            float h = 25f + textH + 25f;
            var chipsRoot = NewGroup("Marks", root);
            if (attached.Count > 0)
            {
                // "Track The Marks →" then the chips, right-aligned like the Figma card, wrapping if needed.
                var label = NewText("Track", chipsRoot, 0, 0, 260, chipH, 24, new Color(0.18f, 0.18f, 0.18f), TextAnchor.MiddleLeft);
                label.text = "Track The Marks →";
                float labelW = Mathf.Ceil(label.preferredWidth);
                var made = new List<(RectTransform rt, float w)>();
                foreach (var p in attached)
                {
                    var chip = MakeTrackChip(chipsRoot, p, chipH, out float w);
                    made.Add((chip, w));
                }
                float right = 63 + cardW - 10f, x = right;
                // Greedy rows from the end so the last chips sit on the bottom-right.
                var rows = new List<List<int>>();
                var row = new List<int>(); float rowW = 0f;
                float avail = cardW - 20f;
                for (int i = 0; i < made.Count; i++)
                {
                    float need = made[i].w + (row.Count > 0 ? 10f : 0f);
                    float limit = rows.Count == 0 ? avail - labelW - 30f : avail;
                    if (row.Count > 0 && rowW + need > limit) { rows.Add(row); row = new List<int>(); rowW = 0f; need = made[i].w; }
                    row.Add(i); rowW += need;
                }
                rows.Add(row);
                float top = 25f + textH + 15f;
                for (int r = 0; r < rows.Count; r++)
                {
                    float rw = 0f;
                    foreach (int i in rows[r]) rw += made[i].w + 10f;
                    rw -= 10f;
                    x = right - rw;
                    float ry = top + r * (chipH + 10f);
                    if (r == 0) Place((RectTransform)label.transform, x - 30f - labelW, ry, labelW + 4f, chipH);
                    foreach (int i in rows[r]) { Place(made[i].rt, x, ry, made[i].w, chipH); x += made[i].w + 10f; }
                }
                h = top + rows.Count * (chipH + 10f);
                // The "Track The Marks →" label itself tracks the first attached point.
                var lrt = (RectTransform)label.transform;
                var lcol = label.gameObject.AddComponent<BoxCollider>();
                lcol.isTrigger = true;
                lcol.size = new Vector3(lrt.sizeDelta.x, chipH, 20f);
                lcol.center = new Vector3(lrt.sizeDelta.x * 0.5f, -chipH * 0.5f, 0f);
                var lbtn = label.gameObject.AddComponent<RayButton>();
                lbtn.hoverScale = 1.04f;
                var first = attached[0];
                lbtn.onClick.AddListener(() => TrackMark(first));
            }

            var card = NewRect("Card", root, 63, 0, cardW, h, Color.white, 37.6f, glassMat);
            card.transform.SetAsFirstSibling();
            // Author avatar (Figma: rgba(186,236,255,0.43) disc, white initials).
            NewRect("Avatar", root, 0, 2, 52, 52, new Color(186 / 255f, 236 / 255f, 1f, 0.43f), 26, shapeMat);
            var ini = NewText("Initials", root, 0, 2, 52, 52, 24, Color.white, TextAnchor.MiddleCenter);
            ini.text = sender ?? authorInitials;

            var c = new Card { root = root, group = group, height = h, y = new Spring(0.45f, 0.82f, 0f), a = new Spring(0.35f, 1f, 0f) };
            m_Cards.Add(c);
            if (sender != null && m_Cards.Count > 50)
            {
                Destroy(m_Cards[0].root.gameObject);
                m_Cards.RemoveAt(0);
            }
            m_Skip = 0;
            LayoutCards(true);
        }

        RectTransform MakeTrackChip(RectTransform parent, WallPoint p, float h, out float width)
        {
            var go = new GameObject("Mark_" + p.pointName, typeof(RectTransform)) { layer = 5 };
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
            float marker = 38.6f;
            var nameT = NewText("Name", rt, 0, 0, 10, h, 22, new Color(1, 1, 1, 0.9f), TextAnchor.MiddleLeft);
            nameT.text = p.pointName;
            float nameW = Mathf.Ceil(nameT.preferredWidth);
            width = 6f + marker + 9f + nameW + 14f;
            NewRect("Fill", rt, 0, 0, width, h, new Color(217 / 255f, 217 / 255f, 217 / 255f, 0.2f), 25, shapeMat).transform.SetAsFirstSibling();
            NewRect("Marker", rt, 6, 5.7f, marker, marker, new Color(1, 1, 1, 0.35f), marker * 0.5f, shapeMat);
            var inner = NewRect("MarkerShade", rt, 6, 5.7f, marker, marker, new Color(0, 0, 0, 0.25f), marker * 0.5f, shapeMat);
            inner.mode = FigmaRect.ShapeMode.InnerShadow; inner.offset = new Vector2(4.4f, 4.4f); inner.blur = 8.75f; inner.gammaAlphaFix = true;
            var ini = NewText("Initial", rt, 6, 5.7f, marker, marker, 26, new Color(0.345f, 0.345f, 0.345f), TextAnchor.MiddleCenter);
            ini.text = WallPoint.InitialOf(p.pointName);
            nameT.transform.SetAsLastSibling();
            Place(nameT.rectTransform, 6f + marker + 9f, 0, nameW + 4f, h);

            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(width, h, 20f);
            col.center = new Vector3(width * 0.5f, -h * 0.5f, 0f);
            var btn = go.AddComponent<RayButton>();
            btn.visual = rt;
            btn.hoverScale = 1.05f;
            var target = p;
            // Tap: start tracking this point (tap again to stop); without a tracker it just pulses.
            btn.onClick.AddListener(() => TrackMark(target));
            return rt;
        }

        // Newest card sits on the bar; older ones move up; cards beyond the top fade out.
        void LayoutCards(bool newCard)
        {
            float bottom = listBottom;
            bool room = points && points.RoomChat;
            m_HistoryControls.gameObject.SetActive(room && m_Cards.Count>1);
            m_PageLabel.text = (m_Cards.Count-m_Skip) + "/" + m_Cards.Count;
            for (int i = m_Cards.Count - 1; i >= 0; i--)
            {
                var c = m_Cards[i];
                if (room)
                {
                    bool current = i == m_Cards.Count-1-m_Skip;
                    bool show = current || (i < m_Cards.Count-1-m_Skip && bottom-c.height >= listTop);
                    c.root.gameObject.SetActive(show);
                    if (!show) continue;
                    float scale = Mathf.Min(1f,(listBottom-listTop)/c.height);
                    c.root.localScale = Vector3.one * scale;
                    bottom -= c.height * scale;
                    if (!newCard || current) c.y.Snap(bottom+(newCard ? 24 : 0));
                    c.y.target = bottom;
                    c.a.target = 1;
                    bottom -= 20;
                    continue;
                }
                float top = bottom - c.height;
                if (newCard && i == m_Cards.Count - 1) c.y.Snap(top + 40f); // rises into place
                c.y.target = top;
                bool fits = top >= listTop;
                if (!fits) c.dying = true;
                c.a.target = c.dying ? 0f : 1f;
                bottom = top - 20f;
            }
        }

        // ------------------------------------------------------------------ frame update

        void Update()
        {
            float dt = Time.deltaTime;
            bool barOpen = controller == null || controller.ToolbarOpen;
            if (!barOpen)
            {
                if (m_TrayOpen) SetTray(false);
                if (m_Typing) StopTyping();
            }

            // Keyboard
            if (m_Typing)
            {
                if (m_Keyboard != null)
                {
                    if (m_Keyboard.text != m_Text) SetText(m_Keyboard.text);
                    var st = m_Keyboard.status;
                    if (st == TouchScreenKeyboard.Status.Done) { StopTyping(); }
                    else if (st == TouchScreenKeyboard.Status.Canceled || st == TouchScreenKeyboard.Status.LostFocus) StopTyping();
                }
#if ENABLE_INPUT_SYSTEM // PC keyboard: Editor and desktop simulation (and a Bluetooth keyboard on Quest)
                else EditorTyping();
#endif
            }

            // Tray
            float t = m_TraySpring.Step(dt);
            if (m_TrayGroup)
            {
                m_TrayGroup.alpha = Mathf.Clamp01(t);
                m_Tray.gameObject.SetActive(t > 0.001f || m_TrayOpen);
                m_Tray.localScale = new Vector3(Mathf.LerpUnclamped(0.92f, 1f, t), Mathf.LerpUnclamped(0.6f, 1f, t), 1f);
            }
            foreach (var c in m_Chips) { float s = c.pop.Step(dt); if (c.root) c.root.localScale = Vector3.one * s; c.pop.target = 1f; }
            if (plusIcon) plusIcon.localRotation = Quaternion.Euler(0, 0, -45f * m_PlusRot.Step(dt));

            // Send arrow vs waveform
            m_Send.target = HasContent ? 1f : 0f;
            float sv = m_Send.Step(dt);
            if (voiceIcon) { voiceIcon.alpha = 1f - Mathf.Clamp01(sv); voiceIcon.transform.localScale = Vector3.one * (1f - 0.4f * Mathf.Clamp01(sv)); }
            if (sendIcon) { sendIcon.alpha = Mathf.Clamp01(sv); sendIcon.transform.localScale = Vector3.one * (0.6f + 0.4f * sv); }

            float b = m_Badge.Step(dt);
            if (badgeGroup) { badgeGroup.alpha = Mathf.Clamp01(b); badgeGroup.transform.localScale = Vector3.one * Mathf.Max(0.01f, b); }

            // Message cards (hidden while the bar is collapsed into the chat button)
            m_ListAlpha.target = barOpen ? 1f : 0f;
            float la = m_ListAlpha.Step(dt);
            if (m_ListGroup) { m_ListGroup.alpha = Mathf.Clamp01(la); m_List.gameObject.SetActive(la > 0.001f); }
            for (int i = m_Cards.Count - 1; i >= 0; i--)
            {
                var c = m_Cards[i];
                float y = c.y.Step(dt), a = c.a.Step(dt);
                c.root.anchoredPosition = new Vector2(listX, -y);
                c.group.alpha = Mathf.Clamp01(a);
                if (c.dying && a < 0.01f) { Destroy(c.root.gameObject); m_Cards.RemoveAt(i); }
            }
        }

#if ENABLE_INPUT_SYSTEM // PC keyboard: Editor and desktop simulation (and a Bluetooth keyboard on Quest)
        bool m_Hooked;
        void OnEnable() { if (Keyboard.current != null && !m_Hooked) { Keyboard.current.onTextInput += OnChar; m_Hooked = true; } }
        void OnDisable() { if (Keyboard.current != null && m_Hooked) { Keyboard.current.onTextInput -= OnChar; m_Hooked = false; } }
        void OnChar(char ch) { if (m_Typing && m_Keyboard == null && !char.IsControl(ch)) SetText(m_Text + ch); }
        void EditorTyping()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.backspaceKey.wasPressedThisFrame && m_Text.Length > 0) SetText(m_Text.Substring(0, m_Text.Length - 1));
            if (kb.enterKey.wasPressedThisFrame) Send();
            if (kb.escapeKey.wasPressedThisFrame) StopTyping();
        }
#endif

        // ------------------------------------------------------------------ tiny UI factory (Figma coordinates)

        static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            // Children of a top-left anchored parent: anchor/pivot top-left, y down.
            rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0, 1);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, -y);
        }

        static RectTransform NewGroup(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = 5 };
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
            rt.sizeDelta = Vector2.zero;
            rt.anchoredPosition = Vector2.zero;
            return rt;
        }

        FigmaRect NewRect(string name, Transform parent, float x, float y, float w, float h, Color c, float radius, Material mat)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = 5 };
            go.transform.SetParent(parent, false);
            Place((RectTransform)go.transform, x, y, w, h);
            var fr = go.AddWorldGraphic<FigmaRect>();
            fr.material = mat;
            fr.color = c;
            fr.radius = radius;
            fr.raycastTarget = false;
            return fr;
        }

        Text NewText(string name, Transform parent, float x, float y, float w, float h, int size, Color c, TextAnchor anchor)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = 5 };
            go.transform.SetParent(parent, false);
            Place((RectTransform)go.transform, x, y, w, h);
            var t = go.AddWorldGraphic<Text>();
            t.font = font;
            t.fontSize = size;
            t.color = c;
            t.alignment = anchor;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = false;
            t.raycastTarget = false;
            if (textMat) t.material = textMat;
            return t;
        }
    }
}
