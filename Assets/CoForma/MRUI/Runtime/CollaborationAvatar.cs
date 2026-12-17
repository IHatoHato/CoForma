using Unity.Netcode;
using UnityEngine;
using UnityEngine.XR;

namespace CoForma.MRUI
{
    // One head and two controller poses, in the shared hall's local coordinates.
    sealed class CollaborationAvatar
    {
        const int PartCount = 3;
        public const int PacketSize = sizeof(byte) + PartCount * 7 * sizeof(float);
        const float TrackingTimeout = 0.75f;
        const float HandGrace = .55f;
        const float FollowSpeed = 22f;

        readonly SessionRoleManager m_Roles;
        readonly OVRCameraRig m_Rig;
        readonly GameObject[] m_Prefabs;
        readonly GameObject[] m_Visuals = new GameObject[PartCount];
        readonly Pose[] m_Poses = new Pose[PartCount];
        readonly float[] m_LastValid = new float[PartCount];
        GameObject m_Root;
        GameObject m_Headset;
        Transform m_Marker;
        Mesh m_MarkerMesh;
        Material m_MarkerGlass;
        UnityEngine.UI.Text m_Initials;
        const float MarkerRadius = .105f;
        public bool UseMarker { get; set; }
        byte m_Tracked;
        byte m_Sent, m_Latest;
        float m_ReceivedAt;

        internal string LocalHands => Hands(m_Sent, m_Sent);
        internal string PeerHands => Hands(m_Latest, m_Tracked);

        static string Hands(byte live, byte visible)
        {
            if ((visible & 1) == 0) return "无姿态";
            string State(int bit) => (live & bit) != 0 ? "正常" : (visible & bit) != 0 ? "保持" : "丢失";
            return $"左{State(2)}  右{State(4)}";
        }

        public CollaborationAvatar(SessionRoleManager roles, GameObject head, GameObject left, GameObject right)
        {
            m_Roles = roles;
            m_Rig = roles.rig ? roles.rig.GetComponent<OVRCameraRig>() : null;
            m_Prefabs = new[] { head, left, right };
        }

        public bool WritePose(FastBufferWriter writer)
        {
            if (!m_Roles.LocatedInHall)
            {
                // Send a tracking stop on the same sequenced channel as movement.
                if (m_Sent == 0) return false;
                m_Sent = 0;
                writer.WriteValueSafe(m_Sent);
                return true;
            }
            m_Sent = 0;
            if (!m_Rig) return false;
            Transform head = m_Roles.eye.transform;
            Pose left = default, right = default;
            bool hasHead = OVRManager.isHmdPresent && OVRManager.hasVrFocus;
            byte tracked = 0;
            if (hasHead)
            {
                tracked = 1;
                if (TryController(true, out left)) tracked |= 2;
                if (TryController(false, out right)) tracked |= 4;
            }

            m_Sent = tracked;
            writer.WriteValueSafe(tracked);
            Matrix4x4 toHall = m_Roles.worldModel.worldToLocalMatrix;
            Quaternion toHallRotation = Quaternion.Inverse(m_Roles.worldModel.rotation);
            WritePart(writer, new Pose(head.position, head.rotation), hasHead, toHall, toHallRotation);
            WritePart(writer, left, (tracked & 2) != 0, toHall, toHallRotation);
            WritePart(writer, right, (tracked & 4) != 0, toHall, toHallRotation);
            return true;
        }

        bool TryController(bool left, out Pose pose)
        {
            pose = default;
            var space = m_Rig.trackingSpace;
            if (!space) return false;
            var side = left ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
            // The rig's hand anchor may switch to optical hands. Sample the Touch node explicitly.
            // OpenXR can still supply a valid estimated pose during partial occlusion.
            if (OVRInput.IsControllerConnected(side) &&
                (OVRInput.GetControllerPositionTracked(side) || OVRInput.GetControllerPositionValid(side)) &&
                (OVRInput.GetControllerOrientationTracked(side) || OVRInput.GetControllerOrientationValid(side)) &&
                TryWorldPose(space, OVRInput.GetLocalControllerPosition(side),
                    OVRInput.GetLocalControllerRotation(side), out pose)) return true;

            // Reacquire on each fallback: a sleeping controller can return with a new device ID.
            var device = InputDevices.GetDeviceAtXRNode(left ? XRNode.LeftHand : XRNode.RightHand);
            if (!device.isValid || (device.characteristics & InputDeviceCharacteristics.Controller) == 0 ||
                !device.TryGetFeatureValue(CommonUsages.devicePosition, out var position) ||
                !device.TryGetFeatureValue(CommonUsages.deviceRotation, out var rotation)) return false;
            const InputTrackingState required = InputTrackingState.Position | InputTrackingState.Rotation;
            if (device.TryGetFeatureValue(CommonUsages.trackingState, out var state))
            {
                if ((state & required) != required) return false;
            }
            else if (!device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked)
                return false;
            return TryWorldPose(space, position, rotation, out pose);
        }

