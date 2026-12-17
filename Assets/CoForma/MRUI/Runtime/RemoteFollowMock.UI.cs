using System;
using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    public sealed partial class RemoteFollowMock
    {
        static readonly Color Red = new Color32(255, 70, 70, 255);
        static readonly Color Blue = new Color32(0, 136, 255, 255);
        static readonly Color Light = new Color32(232, 232, 232, 255);
        const float MarkedFeedbackTime = .45f;

        Material m_Shape, m_CardMaterial;
        Font m_Font;
        Transform m_Canvas;
        Vector3 m_OriginalCanvasScale;
        GameObject m_OriginalParticipants;
        RayButton m_ModeExit;
        Text m_ModeExitLabel, m_PeerName, m_PeerInitials;
        CanvasGroup m_OriginalLocation, m_FollowStatus, m_SplitButton;
        RectTransform m_Participants;
        CanvasGroup m_FollowContent, m_MarkStatus, m_Selected;
        FigmaRect m_StatusGlass, m_MarkProgressFill;
        RayButton m_EditButton;
        Text m_MarkIcon, m_MarkTitle, m_MarkInstruction, m_SelectedIcon, m_SelectedTitle;
        Spring m_ExpandCard = new Spring(0.53f, 0.86f);
        Spring m_SelectCard = new Spring(0.44f, 0.92f);
        float m_MarkedFeedbackUntil;
        WallPoint m_HeaderPreview;

        bool BuildUI()
        {
            var canvas = m_Window.GetComponentInChildren<Canvas>();
            var topBar = m_Window.topBar;
            if (!canvas || !topBar || !m_Points.popup || !m_Points.popup.title) return false;

            var participants = canvas.transform.Find("RemoteParticipants");
            var locationGlass = topBar.transform.Find("LocationCard_Glass");
            var normal = topBar.transform.Find("CardNormal");
            if (!participants || !locationGlass || !normal) return false;
            m_Canvas = canvas.transform;
            m_OriginalCanvasScale = m_Canvas.localScale;
            m_CompactMiniature = canvas.transform.Find("MiniaturePanel");
            m_CompactToolbar = canvas.transform.Find("MessageToolbar");
            m_OriginalParticipants = participants.gameObject;
            m_PeerName = normal.Find("LocationCard_UserName").GetComponent<Text>();
            m_PeerInitials = normal.Find("LocationCard_UserInitials").GetComponent<Text>();
            m_Font = m_Points.popup.title.font;
            m_Shape = m_Window.resizeRoot.GetComponentInChildren<FigmaRect>().material;
            m_CardMaterial = locationGlass.GetComponent<FigmaRect>().material;

            m_Participants = Frame("Remote Collaborators", canvas.transform);
            BuildLiveTiles();
            m_Participants.gameObject.SetActive(false);

            // Frame 31: the exit stays above the location card, independent of the miniature.
            var exit = new Rect(1316, 118, 313, 74);
            m_ModeExit = Button("Mode Exit", canvas.transform, exit, ExitMode);
            var bounds = new Rect(Vector2.zero, exit.size);
            Shape("Glass", m_ModeExit.transform, bounds, new Color32(138, 138, 138, 89), 37);
            m_ModeExitLabel = Label("Label", m_ModeExit.transform, bounds, "", 36, Red, TextAnchor.MiddleCenter);
            RefreshModeExit(m_Session.InWim);

            BuildHeader(topBar.transform, locationGlass, normal);
            BuildPointOverlays(canvas.transform);
            ResetAnimation();
            return true;
        }

        void ExitMode()
        {
            if (IsFollowing) StopFollowing();
            else if (m_Session.InWim) m_Session.ToggleWim();
        }

        void RefreshModeExit(bool inWim)
        {
            m_ModeExitLabel.text = inWim ? "Exit WIM" : "Stop Following";
            m_ModeExit.gameObject.SetActive(IsFollowing || inWim);
            if (m_WimEntry) m_WimEntry.SetActive(!inWim);
        }

        // Keep edge controls reachable across Quest and narrower desktop Game View aspect ratios.
        void FitWindow()
        {
            var eye = m_Session.eye;
            if (!eye) return;
            var projection = eye.projectionMatrix;
            float width = 2f * m_Window.viewDistance / Mathf.Abs(projection.m00);
            float height = 2f * m_Window.viewDistance / Mathf.Abs(projection.m11);
            float fit = Mathf.Min(width / (BackTraceUIController.FrameW * m_OriginalCanvasScale.x),
                height / (BackTraceUIController.FrameH * m_OriginalCanvasScale.y));
            var scale = m_OriginalCanvasScale * Mathf.Min(1f, .96f * fit);
            if (m_Canvas.localScale != scale) m_Canvas.localScale = scale;
        }

        void NamePill(Transform parent, Rect rect, string name, string initials, Color color)
        {
            var bg = Shape(name, parent, rect, Light, 13);
            Shape("Avatar", bg.transform, new Rect(2, 2, 21, 21), color, 11);
            Label("Initials", bg.transform, new Rect(2, 2, 21, 21), initials, 10, Color.white, TextAnchor.MiddleCenter);
            Label("Name", bg.transform, new Rect(28, 0, rect.width - 29, 25), name, 15, new Color32(86, 86, 86, 255));
        }

        void BuildHeader(Transform parent, Transform originalGlass, Transform normal)
        {
            var location = Frame("Location Status", parent);
            location.SetSiblingIndex(originalGlass.GetSiblingIndex());
            originalGlass.SetParent(location, false);
            normal.SetParent(location, false);
            var tracking = parent.Find("CardTracking");
            if (tracking) tracking.SetParent(location, false);
            m_OriginalLocation = location.gameObject.AddComponent<CanvasGroup>();

            var root = Frame("Follow Status", parent);
            root.SetSiblingIndex(location.GetSiblingIndex() + 1);
            var split = parent.Find("LocationCard_SplitButton");
            var splitIcon = parent.Find("LocationCard_SplitIcon");
            if (split && splitIcon)
            {
                // The background and glyph share a fade while the card displays point status.
                var group = Frame("Location Split", parent);
                group.SetSiblingIndex(split.GetSiblingIndex());
                split.SetParent(group, false);
                splitIcon.SetParent(group, false);
                m_SplitButton = group.gameObject.AddComponent<CanvasGroup>();
            }
            m_FollowStatus = root.gameObject.AddComponent<CanvasGroup>();
            Shape("Status Glass", root, new Rect(1246, 227, 500, 84), Color.white, 42, m_CardMaterial);

            m_FollowContent = Frame("Following", root).gameObject.AddComponent<CanvasGroup>();
            Label("Location", m_FollowContent.transform, new Rect(1274, 239, 380, 33), "Minhou Hall, Fuzhou ›", 24, Color.white);
            Label("Following", m_FollowContent.transform, new Rect(1274, 269, 100, 34), "Following", 20, new Color32(199, 199, 204, 255));
            NamePill(m_FollowContent.transform, new Rect(1372, 277, 103, 25), SessionRoleManager.SiteName, SessionRoleManager.SiteInitials, new Color32(137, 223, 255, 255));

            // Marking feedback stays visible when an expanded miniature hides the regular top bar.
            m_MarkStatus = Frame("Mark Status", m_Canvas).gameObject.AddComponent<CanvasGroup>();
            m_StatusGlass = Shape("Status Glass", m_MarkStatus.transform, new Rect(1246, 227, 500, 84), Color.white, 42, m_CardMaterial);
            Shape("Badge", m_MarkStatus.transform, new Rect(1268, 249, 46, 46), new Color(1f, 1f, 1f, .56f), 23);
            m_MarkIcon = Label("Icon", m_MarkStatus.transform, new Rect(1268, 249, 46, 46), "", 30, Color.white, TextAnchor.MiddleCenter);
            m_MarkTitle = Label("Title", m_MarkStatus.transform, new Rect(1323, 249, 385, 36), "", 24, Color.white);
            m_MarkInstruction = Label("Instruction", m_MarkStatus.transform, new Rect(1323, 287, 387, 45),
                "Keep holding to mark this point.", 16, Light, TextAnchor.UpperLeft, wrap: true);
            Shape("Track", m_MarkStatus.transform, new Rect(1281, 345, 430, 7), new Color(.8f, .8f, .8f, .6f), 4);
            m_MarkProgressFill = Shape("Progress", m_MarkStatus.transform, new Rect(1281, 345, 1, 7), Blue, 4);

            m_Selected = Frame("Selected Point", root).gameObject.AddComponent<CanvasGroup>();
            Shape("Badge", m_Selected.transform, new Rect(1268, 249, 46, 46), new Color(1f, 1f, 1f, .56f), 23);
            m_SelectedIcon = Label("Icon", m_Selected.transform, new Rect(1268, 249, 46, 46), "", 30, Color.white, TextAnchor.MiddleCenter);
            m_SelectedTitle = Label("Title", m_Selected.transform, new Rect(1331, 246, 380, 32), "", 24, Color.white);
            m_SelectedTitle.horizontalOverflow = HorizontalWrapMode.Wrap;
            m_SelectedTitle.verticalOverflow = VerticalWrapMode.Truncate;
            Label("Author", m_Selected.transform, new Rect(1331, 275, 380, 22), "marked by you", 14, Light);
            m_EditButton = Button("Open Selected Point", m_Selected.transform, new Rect(1246, 327, 500, 47), () => ShowPointDetails(m_Point));
            Shape("Hint Glass", m_EditButton.transform, new Rect(0, 0, 500, 47), Color.white, 24, m_CardMaterial);
            Label("Hint", m_EditButton.transform, new Rect(0, 0, 500, 47), PointHint, 24, Color.white, TextAnchor.MiddleCenter);
        }

        void RefreshLabels()
        {
            var point = m_Point;
            if (!point) return;
            string title = point.pointName;
            string initial = WallPoint.MarkerLabel(title);
            m_SelectedIcon.text = initial;
            m_SelectedTitle.text = title;
        }

        void ResetAnimation()
        {
            m_MarkedFeedbackUntil = 0f;
            m_HeaderPreview = null;
            m_ExpandCard.Snap(0f);
            m_SelectCard.Snap(0f);
            AnimateHeader(0f);
        }

        void ShowMarkCompleted(WallPoint point)
        {
            m_MarkedFeedbackUntil = Time.unscaledTime + MarkedFeedbackTime;
            m_MarkIcon.text = "✓";
            m_MarkTitle.text = point.pointName + " Marked";
            m_MarkInstruction.enabled = false;
        }

        void AnimateHeader(float dt)
        {
            bool liveHold = FollowingLive && m_MarkStep != MarkStep.Idle;
            var preview = liveHold ? m_AimPoint : m_Points.PlacementPreview;
            bool holding = preview != null;
            if (holding && preview != m_HeaderPreview)
            {
                m_MarkedFeedbackUntil = 0f;
                m_MarkIcon.text = liveHold ? "+" : WallPoint.MarkerLabel(preview.pointName);
                m_MarkTitle.text = liveHold || string.IsNullOrEmpty(preview.pointName) ? "Marking Point" : "Marking " + preview.pointName;
                m_MarkInstruction.enabled = true;
                if (!liveHold) m_MarkInstruction.text = "Keep holding to mark this point.";
            }
            if (liveHold) m_MarkInstruction.text = m_MarkHint.text;
            m_HeaderPreview = preview;
            bool showMarkStatus = holding || Time.unscaledTime < m_MarkedFeedbackUntil;
            bool selected = IsFollowing && m_Point && !showMarkStatus && !Recording && !m_Points.RestorationFocused;
            m_ExpandCard.target = showMarkStatus ? 1f : 0f;
            m_SelectCard.target = selected ? 1f : 0f;
            float expanded = Mathf.Clamp01(m_ExpandCard.Step(dt));
            float selection = Mathf.Clamp01(m_SelectCard.Step(dt));
            m_EditButton.interactable = selected && !m_RecordingPoint && selection > .6f;
            BackTraceUIController.SetRect(m_StatusGlass.rectTransform, new Rect(1246, 227, 500, Mathf.Lerp(84, 153, expanded)));
            if (showMarkStatus)
            {
                float progress = liveHold ? LiveHoldProgress : holding ? m_Points.PlacementProgress : 1f;
                BackTraceUIController.SetRect(m_MarkProgressFill.rectTransform, new Rect(1281, 345, Mathf.Max(1f, progress * 430f), 7));
            }
            Fade(m_OriginalLocation, IsFollowing ? 0f : 1f - expanded);
            Fade(m_FollowStatus, IsFollowing ? 1f - expanded : 0f);
            Fade(m_FollowContent, 1f - selection);
            if (m_SplitButton) m_SplitButton.alpha = 1f - Mathf.Clamp01(expanded + selection);
            Fade(m_MarkStatus, expanded);
            Fade(m_Selected, selection);
        }

        static void Fade(CanvasGroup group, float alpha)
        {
            group.alpha = alpha;
            group.gameObject.SetActive(alpha > .001f);
        }

        static RectTransform Frame(string name, Transform parent)
        {
            var rt = NewRect(name, parent);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = 5 };
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        static RectTransform Place(string name, Transform parent, Rect rect)
        {
            var rt = NewRect(name, parent);
            rt.anchorMin = rt.anchorMax = Vector2.up;
            BackTraceUIController.SetRect(rt, rect);
            return rt;
        }

        FigmaRect Shape(string name, Transform parent, Rect rect, Color color, float radius, Material material = null)
        {
            var shape = Place(name, parent, rect).gameObject.AddWorldGraphic<FigmaRect>();
            shape.color = color;
            shape.radius = radius;
            shape.material = material ? material : m_Shape;
            shape.raycastTarget = false;
            return shape;
        }

        Text Label(string name, Transform parent, Rect rect, string value, int size, Color color,
            TextAnchor anchor = TextAnchor.MiddleLeft, bool wrap = false)
        {
            var label = Place(name, parent, rect).gameObject.AddWorldGraphic<Text>();
            label.font = m_Font;
            label.fontSize = size;
            label.text = value;
            label.color = color;
            label.alignment = anchor;
            label.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.supportRichText = false;
            label.raycastTarget = false;
            return label;
        }

        static RayButton Button(string name, Transform parent, Rect rect, Action action)
        {
            var rt = Place(name, parent, rect);
            var collider = rt.gameObject.AddComponent<BoxCollider>();
            collider.isTrigger = true;
            collider.size = new Vector3(rect.width, rect.height, 20);
            var button = rt.gameObject.AddComponent<RayButton>();
            button.onClick.AddListener(() => action());
            return button;
        }
    }
}
