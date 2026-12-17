using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CoForma.MRUI
{
    // Only the model revision and the peer marker are shared. Each turntable is local.
    sealed class SharedMiniature
    {
        const string Message = "CoForma.MiniatureRevision.v1";
        readonly MiniatureUserTracker tracker;
        readonly MiniatureRotator rotator;
        NetworkManager network;
        ulong peer;
        readonly SessionRoleManager roles;
        Transform peerMarker, initials, direction;
        UnityEngine.UI.Text badge;
        Mesh bodyMesh, headMesh, directionMesh;
        Material peerGlass;

        public SharedMiniature(SessionRoleManager roles)
        {
            this.roles = roles;
            tracker = roles.tracker;
            if (tracker) rotator = tracker.GetComponentInChildren<MiniatureRotator>(true);
        }

        public void Connect(NetworkManager manager, ulong peerId)
        {
            Disconnect();
            if (!rotator) return;
            network = manager;
            peer = peerId;
            network.CustomMessagingManager.RegisterNamedMessageHandler(Message, Receive);
            if (network.IsHost) return;
            using var request = new FastBufferWriter(1, Allocator.Temp);
            request.WriteValueSafe((byte)0);
            network.CustomMessagingManager.SendNamedMessage(Message, peer, request, NetworkDelivery.ReliableSequenced);
        }

        void Receive(ulong sender, FastBufferReader reader)
        {
            if (!network || sender != peer) return;
            int length = reader.Length - reader.Position;
            if (network.IsHost)
            {
                if (length != 1) return;
                using var response = new FastBufferWriter(sizeof(int), Allocator.Temp);
                response.WriteValueSafe(rotator.modelRevisionDate);
                network.CustomMessagingManager.SendNamedMessage(Message, peer, response, NetworkDelivery.ReliableSequenced);
            }
            else if (length == sizeof(int))
            {
                reader.ReadValueSafe(out int revisionDate);
                rotator.HostRevisionDate = revisionDate;
            }
        }

        public void Tick(CollaborationAvatar avatar)
        {
            if (!network) return;
            if (!avatar.TryGetPeerHeadInHall(out var pose))
            {
                if (peerMarker) peerMarker.gameObject.SetActive(false);
                return;
            }
            if (!tracker.model || !roles.eye) return;
            if (!peerMarker) BuildPerson();
            float blend = peerMarker.gameObject.activeSelf ? 1f - Mathf.Exp(-20f * Time.unscaledDeltaTime) : 1f;
            peerMarker.localPosition = Vector3.Lerp(peerMarker.localPosition, pose.position, blend);
            Vector3 facing = Vector3.ProjectOnPlane(pose.rotation * Vector3.forward, Vector3.up);
            if (facing.sqrMagnitude > .0001f)
                direction.localRotation = Quaternion.Slerp(direction.localRotation, Quaternion.LookRotation(facing), blend);
            var eye = roles.eye.transform;
            Vector3 view = peerMarker.position - eye.position;
            if (view.sqrMagnitude > .000001f)
            {
                initials.rotation = Quaternion.LookRotation(view, eye.up);
                initials.position = peerMarker.position - view.normalized * (HeadRadius * peerMarker.lossyScale.x);
            }
            badge.text = roles.PeerInitials;
            peerMarker.gameObject.SetActive(true);
        }

        const float HeadRadius = .64f;

        void BuildPerson()
        {
            peerMarker = new GameObject("Collaborator position").transform;
            peerMarker.SetParent(tracker.model, false);
            peerMarker.gameObject.SetActive(false);
            int layer = tracker.model.gameObject.layer;
            // The pawn's centre is the tracked head. The flared base ends at nominal foot height.
            float depth = tracker.eyeHeight / tracker.HallScale.y;
            bodyMesh = BaseMesh(depth);
            headMesh = MiniatureUserTracker.Sphere(HeadRadius, 32, 20);
            var body = MiniatureUserTracker.Part("Glass base", peerMarker, bodyMesh, tracker.coneMaterial, layer);
            // Keep the peer visible over the local pearl at the common starting point.
            peerGlass = new Material(tracker.headMaterial) { renderQueue = tracker.headMaterial.renderQueue + 1 };
            var head = MiniatureUserTracker.Part("Teal head", peerMarker, headMesh, peerGlass, layer);
            Tint(body, new Color(.65f,.81f,1f,.72f), new Color(.94f,.98f,1f,.93f));
            TintPeerHead(head);

            directionMesh = new Mesh { name = "Peer heading" };
            directionMesh.vertices = new[] { new Vector3(-.27f,0,.75f), new Vector3(0,0,1.18f),
                new Vector3(.27f,0,.75f) };
            directionMesh.triangles = new[] { 0, 1, 2 };
            directionMesh.RecalculateNormals();
            direction = MiniatureUserTracker.Part("Heading", peerMarker, directionMesh, tracker.headMaterial, layer);
            direction.localPosition = Vector3.down * (depth - .06f);
            Tint(direction, new Color(.15f,.92f,.84f,.95f), Color.white);

            var label = new GameObject("Role initials", typeof(RectTransform), typeof(UnityEngine.UI.Text));
            label.layer = 5;
            badge = label.GetComponent<UnityEngine.UI.Text>();
            initials = badge.rectTransform;
            initials.SetParent(peerMarker, false);
            initials.localScale = Vector3.one * (HeadRadius / 120f);
            badge.rectTransform.sizeDelta = new Vector2(220f, 140f);
            var source = roles.wallPoints.popup.title;
            badge.font = source.font;
            badge.material = source.material;
            badge.fontSize = 78;
            badge.alignment = TextAnchor.MiddleCenter;
            badge.color = Color.white;
            badge.raycastTarget = false;
        }

        internal static void TintPeerHead(Transform head) =>
            Tint(head, new Color(.19f,.78f,.78f,.94f), new Color(.72f,.96f,.65f,.78f));

        static void Tint(Transform part, Color color, Color rim)
        {
            var props = new MaterialPropertyBlock();
            props.SetColor("_Color", color);
            props.SetColor("_RimColor", rim);
            props.SetFloat("_HiddenAlpha", .65f);
            props.SetFloat("_Shade", .21f);
            part.GetComponent<Renderer>().SetPropertyBlock(props);
        }

        static Mesh BaseMesh(float depth)
        {
            const int sides = 32;
            float[] radii = { 0f, .56f, .64f, .67f, .66f, .62f, .24f, .12f, 0f };
            float[] heights = { 0f, 0f, .016f, .05f, .12f, .2f, .78f, .87f, .92f };
            var vertices = new Vector3[sides * radii.Length];
            var indices = new int[(radii.Length - 1) * sides * 6];
            int k = 0;
            for (int i = 0; i < radii.Length; i++)
            for (int j = 0; j < sides; j++)
            {
                float a = j * (Mathf.PI * 2f / sides);
                int v = i * sides + j;
                vertices[v] = new Vector3(Mathf.Cos(a) * radii[i], (heights[i] - 1f) * depth,
                    Mathf.Sin(a) * radii[i]);
                if (i == 0) continue;
                int next = i * sides + (j + 1) % sides;
                indices[k++] = v - sides; indices[k++] = v; indices[k++] = next;
                indices[k++] = v - sides; indices[k++] = next; indices[k++] = next - sides;
            }
            var mesh = new Mesh { name = "Rounded glass pawn", vertices = vertices, triangles = indices };
            mesh.RecalculateNormals();
            return mesh;
        }

        public void Dispose()
        {
            if (peerMarker) Object.Destroy(peerMarker.gameObject);
            if (bodyMesh) Object.Destroy(bodyMesh);
            if (headMesh) Object.Destroy(headMesh);
            if (directionMesh) Object.Destroy(directionMesh);
            if (peerGlass) Object.Destroy(peerGlass);
        }

        public void Disconnect()
        {
            if (rotator) rotator.HostRevisionDate = null;
            if (network) network.CustomMessagingManager?.UnregisterNamedMessageHandler(Message);
            network = null;
            if (peerMarker) peerMarker.gameObject.SetActive(false);
        }
    }
}