        bool TryWorldPose(Transform space, Vector3 local, Quaternion rotation, out Pose pose)
        {
            pose = default;
            // Missing samples sometimes come through as the tracking origin and identity rotation.
            if (!(local.sqrMagnitude > .000001f && Mathf.Abs(Quaternion.Dot(rotation, rotation)-1f) < .1f))
                return false;
            var position = space.TransformPoint(local);
            if (!((position - m_Roles.eye.transform.position).sqrMagnitude < 2.5f * 2.5f)) return false;
            pose = new Pose(position, space.rotation * rotation.normalized);
            return true;
        }

        static void WritePart(FastBufferWriter writer, Pose part, bool tracked,
            Matrix4x4 toHall, Quaternion toHallRotation)
        {
            writer.WriteValueSafe(tracked ? toHall.MultiplyPoint3x4(part.position) : Vector3.zero);
            writer.WriteValueSafe(tracked ? toHallRotation * part.rotation : Quaternion.identity);
        }

        public void ReadPose(FastBufferReader reader, float now)
        {
            reader.ReadValueSafe(out byte tracked);
            // Focus loss is explicit. Never carry stale hands into a new session.
            if ((tracked & 1) == 0) { Hide(); return; }
            if (reader.Length - reader.Position != PacketSize - 1) return;
            m_Latest = 0;
            for (int i = 0; i < PartCount; i++)
            {
                reader.ReadValueSafe(out Vector3 position);
                reader.ReadValueSafe(out Quaternion rotation);
                float length = Quaternion.Dot(rotation, rotation);
                if ((tracked & (1 << i)) == 0 ||
                    !(position.sqrMagnitude < 1000000f && length > 0.9f && length < 1.1f))
                {
                    if (i == 0) { Hide(); return; }
                    continue;
                }
                m_Poses[i] = new Pose(position, rotation.normalized);
                m_LastValid[i] = now;
                m_Latest |= (byte)(1 << i);
                m_Tracked |= (byte)(1 << i);
            }
            m_ReceivedAt = now;
        }

