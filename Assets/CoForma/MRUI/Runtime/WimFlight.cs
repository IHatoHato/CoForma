using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>
    /// Sweeps a head-centred upright capsule through the hall. Applying the inverse of virtual
    /// travel to the hall keeps the passthrough rig, tracked controllers and panels in real space.
    /// </summary>
    internal sealed class WimFlight
    {
        const float Radius = 0.19f;
        const float AboveEyes = 0.12f;
        const float Skin = 0.015f;
        const float MinMovement = 0.00001f;

        readonly Transform m_Hall;
        readonly WallPointManager m_Points;
        readonly float m_TrackingFloor;
        RaycastHit[] m_Hits = new RaycastHit[24];
        Vector3 m_Feet;
        float m_Height, m_Ground;
        bool m_HallChanged;
        Pose m_Upright;
        bool m_Tilted;
        Vector3 m_LastEye, m_LastRight;
        float m_LastPitch;

        internal WimFlight(Transform hall, Transform head, float stageFloor, WallPointManager points)
        {
            m_Hall = hall;
            m_Points = points;
            m_TrackingFloor = m_Ground = stageFloor;
            m_Feet = new Vector3(head.position.x, stageFloor, head.position.z);
            m_Height = HeightAt(head.position.y);
        }

        // Resolve yaw and capsule sweeps in the upright hall. The visual pitch is applied
        // around the eye afterwards, without tilting tracking space or accumulating drift.
        void RestoreUpright()
        {
            if (!m_Tilted) return;
            m_Hall.SetPositionAndRotation(m_Upright.position, m_Upright.rotation);
            m_Tilted = false;
            m_HallChanged = true;
        }

        internal void ApplyLook(Transform head, float pitch)
        {
            if (m_Tilted && Mathf.Abs(m_LastPitch - pitch) < .001f &&
                (head.position - m_LastEye).sqrMagnitude < 1e-8f &&
                (head.right - m_LastRight).sqrMagnitude < 1e-7f) return;
            RestoreUpright();
            if (Mathf.Abs(pitch) > .001f)
            {
                m_Upright = new Pose(m_Hall.position, m_Hall.rotation);
                m_LastPitch = pitch;
                m_LastEye = head.position;
                m_LastRight = head.right;
                Vector3 right = Vector3.ProjectOnPlane(head.right, Vector3.up);
                if (right.sqrMagnitude < .0001f) right = Vector3.right;
                m_Hall.RotateAround(head.position, right.normalized, -pitch);
                m_Tilted = true;
            }
            if (!m_Tilted && !m_HallChanged) return;
            if (m_Points) m_Points.RefreshModelPointPoses();
            Physics.SyncTransforms();
            m_HallChanged = false;
        }

        internal void Turn(float degrees)
        {
            // Rotation about the centre line of the last collision-free capsule is always clear.
            RestoreUpright();
            m_Hall.RotateAround(m_Feet, Vector3.up, -degrees);
            m_HallChanged = true;
        }

        float HeightAt(float eyeY) => Mathf.Max(2f * Radius + Skin, eyeY - m_TrackingFloor + AboveEyes);

        internal void Move(Vector3 head, Vector3 travel)
        {
            float height = HeightAt(head.y);
            Vector3 movement = new Vector3(head.x - m_Feet.x, 0f, head.z - m_Feet.z) + travel;
            if (movement.sqrMagnitude < MinMovement * MinMovement &&
                Mathf.Abs(height - m_Height) < MinMovement) return;
            RestoreUpright();

            // The model includes single-sided surfaces such as eaves. Other physics users keep
            // their normal query settings outside these synchronous body sweeps.
            bool hitBackfaces = Physics.queriesHitBackfaces;
            try
            {
                Physics.queriesHitBackfaces = true;
                Physics.SyncTransforms();
                if (height > m_Height)
                {
                    Vector3 top = m_Feet + Vector3.up * (m_Height - Radius);
                    float rise = height - m_Height;
                    if (Cast(top, top, Vector3.up, rise, out var ceiling))
                        height = m_Height + Mathf.Clamp(ceiling.distance - Skin, 0f, rise);
                }
                m_Height = height;
                MoveAndSlide(movement);
            }
            finally
            {
                Physics.queriesHitBackfaces = hitBackfaces;
            }

            Vector3 acceptedHead = m_Feet + Vector3.up * (m_Height - AboveEyes);
            Vector3 correction = head - acceptedHead;
            if (correction.sqrMagnitude > MinMovement * MinMovement)
            {
                m_Hall.position += correction;
                m_HallChanged = true;
                m_Feet += correction;
                m_Ground += correction.y;
            }
        }

        void MoveAndSlide(Vector3 delta)
        {
            for (int i = 0; i < 3; i++)
            {
                // A virtual floor remains outside the walls even though WIM has no ground mesh.
                delta.y = Mathf.Max(delta.y, m_Ground - m_Feet.y);
                float distance = delta.magnitude;
                if (distance < MinMovement) break;
                Vector3 direction = delta / distance;
                Vector3 bottom = m_Feet + Vector3.up * Radius;
                Vector3 top = m_Feet + Vector3.up * (m_Height - Radius);
                if (!Cast(bottom, top, direction, distance, out var hit))
                {
                    m_Feet += delta;
                    break;
                }
                float step = Mathf.Clamp(hit.distance - Skin, 0f, distance);
                m_Feet += direction * step;
                delta = Vector3.ProjectOnPlane(delta - direction * step, hit.normal);
            }
        }

        bool Cast(Vector3 bottom, Vector3 top, Vector3 direction, float distance, out RaycastHit obstacle)
        {
            int count;
            while (true)
            {
                count = top == bottom
                    ? Physics.SphereCastNonAlloc(top, Radius, direction, m_Hits, distance + Skin, ~0, QueryTriggerInteraction.Ignore)
                    : Physics.CapsuleCastNonAlloc(bottom, top, Radius, direction, m_Hits, distance + Skin, ~0, QueryTriggerInteraction.Ignore);
                if (count < m_Hits.Length) break;
                System.Array.Resize(ref m_Hits, m_Hits.Length * 2);
            }

            obstacle = default;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = m_Hits[i];
                if (hit.distance >= nearest || !hit.collider.transform.IsChildOf(m_Hall) ||
                    Mathf.Abs(Vector3.Dot(hit.normal, direction)) < 0.0001f) continue;
                nearest = hit.distance;
                obstacle = hit;
            }
            return nearest < float.PositiveInfinity;
        }
    }
}
