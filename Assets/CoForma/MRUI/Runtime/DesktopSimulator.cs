using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CoForma.MRUI
{
    /// <summary>
    /// Desktop simulation of the Quest session when no headset is connected (Editor Play mode or a PC build):
    /// <list type="bullet">
    /// <item>Head: hold the right mouse button and move the mouse to look around; WASD to walk, Q/E down/up,
    /// Shift to go faster. R brings the UI window back in front of you.</item>
    /// <item>Right controller: the mouse pointer is the ray, left click is the index trigger (hold on a surface
    /// to place a point), C or P simulates A for restoration points, X simulates B, and the wheel pushes or pulls a carried window.</item>
    /// <item>Passthrough is replaced by a simple room whose walls have colliders, so points stick to them.</item>
    /// </list>
    /// With a headset connected it switches itself off and hides the room.
    /// </summary>
    [AddComponentMenu("CoForma/UI/Desktop Simulator")]
    [DefaultExecutionOrder(-500)]
    public class DesktopSimulator : MonoBehaviour
    {
        public static bool Active { get; private set; }
        public static bool AButtonDown { get; private set; }
        /// <summary>Simulated B button (true for one frame).</summary>
        public static bool BButtonDown { get; private set; }
        /// <summary>Simulated left-controller menu button (M), opens the developer menu.</summary>
        public static bool MenuButtonDown { get; private set; }
        /// <summary>Mouse-wheel notches this frame (+ = away).</summary>
        public static float ScrollNotches { get; private set; }
        /// <summary>True while a text field owns the keyboard.</summary>
        public static bool KeyboardCaptured => WallPointManager.InputBlocked || PointPopup.TypingActive || OnSiteRestoration.EditingNote;
        float m_XPressedAt;
        bool m_XPending;
        public bool MovementLocked { get; set; }

        public void AlignLook(Quaternion rotation)
        {
            var angles = rotation.eulerAngles;
            m_Yaw = angles.y;
            m_Pitch = Mathf.DeltaAngle(0f, angles.x);
        }

        [Tooltip("Simulate even if a headset is reported (for testing the simulator itself).")]
        public bool forceSimulation;
        public Transform rig;                 // OVRCameraRig root
        public GameObject simRoom;            // stand-in for passthrough
        public Font font;
        public float eyeHeight = 1.6f;
        public float moveSpeed = 1.5f;
        public float lookSensitivity = 0.12f;
        [Tooltip("Vertical field of view of the desktop view. The headset's ~90° looks tiny in a window; ~60° shows UI and labels about as large as they appear in the headset.")]
        public float fieldOfView = 60f;

        float m_Yaw, m_Pitch;
        GameObject m_Hud;
        Text m_HudText;
        bool m_HudVisible = true;

        void Start()
        {
            Active = forceSimulation || !OVRManager.isHmdPresent;
            if (simRoom) simRoom.SetActive(Active);
            if (!Active) { enabled = false; return; }

            if (rig)
            {
                rig.position = new Vector3(rig.position.x, eyeHeight, rig.position.z);
                m_Yaw = rig.eulerAngles.y;
            }
            var cam = Camera.main;
            if (cam) cam.fieldOfView = fieldOfView;
            BuildHud();
            Debug.Log("[DesktopSimulator] No headset: desktop simulation on (right-drag look, WASD move, left click = trigger, hold to mark, X = B).");
        }

        void OnDisable()
        {
            if (this == null) return;
            AButtonDown = BButtonDown = MenuButtonDown = false;
            ScrollNotches = 0f;
        }

        void OnDestroy() { Active = false; }

        void Update()
        {
            AButtonDown = BButtonDown = MenuButtonDown = false;
            ScrollNotches = 0f;
#if ENABLE_INPUT_SYSTEM
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            if (mouse != null)
            {
                ScrollNotches = mouse.scroll.ReadValue().y / 120f;
                if (mouse.rightButton.isPressed && rig)
                {
                    Vector2 d = mouse.delta.ReadValue() * lookSensitivity;
                    m_Yaw += d.x;
                    m_Pitch = Mathf.Clamp(m_Pitch - d.y, -80f, 80f);
                }
            }
            if (rig) rig.rotation = Quaternion.Euler(m_Pitch, m_Yaw, 0f);

            var roles = SessionRoleManager.Instance;
            bool input = kb != null && !KeyboardCaptured;
            if (roles) roles.HandleOfficeInput(input && kb.xKey.wasPressedThisFrame,
                input && kb.xKey.isPressed, Time.unscaledTime);
            if (!input) { m_XPending = false; return; }

            AButtonDown = kb.cKey.wasPressedThisFrame || kb.pKey.wasPressedThisFrame;
            if (kb.xKey.wasPressedThisFrame)
            {
                m_XPending = true;
                m_XPressedAt = Time.unscaledTime;
            }
            if (kb.xKey.wasReleasedThisFrame)
            {
                BButtonDown = m_XPending && Time.unscaledTime - m_XPressedAt < SessionRoleManager.OfficeHoldSeconds;
                m_XPending = false;
            }
            MenuButtonDown = kb.mKey.wasPressedThisFrame;
            if (ControllerRayPointer.ModalRoot) return;
            if (kb.hKey.wasPressedThisFrame) { m_HudVisible = !m_HudVisible; if (m_Hud) m_Hud.SetActive(m_HudVisible); }
            if (kb.rKey.wasPressedThisFrame) RecallWindow();

            if (rig && !MovementLocked)
            {
                Vector3 move = Vector3.zero;
                if (kb.wKey.isPressed) move += Vector3.forward;
                if (kb.sKey.isPressed) move += Vector3.back;
                if (kb.aKey.isPressed) move += Vector3.left;
                if (kb.dKey.isPressed) move += Vector3.right;
                Vector3 world = Quaternion.Euler(0f, m_Yaw, 0f) * move;
                if (kb.eKey.isPressed) world += Vector3.up;
                if (kb.qKey.isPressed) world += Vector3.down;
                float speed = moveSpeed * (kb.leftShiftKey.isPressed ? 2.5f : 1f);
                var delta = world * speed * Time.deltaTime;
                var session = SessionRoleManager.Instance;
                if (session && session.InWim && session.ActiveOffice != null)
                {
                    if (!DevMenu.IsOpen) session.locomotion.MoveDesktopWim(delta);
                }
                else if (session && session.ActiveOffice != null)
                {
                    if (!DevMenu.IsOpen)
                        rig.position += session.ActiveOffice.Walk(session.eye.transform.position, delta);
                }
                else rig.position += delta;
            }
#endif
        }

        static void RecallWindow()
        {
            var ctl = FindAnyObjectByType<BackTraceUIController>();
            if (ctl && ctl.TryGetComponent<MRPanelPlacer>(out var placer)) placer.Place();
        }

        void BuildHud()
        {
            m_Hud = new GameObject("DesktopSimHUD");
            m_Hud.transform.SetParent(transform, false);
            var canvas = m_Hud.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;
            var scaler = m_Hud.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);

            var bgGo = new GameObject("Panel", typeof(RectTransform));
            bgGo.transform.SetParent(m_Hud.transform, false);
            var bg = bgGo.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.45f);
            bg.raycastTarget = false;
            var rt = (RectTransform)bgGo.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 0f);
            rt.anchoredPosition = new Vector2(16f, 16f);
            rt.sizeDelta = new Vector2(430f, 300f);

            var textGo = new GameObject("Text", typeof(RectTransform));
            textGo.transform.SetParent(bgGo.transform, false);
            m_HudText = textGo.AddComponent<Text>();
            m_HudText.font = font;
            m_HudText.fontSize = 20;
            m_HudText.lineSpacing = 1.1f;
            m_HudText.color = Color.white;
            m_HudText.raycastTarget = false;
            m_HudText.text =
                "桌面模拟（未连接头显）\n" +
                "右键拖动  环顾        WASD  移动\n" +
                "Q / E  下降 / 上升    Shift  加速\n" +
                "鼠标指针 = 右手柄射线\n" +
                "左键 = 食指扳机（点按钮 / 拖动）\n" +
                "对准表面长按左键  创建标注\n" +
                "C / P = A 键  放置现场修复测试点\n" +
                "短按 X = B 键    长按 X 切换办公室\n" +
                "滚轮 = 拖窗口时推远 / 拉近\n" +
                "M = 左手柄菜单键  开发者工具\n" +
                "R  窗口回到面前      H  隐藏说明";
            var trt = (RectTransform)textGo.transform;
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(16f, 10f);
            trt.offsetMax = new Vector2(-12f, -10f);
        }
    }
}


