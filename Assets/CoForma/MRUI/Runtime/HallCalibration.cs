using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    // The local hall transform maps the same architectural coordinates into each headset.
    [DefaultExecutionOrder(90)]
    internal sealed class HallCalibration : MonoBehaviour
    {
        SessionRoleManager roles;
        Transform hall, storage;
        readonly Dictionary<Renderer, Material[]> materials = new();
        readonly List<GameObject> hiddenUi = new();
        Material overlay;
        Pose saved;
        Vector3 savedScale;
        bool previouslyActive;
        Text help;
        float factor;
        int startFrame;
        internal bool Editing { get; private set; }
        internal bool Aligned { get; private set; }

        internal void Initialize(SessionRoleManager owner) => roles = owner;

        internal void BeginHost()
        {
            hall = roles.worldModel;
            storage = hall.parent;
            previouslyActive = hall.gameObject.activeSelf;
            Aligned = false;
            hall.SetParent(roles.transform, true);
            foreach (var renderer in hall.GetComponentsInChildren<Renderer>(true))
                materials.Add(renderer, renderer.sharedMaterials);
            ShowHall(false);
            hall.gameObject.SetActive(true);
            Physics.SyncTransforms();
            if (roles.wallPoints) roles.wallPoints.SetModelSpace(hall);
        }

        internal void EndHost()
        {
            if (Editing) Finish(false);
            ShowHall(true);
            hall.SetParent(storage, true);
            hall.gameObject.SetActive(previouslyActive);
            materials.Clear();
            Aligned = false;
            hall = null;
        }

        internal void ShowHall(bool visible)
        {
            foreach (var entry in materials)
                if (entry.Key) entry.Key.forceRenderingOff = !visible;
        }

        internal void Open()
        {
            if (!roles.SiteHost || !hall || !roles.eye || Editing || ControllerRayPointer.ModalRoot) return;
            if (roles.InWim) roles.ToggleWim();
            if (roles.TryGetComponent<OnSiteRestoration>(out var restore)) restore.ClosePoint();
            if (roles.wallPoints)
            {
                roles.wallPoints.CancelPlacement();
                if (roles.wallPoints.popup && roles.wallPoints.popup.IsOpen) roles.wallPoints.popup.Close(false);
            }
            if (!help) BuildHelp();
            DevMenu.Instance.Close();
            if (roles.uiRoots != null)
                foreach (var root in roles.uiRoots) HideUi(root);
            if (roles.TryGetComponent<RemoteFollowMock>(out var follow)) HideUi(follow.DetachedMiniature);
            saved = new Pose(hall.position, hall.rotation);
            savedScale = hall.localScale;
            Editing = true;
            roles.RefreshOffice();
            startFrame = Time.frameCount;
            ControllerRayPointer.ModalRoot = help.transform;
            help.transform.parent.gameObject.SetActive(true);
            factor = hall.localScale.x / roles.tracker.HallScale.x;
            if (!Aligned) InFront();
            if (!overlay)
            {
                var shader = Resources.Load<Shader>("HallAlignment");
                if (shader && shader.isSupported) overlay = new Material(shader);
            }
            if (overlay)
                foreach (var entry in materials)
                {
                    if (!entry.Key) continue;
                    var slots = new Material[entry.Value.Length];
                    for (int i = 0; i < slots.Length; ++i) slots[i] = overlay;
                    entry.Key.sharedMaterials = slots;
                }
            ShowHall(true);
            UpdateHelp();
        }

        void HideUi(Transform root)
        {
            if (!root || !root.gameObject.activeSelf || transform.IsChildOf(root)) return;
            hiddenUi.Add(root.gameObject);
            root.gameObject.SetActive(false);
        }

        void InFront()
        {
            factor = 1f;
            var entrance = roles.EntrancePose();
            hall.localScale = roles.tracker.HallScale;
            hall.rotation = entrance.rotation * Quaternion.Euler(0f, -roles.tracker.startYaw, 0f);
            var local = Vector3.ProjectOnPlane(roles.tracker.startPoint, Vector3.up);
            hall.position = entrance.position + entrance.rotation * Vector3.forward * 4f
                - hall.rotation * Vector3.Scale(local, hall.localScale);
        }

        static float Axis(float x) => Mathf.Sign(x) * Mathf.InverseLerp(.16f, 1f, Mathf.Abs(x));

        void LateUpdate()
        {
            if (!Editing) return;
            if (!roles.SiteHost || DevMenu.IsOpen || !roles.eye) { Finish(false); return; }
            if (startFrame == Time.frameCount) return;
            if (OVRInput.GetDown(OVRInput.RawButton.B, OVRInput.Controller.RTouch) || DesktopSimulator.BButtonDown) { Finish(false); return; }
            if (OVRInput.GetDown(OVRInput.RawButton.A, OVRInput.Controller.RTouch) || DesktopSimulator.AButtonDown) { Finish(true); return; }
            if (OVRInput.GetDown(OVRInput.RawButton.X, OVRInput.Controller.LTouch)) InFront();
            // Hold Y for a clean comparison with the real facade.
            ShowHall(!OVRInput.Get(OVRInput.RawButton.Y, OVRInput.Controller.LTouch));
            var left = OVRInput.Get(OVRInput.RawAxis2D.LThumbstick, OVRInput.Controller.LTouch);
            var right = OVRInput.Get(OVRInput.RawAxis2D.RThumbstick, OVRInput.Controller.RTouch);
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            if (OVRInput.Get(OVRInput.RawAxis1D.LHandTrigger, OVRInput.Controller.LTouch) > .45f) dt *= .12f;
            var facing = roles.EntrancePose().rotation;
            hall.position += facing * new Vector3(Axis(left.x), 0f, Axis(left.y)) * (dt * 5f);
            hall.rotation = Quaternion.AngleAxis(Axis(right.x) * dt * 45f, Vector3.up) * hall.rotation;
            if (OVRInput.Get(OVRInput.RawAxis1D.RHandTrigger, OVRInput.Controller.RTouch) > .45f)
                hall.position += Vector3.up * (Axis(right.y) * dt * 2f);
            else
                factor = Mathf.Clamp(factor * Mathf.Exp(Axis(right.y) * dt * .65f), .015f, 4f);
            hall.localScale = roles.tracker.HallScale * factor;
            if (roles.wallPoints) roles.wallPoints.RefreshModelPointPoses();
            UpdateHelp();
        }

        void BuildHelp()
        {
            var go = new GameObject("Hall alignment controls", typeof(RectTransform), typeof(Canvas), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(roles.eye.transform, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = roles.eye;
            rect.localPosition = new Vector3(0, -.32f, 1f);
            rect.localScale = Vector3.one * .0008f;
            rect.sizeDelta = new Vector2(945, 146);
            canvas.sortingOrder = 30000;
            go.GetComponent<Image>().color = new Color(.025f, .07f, .10f, .92f);
            var label = new GameObject("Instructions", typeof(RectTransform), typeof(Text));
            label.transform.SetParent(rect, false);
            help = label.GetComponent<Text>();
            help.rectTransform.sizeDelta = rect.sizeDelta;
            help.alignment = TextAnchor.MiddleCenter;
            var template = DevMenu.Instance.rowTemplate.GetComponentInChildren<Text>(true);
            help.font = template ? template.font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            help.fontSize = 25;
        }

        void UpdateHelp()
        {
            var size = roles.tracker.realSize * factor;
            help.text = $"建筑校准    {factor * 100f:0.0}%    {size.x:0.00} × {size.y:0.00} m    高度 {hall.position.y - roles.FloorY():+0.00;-0.00;0} m\n" +
                "左摇杆移动    右摇杆左右旋转、上下缩放    右握键 + 上下调高度\n" +
                "左握键微调    按住 Y 隐藏    X 放回面前    A 确认    B 取消";
        }

        internal void Finish(bool confirm)
        {
            if (!Editing) return;
            Editing = false;
            roles.RefreshOffice();
            if (!confirm)
            {
                hall.SetPositionAndRotation(saved.position, saved.rotation);
                hall.localScale = savedScale;
            }
            else Aligned = true;
            if (help)
            {
                if (ControllerRayPointer.ModalRoot == help.transform) ControllerRayPointer.ModalRoot = null;
                help.transform.parent.gameObject.SetActive(false);
            }
            ShowHall(false);
            foreach (var ui in hiddenUi) if (ui) ui.SetActive(true);
            hiddenUi.Clear();
            foreach (var entry in materials)
                if (entry.Key) entry.Key.sharedMaterials = entry.Value;
            Physics.SyncTransforms();
            if (roles.wallPoints) roles.wallPoints.RefreshModelPointPoses();
        }

        void OnDisable() => Finish(false);
        void OnDestroy()
        {
            if (help) Destroy(help.transform.parent.gameObject);
            if (overlay) Destroy(overlay);
        }
    }
}

