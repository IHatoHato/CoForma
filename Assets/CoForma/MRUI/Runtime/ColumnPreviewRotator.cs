using UnityEngine;

namespace CoForma.MRUI
{
    internal sealed class ColumnPreviewRotator : RayInteractable
    {
        internal ModelPreviewGraphic preview;
        object m_Owner;
        Matrix4x4 m_DragSpace;
        Vector3 m_Last;

        public override bool OnPress(object pointer, Ray ray, Vector3 hitPoint)
        {
            if (m_Owner != null || !preview) return false;
            m_Owner = pointer;
            // Freeze the plane so the card's opening animation cannot turn the post.
            m_DragSpace = transform.worldToLocalMatrix;
            m_Last = m_DragSpace.MultiplyPoint3x4(hitPoint);
            return true;
        }

        public override void OnDrag(object pointer, Ray ray)
        {
            if (m_Owner != pointer || !preview) return;
            var origin = m_DragSpace.MultiplyPoint3x4(ray.origin);
            var direction = m_DragSpace.MultiplyVector(ray.direction);
            if (Mathf.Abs(direction.z) < .0001f) return;
            float distance = (m_Last.z - origin.z) / direction.z;
            if (distance <= 0f) return;
            var current = origin + direction * distance;
            preview.RotateBy(current - m_Last);
            m_Last = current;
        }

        public override void OnRelease(object pointer, bool over)
        {
            if (m_Owner == pointer) m_Owner = null;
        }

        protected override void OnDisable()
        {
            m_Owner = null;
            base.OnDisable();
        }
    }
}
