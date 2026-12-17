using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    /// <summary>
    /// Developer tools menu. The left controller's menu button (≡) opens / closes it in front of the user
    /// (desktop simulation: M). Same glass look as the point dialog.
    /// <para>Extending it: anything can add entries at any time, before or after the menu exists —</para>
    /// <code>
    /// DevMenu.AddButton("Reload points", () => mgr.Reload());
    /// DevMenu.AddToggle("Show colliders", () => show, v => show = v);
    /// DevMenu.AddChoice("Role", new[] { "On-site", "Remote" }, () => (int)role, i => SetRole(i));
    /// </code>
    /// or implement <see cref="IDevMenuProvider"/> on a MonoBehaviour in the scene (picked up when the menu starts).
    /// Entries are sorted by <c>order</c>, then by registration. Each call returns a <see cref="DevMenu.Item"/>
    /// handle that can be removed or refreshed.
    /// </summary>
    [AddComponentMenu("CoForma/UI/Dev Menu")]
    public class DevMenu : MonoBehaviour
    {
        // ------------------------------------------------------------------ public API

        public enum Kind { Button, Toggle, Choice, Slider }

        public sealed class Item
        {
            public string label;
            public Kind kind;
            public int order;
            internal Action onClick;
            internal Func<bool> getBool;
            internal Action<bool> setBool;
            internal string[] options;
            internal Func<int> getIndex;
            internal Action<int> setIndex;
            internal Func<float> getSlider;
            internal Action<float> setSlider;
            internal Func<float, string> formatSlider;
            internal Func<bool> visible;
            internal int seq;
            internal Row row;

            /// <summary>Text shown on the right of the row.</summary>
            public string Value
            {
                get
                {
                    switch (kind)
                    {
                        case Kind.Toggle: return getBool != null && getBool() ? "On" : "Off";
                        case Kind.Slider: return formatSlider(getSlider());
                        case Kind.Choice:
                            if (options == null || options.Length == 0) return "";
                            int i = getIndex != null ? getIndex() : 0;
                            return options[Mathf.Clamp(i, 0, options.Length - 1)] + "  ›";
                        default: return "›";
                    }
                }
            }

            internal void Activate()
            {
                switch (kind)
                {
                    case Kind.Button: onClick?.Invoke(); break;
                    case Kind.Toggle: setBool?.Invoke(!(getBool != null && getBool())); break;
                    case Kind.Choice:
                        if (options != null && options.Length > 0)
                            setIndex?.Invoke(((getIndex != null ? getIndex() : 0) + 1) % options.Length);
                        break;
                }
            }

            public void Remove() => DevMenu.Remove(this);
        }

        /// <summary>Implement on any scene MonoBehaviour to add entries when the menu starts.</summary>
        public interface IDevMenuProvider
        {
            void AddDevMenuItems();
        }

        public static DevMenu Instance { get; private set; }
        public static bool IsOpen => Instance && Instance.m_Open;
        internal event Action RowsRebuilt;

        static readonly List<Item> s_Items = new List<Item>();
        static int s_Seq;

        public static Item AddButton(string label, Action onClick, int order = 0) =>
            Add(new Item { label = label, kind = Kind.Button, onClick = onClick, order = order });

        public static Item AddToggle(string label, Func<bool> get, Action<bool> set, int order = 0) =>
            Add(new Item { label = label, kind = Kind.Toggle, getBool = get, setBool = set, order = order });

        /// <summary>A row that cycles through <paramref name="options"/> on each click.</summary>
        public static Item AddChoice(string label, string[] options, Func<int> get, Action<int> set, int order = 0) =>
            Add(new Item { label = label, kind = Kind.Choice, options = options, getIndex = get, setIndex = set, order = order });

        internal static void AddSlider(string label, Func<float> get, Action<float> set, Func<float, string> format,
            Func<bool> visible, int order) => Add(new Item
            {
                label = label, kind = Kind.Slider, getSlider = get, setSlider = set,
                formatSlider = format, visible = visible, order = order
            });

        internal static void RefreshRows()
        {
            if (Instance) Instance.m_Dirty = true;
        }

        public static Item Add(Item item)
        {
            item.seq = s_Seq++;
            s_Items.Add(item);
            if (Instance) Instance.m_Dirty = true;
            return item;
        }

        public static void Remove(Item item)
        {
            if (item == null || !s_Items.Remove(item)) return;
            if (Instance) Instance.m_Dirty = true;
        }

        /// <summary>Re-reads every row's value (call after changing state from outside the menu).</summary>
        public static void Refresh()
        {
            if (Instance) Instance.RefreshValues();
        }

        // ------------------------------------------------------------------ scene parts (set by the builder)

        [Header("Parts")]
        public Canvas canvas;
        public CanvasGroup group;
        public Transform scaleRoot;
        public RectTransform glass;
        [Tooltip("Row template (inactive). Cloned once per entry and stacked downwards.")]
        public RayButton rowTemplate;
        public RayButton closeButton;
        public Text emptyLabel;

        [Header("Layout (canvas px)")]
        public float firstRowY = 170f;
        public float rowPitch = 112f;
        public float bottomPadding = 34f;

        [Header("Placement")]
        public float distance = 1.0f;
        public float below = 0.08f;

        [Header("Input")]
        [Tooltip("Menu button of the left Touch controller.")]
        public OVRInput.Button toggleButton = OVRInput.Button.Start;
        public OVRInput.Controller toggleController = OVRInput.Controller.LTouch;

        internal sealed class Row
        {
            public RayButton button;
            public DevMenuSlider slider;
            public RectTransform rect;
            public Text label, value;
        }

        readonly List<Row> m_Rows = new List<Row>();
        Spring m_Show = new Spring(0.36f, 0.82f, 0f);
        bool m_Open, m_Dirty = true;
        float m_TemplateY;

        void Awake()
        {
            Instance = this;
            if (rowTemplate)
            {
                rowTemplate.gameObject.SetActive(false);
                m_TemplateY = ((RectTransform)rowTemplate.transform).anchoredPosition.y;
            }
            if (closeButton) closeButton.onClick.AddListener(Close);
            m_Show.Snap(0f);
            ApplyShow(0f);
        }

        void Start()
        {
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
                if (mb is IDevMenuProvider p) p.AddDevMenuItems();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void Toggle() { if (m_Open) Close(); else Open(); }

        public void Open()
        {
            if (m_Dirty) Rebuild();
            RefreshValues();
            PlaceInFront();
            m_Open = true;
            m_Show.target = 1f;
            if (canvas) canvas.gameObject.SetActive(true);
        }

        public void Close()
        {
            m_Open = false;
            m_Show.target = 0f;
        }

        void Update()
        {
            if (OVRInput.GetDown(toggleButton, toggleController) || DesktopSimulator.MenuButtonDown)
                Toggle();

            if (m_Dirty && m_Open) { Rebuild(); RefreshValues(); }

            float s = m_Show.Step(Time.deltaTime);
            ApplyShow(s);
            if (!m_Open && s < 0.01f && canvas && canvas.gameObject.activeSelf)
                canvas.gameObject.SetActive(false);
        }

        void PlaceInFront()
        {
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 fwd = cam.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            transform.SetPositionAndRotation(cam.transform.position + fwd * distance - Vector3.up * below,
                Quaternion.LookRotation(fwd, Vector3.up));
        }

        void ApplyShow(float s)
        {
            if (group) group.alpha = Mathf.Clamp01(s);
            if (scaleRoot) scaleRoot.localScale = Vector3.one * Mathf.LerpUnclamped(0.88f, 1f, s);
            bool live = m_Open && s > 0.6f;
            if (closeButton) closeButton.interactable = live;
            foreach (var r in m_Rows)
            {
                if (r.slider) r.slider.Interactable = live;
                else r.button.interactable = live;
            }
        }

        // ------------------------------------------------------------------ rows

        void Rebuild()
        {
            m_Dirty = false;
            foreach (var r in m_Rows) if (r.button) Destroy(r.button.gameObject);
            m_Rows.Clear();
            if (!rowTemplate) return;

            s_Items.Sort((a, b) => a.order != b.order ? a.order.CompareTo(b.order) : a.seq.CompareTo(b.seq));
            for (int i = 0; i < s_Items.Count; i++)
            {
                var item = s_Items[i];
                item.row = null;
                if (item.visible != null && !item.visible()) continue;
                var go = Instantiate(rowTemplate.gameObject, rowTemplate.transform.parent);
                go.name = "Row_" + item.label;
                go.SetActive(true);
                var row = new Row
                {
                    button = go.GetComponent<RayButton>(),
                    rect = (RectTransform)go.transform,
                    label = FindText(go.transform, "Label"),
                    value = FindText(go.transform, "Value"),
                };
                var p = row.rect.anchoredPosition;
                p.y = m_TemplateY - m_Rows.Count * rowPitch;
                row.rect.anchoredPosition = p;
                if (row.label) row.label.text = item.label;
                if (item.kind == Kind.Slider)
                {
                    row.button.enabled = false;
                    if (go.TryGetComponent<BoxCollider>(out var collider)) collider.enabled = false;
                    row.slider = DevMenuSlider.Create(row.rect, item.getSlider, item.setSlider, RefreshValues);
                }
                else
                {
                    row.button.onClick.RemoveAllListeners();
                    row.button.onClick.AddListener(() => { item.Activate(); RefreshValues(); });
                }
                item.row = row;
                m_Rows.Add(row);
            }
            if (emptyLabel) emptyLabel.gameObject.SetActive(m_Rows.Count == 0);
            Resize(Mathf.Max(1, m_Rows.Count));
            RowsRebuilt?.Invoke();
        }

        static Text FindText(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Text>(true))
                if (t.name == name) return t;
            return null;
        }

        // Grows the glass and canvas downwards to fit the rows (top edge stays put, centre re-placed).
        void Resize(int rows)
        {
            float h = firstRowY + rows * rowPitch + bottomPadding - (rowPitch - RowHeight());
            if (glass)
            {
                var sd = glass.sizeDelta;
                glass.sizeDelta = new Vector2(sd.x, h);
                var ap = glass.anchoredPosition;
                glass.anchoredPosition = new Vector2(ap.x, -h * 0.5f);
            }
        }

        float RowHeight() => rowTemplate ? ((RectTransform)rowTemplate.transform).sizeDelta.y : rowPitch;

        void RefreshValues()
        {
            foreach (var item in s_Items)
                if (item.row != null && item.row.value) item.row.value.text = item.Value;
        }
    }
}
