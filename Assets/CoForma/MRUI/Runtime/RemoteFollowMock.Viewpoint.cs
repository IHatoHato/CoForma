using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    public sealed partial class RemoteFollowMock
    {
        RectTransform m_PhotoWindow, m_MapPin;
        WindowGrabBar m_PhotoBar;
        FigmaRect m_Photo;
        Text m_PhotoLabel, m_PinLabel;
        Texture2D m_OwnedPhoto;
        WallPoint m_PhotoPoint;
        const string ViewpointKey = "CoForma.Viewpoint.Immersive";
        internal static bool ImmersiveViewpoint
        {
            get => PlayerPrefs.GetInt(ViewpointKey, 0) == 1;
            set
            {
                PlayerPrefs.SetInt(ViewpointKey, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        Canvas m_ImmersiveCanvas;
        Material m_ImmersiveMaterial;
        RawImage m_ImmersiveImage;
        RectTransform m_Curtain, m_ExitHint;
        Transform m_ViewpointInput;
        bool PhotoWindowOpen => m_PhotoWindow && m_PhotoWindow.gameObject.activeSelf;
        internal bool InImmersiveViewpoint => m_ImmersiveCanvas && m_ImmersiveCanvas.gameObject.activeSelf;
        internal bool PhotoOpen => PhotoWindowOpen || InImmersiveViewpoint;
        Text m_ExitText;

        void BuildPhotoWindow()
        {
            m_PhotoWindow = CreateDetachedCanvas("Point viewpoint", new Vector2(VideoWidth, VideoHeight));
            Shape("Glass", m_PhotoWindow, new Rect(0, 0, VideoWidth, VideoHeight), new Color(.1f,.11f,.13f,.94f), 48);
            m_Photo = Shape("Photo", m_PhotoWindow, new Rect(), Color.white, 34);
            var close = Button("Close viewpoint", m_PhotoWindow, new Rect(30, 30, 80, 80), () => CloseViewpoint());
            var dark = new Color(.1f,.11f,.13f,.76f);
            Shape("Backing", close.transform, new Rect(0, 0, 80, 80), dark, 40);
            Label("Close", close.transform, new Rect(0, 0, 80, 80), "×", 52, Color.white, TextAnchor.MiddleCenter);
            Shape("Title glass", m_PhotoWindow, new Rect(128, 30, 418, 80), dark, 40);
            m_PhotoLabel = Label("Point", m_PhotoWindow, new Rect(143, 30, 388, 80), "", 32, Color.white, TextAnchor.MiddleCenter);
            m_PhotoLabel.supportRichText = false;
            m_PhotoLabel.resizeTextForBestFit = true;
            m_PhotoLabel.resizeTextMaxSize = 32;
            if (m_GrabBar)
            {
                m_PhotoBar = CreatePanelGrabBar("Viewpoint move bar", m_PhotoWindow, VideoWidth*.5f, VideoHeight);
                ConfigureDockBar(m_PhotoBar, m_PhotoWindow);
            }
            m_PhotoWindow.gameObject.SetActive(false);
        }

        int m_PhotoIndex;
        readonly GameObject[] m_PhotoNav = new GameObject[2];
        internal bool OpenViewpoint(WallPoint marker, bool sample, int index = 0)
        {
            if (!marker) return false;
            var photos = PointJournal.Photos(marker.VoiceId);
            if (photos.Count > 0) sample = false;
            else if (!sample) return false;
            m_PhotoIndex = sample ? 0 : (index + photos.Count) % photos.Count;
            Texture2D image = null;
            try
            {
                if (sample) image = Resources.Load<Texture2D>("OnSiteRestoration/ExampleViewpoint");
                else
                {
                    byte[] data = File.ReadAllBytes(PointJournal.PathFor(photos[m_PhotoIndex], ".jpg"));
                    image = new Texture2D(2, 2, TextureFormat.RGB24, false);
                    if (!image.LoadImage(data, true)) throw new IOException("Invalid viewpoint");
                }
                if (!image) throw new IOException("Missing viewpoint");
            }
            catch (System.Exception e)
            {
                if (!sample && image) UnityEngine.Rendering.CoreUtils.Destroy(image);
                Debug.LogWarning(e.Message);
                marker.VoiceFeedback("Could not open viewpoint.");
                return false;
            }
            if (!m_PhotoWindow) BuildPhotoWindow();
            if (m_OwnedPhoto) UnityEngine.Rendering.CoreUtils.Destroy(m_OwnedPhoto);
            m_OwnedPhoto = sample ? null : image;
            m_PhotoPoint = marker;
            m_PhotoLabel.text = marker.pointName + "  ·  " + (sample ? "Viewpoint" : $"{m_PhotoIndex+1} / {photos.Count}");
            for (int i=0;i<2;i++)
            {
                if (!m_PhotoNav[i])
                {
                    int step = i == 0 ? -1 : 1;
                    var nav = Button("Photo history",m_PhotoWindow,new Rect(VideoWidth-214+i*96,30,80,80),
                        ()=>OpenViewpoint(m_PhotoPoint,false,m_PhotoIndex+step));
                    Shape("Backing",nav.transform,new Rect(0,0,80,80),new Color(.1f,.11f,.13f,.76f),40);
                    Label("Browse",nav.transform,new Rect(0,0,80,80),step<0?"<":">",40,Color.white,TextAnchor.MiddleCenter);
                    m_PhotoNav[i] = nav.gameObject;
                }
                m_PhotoNav[i].SetActive(photos.Count>1);
            }
            m_Photo.texture = image;
            float fit = Mathf.Min((VideoWidth - 28)/image.width, (VideoHeight - 28)/image.height);
            m_Photo.rectTransform.sizeDelta = new Vector2(image.width, image.height) * fit;
            m_Photo.rectTransform.anchoredPosition = new Vector2(VideoWidth, -VideoHeight) * .5f;
            PresentViewpoint(ImmersiveViewpoint);
            return true;
        }

        internal void RefreshViewpoint()
        {
            if (PhotoOpen && m_PhotoPoint) PresentViewpoint(ImmersiveViewpoint);
        }

        void PresentViewpoint(bool immersive)
        {
            if (immersive)
            {
                HidePhotoWindow();
                ShowImmersiveMedia(m_Photo.texture);
                return;
            }
            HideImmersivePhoto();
            if (m_Window.Panel == BackTraceUIController.PanelState.Closed)
                m_Window.SetPanel(BackTraceUIController.PanelState.Mini);
            if (!m_MapPin)
            {
                var pin = Shape("Viewpoint location", m_CompactMiniature, new Rect(0,0,56,56), Color.white, 28);
                m_MapPin = pin.rectTransform;
                var dot = Shape("Pin", m_MapPin, new Rect(4,4,48,48), Blue, 24);
                m_PinLabel = Label("Point", m_MapPin, new Rect(0,0,56,56), "", 30, Color.white, TextAnchor.MiddleCenter, true);
                var tracker = m_Session.tracker;
                if (tracker && tracker.labelPill && tracker.labelPill.TryGetComponent<FigmaRect>(out var pill))
                    pin.material = dot.material = pill.material;
                m_PinLabel.material = m_Points.popup.title.material;
            }
            m_PinLabel.text = WallPoint.MarkerLabel(m_PhotoPoint.pointName);
            if (PhotoWindowOpen) return;
            FinishMotion();
            var eye = m_Session.eye.transform;
            m_PhotoWindow.gameObject.SetActive(true);
            if (m_PhotoBar) m_PhotoBar.StopSettling();
            float distance = m_Window.viewDistance + .18f;
            var pos = eye.position + eye.forward * distance;
            var scale = Vector3.one * Mathf.Min(m_Canvas.lossyScale.x, distance * .88f / VideoWidth);
            m_PhotoWindow.SetPositionAndRotation(pos, eye.rotation);
            m_PhotoWindow.localScale = scale * .84f;
            if (!DockOpened(m_PhotoWindow))
                StartMotion(new WindowMotion(m_PhotoWindow, pos, eye.rotation, scale, Vector3.zero));
        }

        void HidePhotoWindow()
        {
            if (!PhotoWindowOpen) return;
            RemovePanel(m_PhotoWindow);
            m_PhotoWindow.gameObject.SetActive(false);
            if (m_MapPin) m_MapPin.gameObject.SetActive(false);
        }

        internal void CloseViewpoint(WallPoint only = null)
        {
            if (!PhotoOpen || (only && only != m_PhotoPoint)) return;
            HideImmersivePhoto();
            HidePhotoWindow();
            m_PhotoPoint = null;
            m_Photo.texture = null;
            if (m_OwnedPhoto) UnityEngine.Rendering.CoreUtils.Destroy(m_OwnedPhoto);
            m_OwnedPhoto = null;
        }

        RectTransform BuildMediaCanvas(string title, int order, int queue, out Canvas canvas,
            out Material material, out RectTransform curtain, out RawImage image)
        {
            var root = CreateDetachedCanvas(title, Vector2.one);
            canvas = root.GetComponent<Canvas>();
            canvas.sortingOrder = order;
            material = new Material(Resources.Load<Shader>("RemoteFollow/ForegroundGraphic")) { renderQueue = queue };
            curtain = NewRect("Surround", root);
            curtain.sizeDelta = Vector2.one * 12000;
            var shade = curtain.gameObject.AddWorldGraphic<RawImage>();
            shade.color = new Color32(14, 16, 20, 255);
            image = NewRect("Media", root).gameObject.AddWorldGraphic<RawImage>();
            return root;
        }

        void BuildImmersivePhoto()
        {
            var root = BuildMediaCanvas("Immersive viewpoint", 120, 3100, out m_ImmersiveCanvas,
                out m_ImmersiveMaterial, out m_Curtain, out m_ImmersiveImage);
            var exit = Button("Exit viewpoint", root, new Rect(0, 0, 480, 100), ExitImmersive);
            m_ExitHint = (RectTransform)exit.transform;
            for (int i=0;i<2;i++)
            {
                int step = i==0 ? -1 : 1;
                var nav = Button("Browse viewpoints",m_ExitHint,new Rect(i==0?-122:502,0,100,100),
                    ()=>OpenViewpoint(m_PhotoPoint,false,m_PhotoIndex+step));
                Label("Browse",nav.transform,new Rect(0,0,100,100),step<0?"<":">",54,Color.white,TextAnchor.MiddleCenter);
            }
            m_ExitText = Label("Exit", m_ExitHint, new Rect(0, 0, 480, 100), "", 41, Color.white, TextAnchor.MiddleCenter);
            SetMediaMaterial(root, m_ImmersiveMaterial);
        }

        static void SetMediaMaterial(Transform root, Material material)
        {
            foreach (var graphic in root.GetComponentsInChildren<Graphic>(true))
            {
                graphic.material = material;
                graphic.raycastTarget = false;
            }
        }

        void ExitImmersive()
        {
            CloseViewpoint();
        }

        void ShowImmersiveMedia(Texture texture)
        {
            if (!m_ImmersiveCanvas) BuildImmersivePhoto();
            m_ExitText.text = (DesktopSimulator.Active ? "X   " : "B   ") + "Exit viewpoint";
            foreach (Transform child in m_ExitHint)
                if (child.GetComponent<RayButton>()) child.gameObject.SetActive(m_PhotoNav[0].activeSelf);
            Vector2 size = PlaceMedia(m_ImmersiveImage, texture);
            m_ExitHint.localPosition = Vector3.down * (size.y * .5f + 80f);
            UpdateImmersivePhoto();
        }

        Vector2 PlaceMedia(RawImage image, Texture texture)
        {
            var eye = m_Session.eye.transform;
            var root = image.transform.parent;
            root.gameObject.SetActive(true);
            const float distance = 2.4f;
            const float units = 1000f;
            root.localScale = Vector3.one / units;
            root.SetPositionAndRotation(eye.position + eye.forward * distance, eye.rotation);
            image.texture = texture;
            // Fit inside both eyes' asymmetric frusta, with space for the exit instruction.
            var camera = m_Session.eye;
            var extent = HalfView(camera.projectionMatrix);
            if (camera.stereoEnabled)
                extent = Vector2.Min(HalfView(camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left)),
                    HalfView(camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Right)));
            var pixels = new Vector2(texture.width, texture.height);
            float fit = 2 * distance * units * Mathf.Min(.93f * extent.x / pixels.x, .82f * extent.y / pixels.y);
            image.rectTransform.sizeDelta = pixels * fit;
            return pixels * fit;
        }

        static Vector2 HalfView(Matrix4x4 p) => new Vector2(
            Mathf.Clamp((1 - Mathf.Abs(p.m02)) / Mathf.Abs(p.m00), .2f, 1.15f),
            Mathf.Clamp((1 - Mathf.Abs(p.m12)) / Mathf.Abs(p.m11), .2f, 1.15f));

        void UpdateImmersivePhoto()
        {
            bool menu = DevMenu.IsOpen && DevMenu.Instance.canvas;
            m_ImmersiveCanvas.enabled = !menu;
            m_ViewpointInput = menu ? DevMenu.Instance.canvas.transform : m_ImmersiveCanvas.transform;
            ControllerRayPointer.ModalRoot = m_ViewpointInput;
            if (menu) return;
            var eye = m_Session.eye.transform;
            m_Curtain.SetPositionAndRotation(eye.position + eye.forward * .7f, eye.rotation);
            if (OVRInput.GetDown(OVRInput.RawButton.B, OVRInput.Controller.RTouch) || DesktopSimulator.BButtonDown)
                ExitImmersive();
        }

        void HideImmersivePhoto()
        {
            if (!InImmersiveViewpoint) return;
            if (ControllerRayPointer.ModalRoot == m_ViewpointInput) ControllerRayPointer.ModalRoot = null;
            m_ViewpointInput = null;
            m_ImmersiveImage.texture = null;
            m_ImmersiveCanvas.gameObject.SetActive(false);
        }

        void UpdatePhotoLocation()
        {
            if (!PhotoOpen) return;
            if (!m_PhotoPoint || !m_PhotoPoint.gameObject.activeInHierarchy)
            {
                CloseViewpoint();
                return;
            }
            if (InImmersiveViewpoint)
            {
                UpdateImmersivePhoto();
                return;
            }
            var tracker = m_Session.tracker;
            bool visible = tracker && tracker.model && m_Session.worldModel &&
                m_Window.Panel != BackTraceUIController.PanelState.Closed;
            m_MapPin.gameObject.SetActive(visible);
            if (!visible) return;

            // Project the real model position onto the same plane as the miniature user label.
            if (!m_Points.TryRoomPosition(m_PhotoPoint, out var modelPoint))
                modelPoint = m_Session.worldModel.InverseTransformPoint(m_PhotoPoint.transform.position);
            var local = m_CompactMiniature.InverseTransformPoint(tracker.model.TransformPoint(modelPoint));
            var eye = m_CompactMiniature.InverseTransformPoint(m_Session.eye.transform.position);
            var glass = m_Window.panelGlass;
            var center = m_CompactMiniature.InverseTransformPoint(glass.TransformPoint(glass.rect.center));
            float z = center.z - 20;
            if (Mathf.Abs(local.z - eye.z) > .001f)
                local = eye + (local - eye) * ((z - eye.z) / (local.z - eye.z));
            float size = Mathf.Lerp(.76f, 1.3f, m_Window.panelSpring.value);
            var limit = glass.rect.size * .5f - Vector2.one * (30 * size);
            m_MapPin.localScale = Vector3.one * size;
            m_MapPin.localPosition = new Vector3(Mathf.Clamp(local.x, center.x-limit.x, center.x+limit.x),
                Mathf.Clamp(local.y, center.y-limit.y, center.y+limit.y), z);
        }
    }
}
