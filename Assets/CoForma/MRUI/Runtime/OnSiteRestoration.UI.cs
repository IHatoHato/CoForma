using System;
using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    internal sealed partial class OnSiteRestoration
    {
        const int FocusSortingOrder = 25;
        static readonly Color Ink = new Color32(23, 44, 69, 255);
        static readonly Color SecondaryInk = new Color32(56, 77, 96, 255);
        static readonly Color Glass = new Color32(238, 242, 247, 208);
        static readonly Color Frost = new Color32(255, 255, 255, 125);
        static readonly Color Dark = new Color32(16, 16, 16, 205);
        static readonly Color MutedWhite = new Color32(217, 217, 217, 255);
        static readonly Color[] AuthorColors =
        {
            new Color32(43, 193, 148, 255), new Color32(97, 174, 213, 255), new Color32(193, 128, 43, 255)
        };

        Text m_NotesText, m_InfoAuthor, m_InfoDiameter, m_InfoHeight;

        Font m_Font;
        Material m_ShapeMaterial;
        Material m_DimMaterial;
        RectTransform m_PanelRoot;
        RectTransform m_ModelCanvas;
        WindowGrabBar m_ModelGrabBar;
        bool m_WindowPlaced;
        Image m_Dimmer;
        Spring m_Backdrop = new Spring(.51f, .97f);
        Spring m_PlacementLayout = new Spring(.59f, .9f);
        PanelMotion m_NotesMotion, m_InfoMotion, m_CardMotion, m_HistoryMotion;
        PanelMotion m_TryMotion, m_BackMotion, m_HintMotion, m_GrabMotion;
        RectTransform m_Notes, m_Info, m_VersionCard, m_History, m_TryButton, m_BackButton, m_PlacementHint;
        Text m_VersionLabel;
        ModelPreviewGraphic m_MainPreview;
        readonly FigmaRect[] m_HistoryCards = new FigmaRect[Versions.Length];

        void BuildPanels()
        {
            var template = m_WallPoints.markerTemplate.GetComponent<WallPoint>();
            m_Font = template.initialLabel.font;
            m_ShapeMaterial = template.halo.material;

            m_PanelRoot = CreateCanvas("Point details", m_Root.transform, Vector2.one, FocusSortingOrder);
            m_ModelCanvas = CreateCanvas("Model selection window", m_Root.transform,
                new Vector2(BackTraceUIController.FrameW, BackTraceUIController.FrameH), FocusSortingOrder + 1);
            m_ModelCanvas.pivot = new Vector2(.5f, .5f);
            BuildDimmer();

            BuildNotes();
            BuildOrbitingInformation();

            m_VersionCard = Panel("Selected model", m_ModelCanvas, new Rect(370, 216, 900, 715), Dark, 59, false);
            Label("Column", m_VersionCard, new Rect(48, 27, 380, 54), ColumnName, 46, Color.white, bold: true);
            m_VersionLabel = Label("Version", m_VersionCard, new Rect(49, 83, 325, 41), "", 30, MutedWhite);
            m_MainPreview = Preview("Column preview", m_VersionCard, new Rect(187, 77, 595, 583));
            AddHitbox(m_VersionCard);
            m_VersionCard.gameObject.AddComponent<ColumnPreviewRotator>().preview = m_MainPreview;
            Label("Rotate hint", m_VersionCard, new Rect(0, 658, 900, 38), "Drag to rotate",
                23, MutedWhite, TextAnchor.MiddleCenter);

            m_EmptyModel = Label("Empty model", m_VersionCard, new Rect(40, 300, 820, 100),
                "No 3D models available.", 37, MutedWhite, TextAnchor.MiddleCenter);
            m_History = Panel("History Version", m_ModelCanvas, new Rect(42, 547, 232, 470),
                new Color32(16, 16, 16, 151), 28);
            Label("History Version", m_History, new Rect(14, 8, 204, 40), "History Version", 25, Color.white);
            for (int i = Versions.Length - 1; i >= 0; i--)
            {
                int version = i;
                float y = 51 + (Versions.Length - 1 - i) * 136;
                var row = AddButton("Version " + (i + 1), m_History, new Rect(12, y, 208, 126),
                    () => ChooseVersion(version));
                m_HistoryCards[i] = Shape("Version background", row, new Rect(0, 0, 208, 126), Dark, 18);
                Label("Version number", row, new Rect(11, 8, 94, 28), "Version " + (i + 1), 20, Color.white);
                Label("Age", row, new Rect(11, 91, 76, 26), $"{3 - i}d ago", 17, MutedWhite);
                Shape("Contributor badge", row, new Rect(166, 88, 30, 30), AuthorColors[i], 15);
                Label("Contributor", row, new Rect(166, 88, 30, 30), Versions[i].author, 15, Color.white, TextAnchor.MiddleCenter);
                Preview("Thumbnail", row, new Rect(96, 7, 65, 111))
                    .SetColumn(m_Meshes[i], m_Materials[i]);
            }

            m_TryButton = Button("Try it on the Building", m_ModelCanvas, new Rect(812, 1391, 505, 96),
                Dark, Color.white, TryOnBuilding, 41);
            m_BackButton = AddButton("Back", m_ModelCanvas, new Rect(42, 106, 96, 96),
                () => Open(m_Page == Page.Placement ? Page.Versions : Page.Notes));
            m_BackButton.pivot = Vector2.one * .5f;
            m_BackButton.anchoredPosition += new Vector2(48, -48);
            m_BackButton.GetComponent<BoxCollider>().center = Vector3.zero;
            Shape("Background", m_BackButton, new Rect(0, 0, 96, 96), Dark, 48);
            CenterGlyph(m_BackButton, "BackButton_Chevron", 42, Color.white);
            m_PlacementHint = Panel("Placement help", m_ModelCanvas, new Rect(42, 1326, 515, 61), Dark, 26, false);
            Label("Instruction", m_PlacementHint, new Rect(17, 0, 481, 61), "Aim at the model and hold trigger to move",
                24, Color.white, TextAnchor.MiddleCenter);

            m_NotesMotion = new PanelMotion(m_Notes, new Vector2(-18, 8), new Vector2(.94f, .76f), .49f);
            m_CardMotion = new PanelMotion(m_VersionCard, new Vector2(-52, -23), new Vector2(.96f, .96f), .55f);
            m_HistoryMotion = new PanelMotion(m_History, new Vector2(-41, 0), new Vector2(.93f, .98f), .59f);
            m_TryMotion = new PanelMotion(m_TryButton, new Vector2(0, -23), new Vector2(.95f, .95f), .62f);
            m_BackMotion = new PanelMotion(m_BackButton, new Vector2(-20, 0), Vector2.one, .46f);
            m_HintMotion = new PanelMotion(m_PlacementHint, new Vector2(0, -17), Vector2.one, .46f);

            var handle = Rect("Move model selection window", m_ModelCanvas, new Rect(832, 1509, 464, 86));
            AddHitbox(handle);
            m_ModelGrabBar = handle.gameObject.AddComponent<WindowGrabBar>();
            m_ModelGrabBar.window = m_ModelCanvas;
            m_ModelGrabBar.minDistance = .65f;
            m_ModelGrabBar.maxDistance = m_Pointer.maxDistance - .2f;
            m_ModelGrabBar.pill = Shape("Grab handle", handle, new Rect(122, 33, 220, 20), Color.white, 10);
            var pill = m_ModelGrabBar.pill.rectTransform;
            pill.pivot = new Vector2(.5f, .5f);
            pill.anchoredPosition = new Vector2(232, -43);
            m_WindowPieces = new[] { m_VersionCard, m_History, m_TryButton, m_BackButton, m_PlacementHint, handle };
            m_GrabMotion = new PanelMotion(handle, new Vector2(0, -18), Vector2.one, .53f);
        }

        void PlaceModelWindow()
        {
            var eye = m_Session.eye;
            var marker = m_Selected.marker.transform.position;
            Vector3 forward = Vector3.ProjectOnPlane(eye.transform.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < .01f)
                forward = Vector3.ProjectOnPlane(marker - eye.transform.position, Vector3.up).normalized;
            if (forward.sqrMagnitude < .01f) forward = Vector3.forward;
            var rotation = Quaternion.LookRotation(forward, Vector3.up);
            Vector3 right = rotation * Vector3.right;
            Vector3 toPoint = marker - eye.transform.position;
            float distance = Mathf.Clamp(Vector3.Dot(toPoint, forward) - .20f, 1.05f, m_ModelGrabBar.maxDistance);
            var projection = eye.projectionMatrix;
            float fit = Mathf.Min(2f * distance / (Mathf.Abs(projection.m00) * BackTraceUIController.FrameW),
                2f * distance / (Mathf.Abs(projection.m11) * BackTraceUIController.FrameH));
            float scale = Mathf.Min(.0013f, distance / 1800f, .90f * fit);
            float horizontal = Vector3.Dot(toPoint, right) - 255f * scale - .12f;
            Vector3 position = eye.transform.position + forward * distance +
                right * Mathf.Clamp(horizontal, -.30f * distance, .30f * distance) +
                Vector3.up * Mathf.Clamp(toPoint.y, -.24f, .24f);
            m_ModelCanvas.SetPositionAndRotation(position, rotation);
            m_ModelCanvas.localScale = Vector3.one * scale;
            ResetOrbitingInformation();
            m_WindowPlaced = true;
        }

        RectTransform CreateCanvas(string name, Transform parent, Vector2 size, int order)
        {
            var rect = Rect(name, parent, new Rect(Vector2.zero, size));
            var canvas = rect.gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = m_Session.eye;
            canvas.sortingOrder = order;
            canvas.vertexColorAlwaysGammaSpace = true;
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 |
                AdditionalCanvasShaderChannels.TexCoord2 | AdditionalCanvasShaderChannels.TexCoord3;
            rect.gameObject.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 2f;
            return rect;
        }

        void BuildDimmer()
        {
            var eye = m_Session.eye;
            var rect = CreateCanvas("Model view background dimmer", m_Root.transform, new Vector2(6f, 6f), FocusSortingOrder - 1);
            rect.pivot = new Vector2(.5f, .5f);
            // The near, oversized plane covers both eyes. It has no physics or UI hit testing.
            var follow = rect.gameObject.AddComponent<HeadLockedFollow>();
            follow.distance = Mathf.Max(.3f, eye.nearClipPlane + .08f);
            follow.Snap();
            m_Dimmer = rect.gameObject.AddWorldGraphic<Image>();
            m_Dimmer.raycastTarget = false;
            var shader = Resources.Load<Shader>("RemoteFollow/ForegroundGraphic");
            if (shader)
            {
                m_DimMaterial = new Material(shader);
                m_Dimmer.material = m_DimMaterial;
            }
            m_Dimmer.gameObject.SetActive(false);
        }

        Text Metric(float x, string value, string caption)
        {
            var card = Panel(caption, m_Info, new Rect(x, 77, 146, 93), Frost, 17, false);
            Label("Caption", card, new Rect(11, 51, 125, 32), caption, 18, SecondaryInk);
            return Label("Value", card, new Rect(11, 10, 125, 35), value, 24, Ink, bold: true);
        }

        void MaterialCard(float x, string volume, string product, string use)
        {
            var card = Panel(product, m_Info, new Rect(x, 205, 299, 112), Frost, 18, false);
            Label("Quantity", card, new Rect(12, 10, 78, 39), volume, 27, Ink, bold: true);
            Label("Material", card, new Rect(94, 14, 198, 40), product, 21, Ink, bold: true);
            Label("Application", card, new Rect(94, 61, 198, 43), use, 19, SecondaryInk);
        }

        void RefreshPanels()
        {
            bool placement = m_Page == Page.Placement;
            bool versions = m_Page == Page.Versions;
            m_NotesMotion.Show(m_Page == Page.Notes);
            if (versions)
            {
                m_TryButton.Find("Title").GetComponent<Text>().text = m_Voice.FollowingLive
                    ? "Try in WIM" : "Try it on the Building";
                foreach (Transform child in m_VersionCard)
                    if (child.name != "Surface") child.gameObject.SetActive(child == m_EmptyModel.transform ? !HasModel : HasModel);
                m_VersionCard.GetComponent<ColumnPreviewRotator>().enabled = HasModel;
            }
            m_InfoMotion.Show(versions && HasModel);
            m_CardMotion.Show(versions || placement);
            m_HistoryMotion.Show((versions || placement) && HasModel);
            m_TryMotion.Show(versions && HasModel);
            m_BackMotion.Show(placement || versions);
            m_HintMotion.Show(placement);
            m_GrabMotion.Show(versions || placement);
            m_Backdrop.target = versions ? 1f : 0f;
            if (!m_CardMotion.Visible && !m_HistoryMotion.Visible)
                m_PlacementLayout.Snap(placement ? 1f : 0f);
            m_PlacementLayout.target = placement ? 1f : 0f;
            if (HasModel) RefreshVersions();
        }

        void SnapRestorationTransitions()
        {
            m_NotesMotion.Snap();
            m_InfoMotion.Snap();
            m_CardMotion.Snap();
            m_HistoryMotion.Snap();
            m_TryMotion.Snap();
            m_BackMotion.Snap();
            m_HintMotion.Snap();
            m_GrabMotion.Snap();
            m_Backdrop.Snap(m_Backdrop.target);
            foreach (var point in m_Points.Values) point.eyeReveal.Snap(point.eyeReveal.target);
            AnimateRestoration(0f);
        }

        void AnimateRestoration(float dt)
        {
            foreach (var point in m_Points.Values)
            {
                point.eyeReveal.target = point == m_Selected && !m_Voice.IsRecording(point.marker) ? 1f : 0f;
                if (dt > 0f && point.eyeReveal.IsSettled) continue;
                float progress = Mathf.Clamp01(point.eyeReveal.Step(dt));
                var label = point.marker.initialLabel;
                label.canvasRenderer.SetAlpha(1f - Ease.Step(0f, .72f, progress));
                label.rectTransform.localScale = Vector3.one * Mathf.Lerp(1f, .69f, progress);
                point.eye.canvasRenderer.SetAlpha(Ease.Step(.19f, 1f, progress));
                point.eye.rectTransform.localScale = Vector3.one * Mathf.Lerp(.58f, 1f, progress);
            }

            float placement = Mathf.Clamp01(m_PlacementLayout.Step(dt));
            m_NotesMotion.Step(dt, hidden: m_Voice.Recording);
            UpdateJournal();
            m_InfoMotion.Step(dt);

            m_CardMotion.Step(dt, Vector2.Lerp(new Vector2(370, -216), new Vector2(42, -227), placement),
                Mathf.Lerp(1.535f, .775f, placement));
            m_HistoryMotion.Step(dt, Vector2.Lerp(new Vector2(42, -547), new Vector2(42, -842), placement),
                Mathf.Lerp(1.18f, 1f, placement));
            m_TryMotion.Step(dt);
            m_BackMotion.Step(dt);
            m_HintMotion.Step(dt);
            m_GrabMotion.Step(dt, Vector2.Lerp(new Vector2(832, -1509), new Vector2(70, -1391), placement), 1f);

            UpdateOrbitingInformation(dt);
            UpdateNotesClearance();

            float dim = Mathf.Clamp01(m_Backdrop.Step(dt));
            bool showDim = dim > .001f && !DevMenu.IsOpen;
            if (m_Dimmer.gameObject.activeSelf != showDim) m_Dimmer.gameObject.SetActive(showDim);
            if (showDim) m_Dimmer.color = new Color(.13f, .13f, .13f, .64f * dim);
        }

        sealed class PanelMotion
        {
            readonly RectTransform m_Rect;
            readonly CanvasGroup m_Group;
            readonly Collider[] m_Colliders;
            readonly Vector2 m_Position, m_Offset, m_StartScale;
            Spring m_Progress;
            bool m_Interactive;

            internal bool Visible => m_Rect.gameObject.activeSelf;
            internal float Alpha => Visible ? m_Group.alpha : 0f;

            internal PanelMotion(RectTransform rect, Vector2 offset, Vector2 startScale, float response)
            {
                m_Rect = rect;
                m_Position = rect.anchoredPosition;
                m_Group = rect.gameObject.AddComponent<CanvasGroup>();
                m_Colliders = rect.GetComponentsInChildren<Collider>(true);
                foreach (var collider in m_Colliders) collider.enabled = false;
                m_Offset = offset;
                m_StartScale = startScale;
                m_Progress = new Spring(response, .88f);
                m_Rect.gameObject.SetActive(false);
            }

            internal void Show(bool show) => m_Progress.target = show ? 1f : 0f;
            internal void Snap() => m_Progress.Snap(m_Progress.target);
            internal void Step(float dt, bool hidden = false) => Step(dt, m_Position, 1f, hidden);

            internal void Step(float dt, Vector2 position, float size, bool hidden = false)
            {
                float progress = Mathf.Clamp01(m_Progress.Step(dt));
                bool visible = progress > .001f;
                if (visible != Visible) m_Rect.gameObject.SetActive(visible);
                if (visible)
                {
                    m_Group.alpha = hidden ? 0 : Ease.Step(0f, .91f, progress);
                    m_Rect.anchoredPosition = position + m_Offset * (1f - progress);
                    var scale = Vector2.Lerp(m_StartScale, Vector2.one, progress) * size;
                    m_Rect.localScale = new Vector3(scale.x, scale.y, 1f);
                }
                bool interactive = !hidden && m_Progress.target > 0f && progress > .65f;
                if (interactive == m_Interactive) return;
                m_Interactive = interactive;
                foreach (var collider in m_Colliders) collider.enabled = interactive;
            }
        }

        void RefreshVersions()
        {
            int version = m_Selected.version;
            var model = Versions[version];
            var size = m_Meshes[version].bounds.size;
            m_VersionLabel.text = $"V{version + 1}  /  {model.finish}";
            m_InfoAuthor.text = $"{3 - version}d ago  /  {(model.author == "EC" ? "Emily Carter" : model.author)}";
            m_InfoHeight.text = $"{size.y:F2} m";
            m_InfoDiameter.text = $"{size.x * 100f:F1} cm";
            m_MainPreview.SetColumn(m_Meshes[version], m_Materials[version]);
            for (int i = 0; i < m_HistoryCards.Length; i++)
                m_HistoryCards[i].color = i == version ? new Color32(53, 105, 130, 240) : Dark;
        }

        ModelPreviewGraphic AddEye(WallPoint marker)
        {
            var label = marker.initialLabel.rectTransform;
            var eye = Preview("Selected point eye", label.parent, new Rect(label.anchoredPosition.x,
                -label.anchoredPosition.y, label.rect.width, label.rect.height));
            eye.rectTransform.anchorMin = label.anchorMin;
            eye.rectTransform.anchorMax = label.anchorMax;
            eye.rectTransform.pivot = label.pivot;
            eye.rectTransform.anchoredPosition = label.anchoredPosition;
            eye.color = Color.black;
            eye.enabled = false;
            return eye;
        }

        static ModelPreviewGraphic Preview(string name, Transform parent, Rect rect)
        {
            var graphic = Rect(name, parent, rect).gameObject.AddWorldGraphic<ModelPreviewGraphic>();
            graphic.raycastTarget = false;
            return graphic;
        }

        RectTransform Panel(string name, Transform parent, Rect rect, Color color, float radius, bool blockRay = true)
        {
            var panel = Rect(name, parent, rect);
            Shape("Surface", panel, new Rect(0, 0, rect.width, rect.height), color, radius);
            if (blockRay)
            {
                AddHitbox(panel);
                var background = panel.gameObject.AddComponent<RayButton>();
                background.interactable = false;
                background.BackgroundPriority = true;
                // The card is also resized when moving into placement mode.
                background.visual = panel.GetChild(0);
            }
            return panel;
        }

        RectTransform Button(string title, Transform parent, Rect rect, Color color, Color ink, Action action, int size = 27)
        {
            var button = AddButton(title, parent, rect, action);
            var localRect = new Rect(0, 0, rect.width, rect.height);
            Shape("Button background", button, localRect, color, rect.height / 2f);
            Label("Title", button, localRect, title, size, ink, TextAnchor.MiddleCenter);
            return button;
        }

        void CenterGlyph(RectTransform button, string glyphName, float height, Color color)
        {
            foreach (var source in m_Window.GetComponentsInChildren<FigmaRect>(true))
            {
                if (source.name != glyphName || !source.texture) continue;
                var size = new Vector2(height * source.texture.width / source.texture.height, height);
                Shape(glyphName, button, new Rect((button.rect.size - size) * .5f, size), color, 0).texture = source.texture;
                return;
            }
            Debug.LogWarning("Missing HUD glyph " + glyphName);
        }

        static RectTransform AddButton(string name, Transform parent, Rect rect, Action action)
        {
            var button = Rect(name, parent, rect);
            AddHitbox(button);
            var control = button.gameObject.AddComponent<RayButton>();
            control.hoverScale = 1.03f;
            control.onClick.AddListener(() => action());
            return button;
        }

        static void AddHitbox(RectTransform rect)
        {
            var box = rect.gameObject.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(rect.rect.width, rect.rect.height, 5);
            box.center = rect.rect.center;
        }

        Text Label(string name, Transform parent, Rect rect, string value, int size, Color ink,
            TextAnchor alignment = TextAnchor.UpperLeft, bool bold = false)
        {
            var label = Rect(name, parent, rect).gameObject.AddWorldGraphic<Text>();
            label.font = m_Font;
            label.fontSize = size;
            label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            label.color = ink;
            label.alignment = alignment;
            label.raycastTarget = false;
            label.text = value;
            return label;
        }

        FigmaRect Shape(string name, Transform parent, Rect rect, Color color, float radius)
        {
            var shape = Rect(name, parent, rect).gameObject.AddWorldGraphic<FigmaRect>();
            shape.material = m_ShapeMaterial;
            shape.color = color;
            shape.radius = radius;
            shape.raycastTarget = false;
            return shape;
        }

        static RectTransform Rect(string name, Transform parent, Rect rect)
        {
            var child = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            child.SetParent(parent, false);
            child.anchorMin = child.anchorMax = child.pivot = new Vector2(0, 1);
            child.sizeDelta = rect.size;
            child.anchoredPosition = new Vector2(rect.x, -rect.y);
            return child;
        }
    }
}
