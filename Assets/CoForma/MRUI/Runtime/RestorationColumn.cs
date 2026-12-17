using UnityEngine;
using UnityEngine.Rendering;

namespace CoForma.MRUI
{
    internal sealed class RestorationColumn : RayInteractable
    {
        static readonly Color HoverColor = new(.45f, .90f, 1f, .95f);
        static readonly Color DragColor = new(.80f, .98f, 1f, 1f);
        MeshFilter m_Filter;
        MeshRenderer m_Renderer;
        CapsuleCollider m_Collider;
        MeshFilter m_OutlineFilter;
        MeshRenderer m_Outline;
        MaterialPropertyBlock m_OutlineProperties;
        ControllerRayPointer m_Grabber;
        Vector3 m_GrabPosition;
        Vector3 m_GrabOffset;
        float m_Distance;
        bool m_Editable;
        static RestorationColumn carried;
        internal static bool AnyCarried => carried;
        internal bool Dragging => m_Grabber;
        internal System.Action Changed;
        float nextSend;
        Quaternion initialRotation;
        Vector3 initialScale;

        internal void Initialize(Material outlineMaterial)
        {
            var visual = new GameObject("Column mesh");
            visual.transform.SetParent(transform, false);
            m_Filter = visual.AddComponent<MeshFilter>();
            m_Renderer = visual.AddComponent<MeshRenderer>();
            m_Renderer.shadowCastingMode = ShadowCastingMode.Off;
            m_Collider = gameObject.AddComponent<CapsuleCollider>();
            m_Collider.isTrigger = true;
            BackgroundPriority = true;

            if (!outlineMaterial) return;
            var outline = new GameObject("Column silhouette");
            outline.transform.SetParent(visual.transform, false);
            m_OutlineFilter = outline.AddComponent<MeshFilter>();
            m_Outline = outline.AddComponent<MeshRenderer>();
            m_Outline.enabled = false;
            m_Outline.sharedMaterial = outlineMaterial;
            m_Outline.shadowCastingMode = ShadowCastingMode.Off;
            m_Outline.receiveShadows = false;
            m_OutlineProperties = new MaterialPropertyBlock();
        }

        internal void SetVersion(Mesh mesh, Material material)
        {
            m_Filter.sharedMesh = mesh;
            m_Renderer.sharedMaterial = material;
            m_Collider.center = mesh.bounds.center;
            m_Collider.height = mesh.bounds.size.y;
            m_Collider.radius = Mathf.Max(mesh.bounds.extents.x, mesh.bounds.extents.z);
            if (!m_Outline) return;
            m_OutlineFilter.sharedMesh = mesh;
            m_OutlineProperties.SetFloat("_MidHeight", mesh.bounds.center.y);
            RefreshHover();
        }

        internal void SetEditable(bool editable)
        {
            if (editable == m_Editable) return;
            m_Editable = editable;
            BackgroundPriority = !editable;
            if (!editable) CancelDrag();
            RefreshHover();
        }

        public override bool OnPress(object pointer, Ray ray, Vector3 hitPoint)
        {
            if (!m_Editable || m_Grabber || pointer is not ControllerRayPointer controller) return false;
            if (carried) return false;
            carried = this;
            m_Grabber = controller;
            initialRotation = transform.localRotation;
            initialScale = transform.localScale;
            m_Distance = Vector3.Distance(ray.origin, hitPoint);
            m_GrabPosition = transform.position;
            m_GrabOffset = m_GrabPosition - hitPoint;
            RefreshHover();
            return true;
        }

        public override void OnDrag(object pointer, Ray ray)
        {
            if (m_Grabber && ReferenceEquals(m_Grabber, pointer))
            {
                var stick = m_Grabber.Thumbstick;
                float dt = Time.unscaledDeltaTime;
                if (Mathf.Abs(stick.x) > .18f)
                    transform.Rotate(Vector3.up, stick.x*105*dt, Space.Self);
                if (Mathf.Abs(stick.y) > .18f)
                {
                    if (OVRInput.Get(OVRInput.Button.PrimaryHandTrigger,m_Grabber.ControllerId))
                        m_Distance = Mathf.Clamp(m_Distance+stick.y*dt*4,.2f,80);
                    else transform.localScale = Vector3.one * Mathf.Clamp(transform.localScale.x*Mathf.Exp(stick.y*dt),.1f,10);
                }
                transform.position = ray.GetPoint(m_Distance) + m_GrabOffset;
                if (Time.unscaledTime >= nextSend) { Changed?.Invoke(); nextSend = Time.unscaledTime+.075f; }
            }
        }

        public override void OnRelease(object pointer, bool over)
        {
            if (!m_Grabber || !ReferenceEquals(m_Grabber, pointer)) return;
            m_Grabber = null;
            carried = null;
            Changed?.Invoke();
            RefreshHover();
        }

        public override void OnCancel(object pointer)
        {
            if (m_Grabber && ReferenceEquals(m_Grabber, pointer)) CancelDrag();
        }

        internal void CancelDrag()
        {
            if (!m_Grabber) return;
            transform.position = m_GrabPosition;
            transform.localRotation = initialRotation;
            transform.localScale = initialScale;
            m_Grabber = null;
            carried = null;
            Changed?.Invoke();
            RefreshHover();
        }

        protected override void OnDisable()
        {
            CancelDrag();
            base.OnDisable();
        }

        protected override void OnHoverChanged(bool hovered) => RefreshHover();

        void RefreshHover()
        {
            if (!m_Outline) return;
            m_Outline.enabled = IsHovered || m_Grabber;
            if (!m_Outline.enabled) return;
            m_OutlineProperties.SetColor("_OutlineColor", m_Grabber ? DragColor : HoverColor);
            m_Outline.SetPropertyBlock(m_OutlineProperties);
        }
    }
}
