using System;
using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CoForma.MRUI
{
    /// <summary>
    /// BackTrace point dialog (Figma "Frame 21" layout): marker thumbnail, title, "marked by" line, body text or a
    /// name field, and Cancel / action buttons. Two modes:
    /// <list type="bullet">
    /// <item>Add: the user names the new point (Quest system keyboard; the editor uses the PC keyboard).</item>
    /// <item>Delete: confirms removing the aimed point.</item>
    /// </list>
    /// Opens in front of the user (world-locked while open) with a soft spring pop and dims the passthrough.
    /// </summary>
    [AddComponentMenu("CoForma/UI/Point Popup")]
    public class PointPopup : MonoBehaviour
    {
        public enum Mode { Add, Delete }

        [Header("Parts")]
        public CanvasGroup group;
        public Transform scaleRoot;
        public Text thumbInitial;
        public Text title;
        public Text subtitle;
        public Text body;
        public GameObject nameField;
        public Text nameText;
        public RayButton nameButton;
        public RayButton cancelButton;
        public RayButton confirmButton;
        public Text confirmLabel;
        public Text caret;

        [Header("Placement")]
        public float distance = 1.1f;

        [Header("Look")]
        public string placeholder = "Name this point";
        public Color nameColor = Color.white;
        public Color placeholderColor = new Color(1f, 1f, 1f, 0.45f);
        [Range(-1f, 0f)] public float passthroughDim = -0.35f;

        public bool IsOpen { get; private set; }
        /// <summary>True while a name is being typed in an Add dialog (the desktop simulator pauses its keys).</summary>
        public static bool TypingActive { get; private set; }
        public Mode CurrentMode { get; private set; }
        public string EnteredName => m_Name;

        Spring m_Show = new Spring(0.36f, 0.82f, 0f);
        Action<bool, string> m_OnClose;
        string m_Name = "";
        TouchScreenKeyboard m_Keyboard;
        OVRPassthroughLayer m_Passthrough;
        float m_DimApplied = float.NaN;

        void Awake()
        {
            if (cancelButton) cancelButton.onClick.AddListener(() => Close(false));
            if (confirmButton) confirmButton.onClick.AddListener(() => Close(true));
            if (nameButton) nameButton.onClick.AddListener(OpenKeyboard);
            m_Show.Snap(0f);
            ApplyShow(0f);
            m_Passthrough = FindAnyObjectByType<OVRPassthroughLayer>();
        }

        /// <summary>Add mode: ask for a name. Callback: (confirmed, name).</summary>
        public void OpenAdd(string author, Action<bool, string> onClose) =>
            OpenNameField("New Point", "Add", "", author, onClose);

        public void OpenRename(string pointName, string author, Action<bool, string> onClose) =>
            OpenNameField("Edit Point", "Save", pointName, author, onClose);

        void OpenNameField(string heading, string action, string name, string author, Action<bool, string> onClose)
        {
            CurrentMode = Mode.Add;
            m_Name = name;
            title.text = heading;
            subtitle.text = "marked by " + author;
            body.gameObject.SetActive(false);
            nameField.SetActive(true);
            confirmLabel.text = action;
            RefreshName();
            Open(onClose);
            OpenKeyboard();
        }

        /// <summary>Delete mode: confirm removing a point. Callback: (confirmed, name).</summary>
        public void OpenDelete(string pointName, string author, Action<bool, string> onClose, bool model = false)
        {
            CurrentMode = Mode.Delete;
            m_Name = pointName;
            title.text = pointName;
            subtitle.text = model ? "3D Model" : "marked by " + author;
            body.text = model ? "Remove this model and keep the point and its notes?" :
                "This point will be removed from this space.";
            body.gameObject.SetActive(true);
            nameField.SetActive(false);
            confirmLabel.text = "Delete";
            thumbInitial.text = WallPoint.InitialOf(pointName);
            Open(onClose);
        }

        void Open(Action<bool, string> onClose)
        {
            m_OnClose = onClose;
            IsOpen = true;
            TypingActive = CurrentMode == Mode.Add;
            PlaceInFront();
            ControllerRayPointer.ModalRoot = transform;
            gameObject.SetActive(true);
            m_Show.target = 1f;
        }

        public void Close(bool confirmed)
        {
            if (!IsOpen) return;
            IsOpen = false;
            if (ControllerRayPointer.ModalRoot == transform) ControllerRayPointer.ModalRoot = null;
            TypingActive = false;
            m_Show.target = 0f;
            if (m_Keyboard != null) { m_Keyboard.active = false; m_Keyboard = null; }
            var cb = m_OnClose;
            m_OnClose = null;
            cb?.Invoke(confirmed, m_Name);
        }

        void PlaceInFront()
        {
            var session = SessionRoleManager.Instance;
            var cam = session && session.eye ? session.eye : Camera.main;
            if (!cam) return;
            var eye = cam.transform;
            transform.SetPositionAndRotation(eye.position + eye.forward * distance, eye.rotation);
        }

        // ------------------------------------------------------------------ name entry

        void OpenKeyboard()
        {
            if (CurrentMode != Mode.Add || !IsOpen) return;
            if (TouchScreenKeyboard.isSupported)
                m_Keyboard = TouchScreenKeyboard.Open(m_Name, TouchScreenKeyboardType.Default, false, false, false, false, placeholder);
        }

        void RefreshName()
        {
            bool empty = string.IsNullOrEmpty(m_Name);
            if (nameText)
            {
                nameText.text = empty ? placeholder : m_Name;
                nameText.color = empty ? placeholderColor : nameColor;
            }
            if (thumbInitial) thumbInitial.text = WallPoint.InitialOf(m_Name);
        }

        public void SetName(string name)
        {
            m_Name = name ?? "";
            RefreshName();
        }

        void Update()
        {
            float s = m_Show.Step(Time.deltaTime);
            ApplyShow(s);
            if (!IsOpen && s < 0.01f && m_Show.target == 0f)
            {
                ApplyShow(0f);
                gameObject.SetActive(false);
                return;
            }
            if (!IsOpen || CurrentMode != Mode.Add) return;

            if (m_Keyboard != null)
            {
                if (m_Keyboard.text != m_Name) SetName(m_Keyboard.text);
                if (m_Keyboard.status == TouchScreenKeyboard.Status.Done) { m_Keyboard = null; }
                else if (m_Keyboard.status == TouchScreenKeyboard.Status.Canceled || m_Keyboard.status == TouchScreenKeyboard.Status.LostFocus) m_Keyboard = null;
            }
#if ENABLE_INPUT_SYSTEM // PC keyboard: Editor and desktop simulation (and a Bluetooth keyboard on Quest)
            else EditorTyping();
#endif
            if (caret) caret.enabled = m_Keyboard != null || Application.isEditor ? (Time.time % 1f) < 0.55f : false;
        }

#if ENABLE_INPUT_SYSTEM // PC keyboard: Editor and desktop simulation (and a Bluetooth keyboard on Quest)
        bool m_Hooked;
        void OnEnable()
        {
            if (Keyboard.current != null && !m_Hooked) { Keyboard.current.onTextInput += OnText; m_Hooked = true; }
        }
#endif
        void OnDisable()
        {
            if (IsOpen) Close(false);
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && m_Hooked) { Keyboard.current.onTextInput -= OnText; m_Hooked = false; }
#endif
        }
#if ENABLE_INPUT_SYSTEM
        void OnText(char c)
        {
            if (!IsOpen || CurrentMode != Mode.Add || char.IsControl(c)) return;
            SetName(m_Name + c);
        }
        void EditorTyping()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.backspaceKey.wasPressedThisFrame && m_Name.Length > 0) SetName(m_Name.Substring(0, m_Name.Length - 1));
            if (kb.enterKey.wasPressedThisFrame) Close(true);
            if (kb.escapeKey.wasPressedThisFrame) Close(false);
        }
#endif

        // ------------------------------------------------------------------ look

        void ApplyShow(float s)
        {
            if (group) group.alpha = Mathf.Clamp01(s);
            if (scaleRoot) scaleRoot.localScale = Vector3.one * Mathf.LerpUnclamped(0.88f, 1f, s);
            // Buttons only react once the dialog is (almost) fully shown.
            bool live = IsOpen && s > 0.6f;
            if (cancelButton) cancelButton.interactable = live;
            if (confirmButton) confirmButton.interactable = live;
            if (nameButton) nameButton.interactable = live;

            float dim = passthroughDim * Mathf.Clamp01(s);
            if (m_Passthrough && !Mathf.Approximately(dim, m_DimApplied))
            {
                m_Passthrough.SetBrightnessContrastSaturation(dim, 0f, dim * 0.5f);
                m_DimApplied = dim;
            }
        }
    }
}
