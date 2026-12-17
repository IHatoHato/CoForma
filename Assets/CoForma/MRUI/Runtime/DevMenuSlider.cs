using System;
using UnityEngine;

namespace CoForma.MRUI
{
    [AddComponentMenu("")]
    public sealed class DevMenuSlider : RayInteractable
    {
        const float Width = 220f;
        RectTransform m_Track;
        FigmaRect m_Fill, m_Thumb;
        Action<float> m_SetValue;
        Action m_Refresh;
        object m_Owner;

        internal bool Interactable { get; set; }

        internal static DevMenuSlider Create(RectTransform parent, Func<float> getValue, Action<float> setValue, Action refresh)
        {
            var material = parent.GetComponentInChildren<FigmaRect>().material;
            var track = Shape("Slider", parent, new Vector2(95f, 0f), new Vector2(Width, 8f),
                new Color(1f, 1f, 1f, .35f), material);
            var collider = track.gameObject.AddComponent<BoxCollider>();
            collider.isTrigger = true;
            collider.size = new Vector3(Width + 32f, 88f, 30f);

            var slider = track.gameObject.AddComponent<DevMenuSlider>();
            slider.m_Track = track.rectTransform;
            slider.m_Fill = Shape("Fill", slider.m_Track, Vector2.zero, new Vector2(Width, 8f),
                new Color(.36f, .75f, 1f), material);
            slider.m_Thumb = Shape("Thumb", slider.m_Track, Vector2.zero, new Vector2(26f, 26f), Color.white, material);
            slider.m_SetValue = setValue;
            slider.m_Refresh = refresh;
            slider.Draw(getValue());
            return slider;
        }

        public override bool OnPress(object pointer, Ray ray, Vector3 hitPoint)
        {
            if (!Interactable || m_Owner != null) return false;
            m_Owner = pointer;
            SetFromPoint(hitPoint);
            return true;
        }

        public override void OnDrag(object pointer, Ray ray)
        {
            if (!Interactable || pointer != m_Owner) return;
            if (new Plane(m_Track.forward, m_Track.position).Raycast(ray, out float distance))
                SetFromPoint(ray.GetPoint(distance));
        }

        public override void OnRelease(object pointer, bool over)
        {
            if (pointer == m_Owner) Finish();
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            if (m_Owner != null) Finish();
        }

        void Finish()
        {
            m_Owner = null;
            PlayerPrefs.Save();
        }

        void SetFromPoint(Vector3 point)
        {
            float value = Mathf.Clamp01(m_Track.InverseTransformPoint(point).x / Width + .5f);
            m_SetValue(value);
            Draw(value);
            m_Refresh();
        }

        void Draw(float value)
        {
            float extent = Width * Mathf.Clamp01(value);
            m_Fill.gameObject.SetActive(extent > 0f);
            m_Fill.rectTransform.sizeDelta = new Vector2(extent, 8f);
            m_Fill.rectTransform.anchoredPosition = new Vector2((extent - Width) * .5f, 0f);
            m_Thumb.rectTransform.anchoredPosition = new Vector2(extent - Width * .5f, 0f);
        }

        static FigmaRect Shape(string name, Transform parent, Vector2 center, Vector2 size, Color color, Material material)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
            rect.anchoredPosition = center;
            rect.sizeDelta = size;
            var graphic = go.AddWorldGraphic<FigmaRect>();
            graphic.material = material;
            graphic.color = color;
            graphic.radius = size.y * .5f;
            graphic.raycastTarget = false;
            return graphic;
        }
    }
}
