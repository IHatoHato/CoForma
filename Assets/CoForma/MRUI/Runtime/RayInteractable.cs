using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>
    /// Something a <see cref="ControllerRayPointer"/> can hover, press and drag. Needs a collider on this
    /// object or a child. <c>pointer</c> identifies the controller (two hands can hover at once).
    /// </summary>
    public abstract class RayInteractable : MonoBehaviour
    {
        int m_HoverCount;

        public bool IsHovered => m_HoverCount > 0;
        internal bool BackgroundPriority { get; set; }

        public void SetHover(object pointer, bool on)
        {
            bool was = IsHovered;
            m_HoverCount = Mathf.Max(0, m_HoverCount + (on ? 1 : -1));
            if (was != IsHovered) OnHoverChanged(IsHovered);
        }

        protected virtual void OnDisable()
        {
            if (m_HoverCount > 0) { m_HoverCount = 0; OnHoverChanged(false); }
        }

        protected virtual void OnHoverChanged(bool hovered) { }

        /// <summary>Trigger pressed on this object. Return false to ignore the press.</summary>
        public virtual bool OnPress(object pointer, Ray ray, Vector3 hitPoint) => true;

        public virtual void OnDrag(object pointer, Ray ray) { }

        /// <summary>Trigger released. <paramref name="over"/> = the ray is still on this object.</summary>
        public virtual void OnRelease(object pointer, bool over) { }

        public virtual void OnCancel(object pointer) => OnRelease(pointer, false);
    }
}