        public void Render(float now)
        {
            if (m_Tracked == 0 || now - m_ReceivedAt > TrackingTimeout)
            {
                Hide();
                return;
            }
            // The miniature can still show the peer while the local user is outside the hall.
            if (!m_Roles.LocatedInHall)
            {
                HideVisuals();
                return;
            }

            if (!m_Root)
            {
                m_Root = new GameObject("Remote Avatar");
                // Both styles share the same smoothed eye pose and proximity cutoff.
                m_Visuals[0] = new GameObject("Tracked head");
                m_Visuals[0].transform.SetParent(m_Root.transform, false);
                m_Visuals[0].SetActive(false);
                m_Headset = Object.Instantiate(m_Prefabs[0], m_Visuals[0].transform);
                for (int i = 1; i < PartCount; i++)
                {
                    m_Visuals[i] = Object.Instantiate(m_Prefabs[i], m_Root.transform);
                    foreach (var skin in m_Visuals[i].GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (skin.enabled) skin.updateWhenOffscreen = true;
                    m_Visuals[i].SetActive(false);
                }
            }

            var hall = m_Roles.worldModel.localToWorldMatrix;
            var hallRotation = m_Roles.worldModel.rotation;
            float blend = 1f - Mathf.Exp(-FollowSpeed * Time.unscaledDeltaTime);
            for (int i = 0; i < PartCount; i++)
            {
                var visual = m_Visuals[i];
                if (i != 0 && now - m_LastValid[i] > HandGrace)
                {
                    m_Tracked = (byte)(m_Tracked & ~(1 << i));
                    m_Latest = (byte)(m_Latest & ~(1 << i));
                }
                bool tracked = (m_Tracked & (1 << i)) != 0;
                // Both participants can occupy the same entrance. Keep the local view clear.
                if (tracked && i == 0 && (hall.MultiplyPoint3x4(m_Poses[0].position) -
                    m_Roles.eye.transform.position).sqrMagnitude < .35f * .35f) tracked = false;
                if (tracked)
                {
                    var part = visual.transform;
                    var target = m_Poses[i];
                    Vector3 position = hall.MultiplyPoint3x4(target.position);
                    Quaternion rotation = hallRotation * target.rotation;
                    float t = visual.activeSelf ? blend : 1f;
                    part.SetPositionAndRotation(Vector3.Lerp(part.position, position, t),
                        Quaternion.Slerp(part.rotation, rotation, t));
                }
                if (visual.activeSelf != tracked) visual.SetActive(tracked);
            }
            if (m_Visuals[0].activeSelf) UpdateHead();
        }

        void UpdateHead()
        {
            bool showMarker = UseMarker && m_Roles.tracker.headMaterial;
            if (showMarker && !m_Marker) BuildMarker();
            if (m_Headset.activeSelf == showMarker) m_Headset.SetActive(!showMarker);
            if (m_Marker && m_Marker.gameObject.activeSelf != showMarker)
                m_Marker.gameObject.SetActive(showMarker);
            if (!showMarker) return;

            var eye = m_Roles.eye.transform;
            var view = (m_Marker.position - eye.position).normalized;
            m_Initials.transform.SetPositionAndRotation(m_Marker.position - view * (MarkerRadius + .002f),
                Quaternion.LookRotation(view, eye.up));
            m_Initials.text = m_Roles.PeerInitials;
        }

        void BuildMarker()
        {
            var anchor = m_Visuals[0].transform;
            m_MarkerMesh = MiniatureUserTracker.Sphere(MarkerRadius, 32, 20);
            // Draw just before the world-space UI text (transparent queue 3000).
            m_MarkerGlass = new Material(m_Roles.tracker.headMaterial) { renderQueue = 2999 };
            // In the full-size hall, walls should occlude the collaborator.
            m_MarkerGlass.SetFloat("_HiddenAlpha", 0f);
            m_Marker = MiniatureUserTracker.Part("Teal head", anchor, m_MarkerMesh,
                m_MarkerGlass, anchor.gameObject.layer);
            SharedMiniature.TintPeerHead(m_Marker);

            var canvas = new GameObject("Role badge", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
            canvas.transform.SetParent(m_Marker, false);
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = m_Roles.eye;
            canvas.transform.localScale = Vector3.one * (MarkerRadius / 120f);
            var label = new GameObject("Initials", typeof(RectTransform), typeof(UnityEngine.UI.Text));
            m_Initials = label.GetComponent<UnityEngine.UI.Text>();
            m_Initials.transform.SetParent(canvas.transform, false);
            m_Initials.rectTransform.sizeDelta = new Vector2(220f, 140f);
            var popup = m_Roles.wallPoints ? m_Roles.wallPoints.popup : null;
            m_Initials.font = popup && popup.title && popup.title.font
                ? popup.title.font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            m_Initials.fontSize = 74;
            m_Initials.alignment = TextAnchor.MiddleCenter;
            m_Initials.raycastTarget = false;
        }

        internal bool TryGetPeerHeadInHall(out Pose pose)
        {
            pose = m_Poses[0];
            return (m_Tracked & 1) != 0 && Time.unscaledTime - m_ReceivedAt <= TrackingTimeout;
        }

        public void Hide()
        {
            m_Latest = m_Tracked = 0;
            HideVisuals();
        }

        void HideVisuals()
        {
            if (m_Root)
                foreach (var visual in m_Visuals) visual.SetActive(false);
        }

        public void Dispose()
        {
            if (m_Root) Object.Destroy(m_Root);
            if (m_MarkerMesh) Object.Destroy(m_MarkerMesh);
            if (m_MarkerGlass) Object.Destroy(m_MarkerGlass);
        }
    }
}
