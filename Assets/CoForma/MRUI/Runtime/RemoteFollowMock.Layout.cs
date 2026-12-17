using UnityEngine;

namespace CoForma.MRUI
{
    public sealed partial class RemoteFollowMock
    {
        enum Layout { Custom, WorldLocked }

        const string LayoutKey = "CoForma.MockHeadset.UiLayout";
        const string CompactnessKey = "CoForma.MockHeadset.UiCompactness";
        const string DistanceKey = "CoForma.MockHeadset.UiDistanceOffset";
        const string RoleFollowKey = "CoForma.CallUi.HeadFollow.";
        internal const float MinDistanceOffset = -.35f;
        internal const float MaxDistanceOffset = 1.2f;
        Transform m_CompactMiniature, m_CompactToolbar;
        Layout m_Layout;
        float m_Compactness;
        internal bool HeadFollows => m_HeadLock && m_HeadLock.enabled;

        internal static bool RoleFollows(SessionRoleManager.Role role) => PlayerPrefs.GetInt(RoleFollowKey + role, 0) == 1;

        internal static void SetRoleFollows(SessionRoleManager.Role role, bool enabled)
        {
            PlayerPrefs.SetInt(RoleFollowKey + role, enabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        internal static float SavedCompactness
        {
            get => Mathf.Clamp01(PlayerPrefs.GetFloat(CompactnessKey, 1f));
            set => PlayerPrefs.SetFloat(CompactnessKey, Mathf.Clamp01(value));
        }

        internal static float SavedDistanceOffset
        {
            get => Mathf.Clamp(PlayerPrefs.GetFloat(DistanceKey, PlayerPrefs.GetInt(LayoutKey, 0) == 3 ? .45f : 0f),
                MinDistanceOffset, MaxDistanceOffset);
            set => PlayerPrefs.SetFloat(DistanceKey, Mathf.Clamp(value, MinDistanceOffset, MaxDistanceOffset));
        }

        internal void ApplyLayout()
        {
            if (!enabled || !m_Window) return;
            bool wasFollowing = HeadFollows;
            m_Layout = RoleFollows(m_Session.CurrentRole) ? Layout.Custom : Layout.WorldLocked;
            bool worldLocked = m_Layout == Layout.WorldLocked;
            m_Window.SetDetachedPresentation(true);
            if (worldLocked)
            {
                if (m_HeadLock) m_HeadLock.enabled = false;
                if (m_Session.CurrentRole == SessionRoleManager.Role.OnSite)
                    m_Canvas.localScale = m_OriginalCanvasScale;
                if (wasFollowing && m_Window.TryGetComponent<MRPanelPlacer>(out var placer)) placer.Place();
            }
            else
            {
                if (!m_HeadLock) m_HeadLock = m_Window.gameObject.AddComponent<HeadLockedFollow>();
                m_HeadLock.distance = m_Window.viewDistance + SavedDistanceOffset;
                m_HeadLock.enabled = true;
                m_HeadLock.Snap();
            }
            ResetLayout();
            if (m_GrabBar) m_GrabBar.gameObject.SetActive(worldLocked && m_GrabBarWasEnabled);
            if (m_Layout != Layout.Custom) return;
            ApplyCustomLayout();
        }

        internal void ApplyCustomLayout()
        {
            if (!HeadFollows || m_Layout != Layout.Custom) return;
            m_Compactness = SavedCompactness;
            m_HeadLock.distance = m_Window.viewDistance + SavedDistanceOffset;
            m_HeadLock.Snap();
            // Move peripheral controls inward while retaining their text and pointer target sizes.
            Offset(m_CompactToolbar, -610f * m_Compactness, 175f * m_Compactness);
            Offset(m_Participants, -550f * m_Compactness, -185f * m_Compactness);
            Offset(m_OriginalParticipants.transform, -550f * m_Compactness, -185f * m_Compactness);
            UpdateCompactMiniature();
        }

        void UpdateCompactMiniature()
        {
            if (m_Layout != Layout.Custom) return;
            // The expanded miniature already uses the central frame. Ease the offset out as it opens.
            float expansion = Mathf.Clamp01(m_Window.panelSpring.value);
            float amount = m_Compactness * (1f - expansion);
            Offset(m_CompactMiniature, 555f * amount, 155f * amount);
        }

        void ResetLayout()
        {
            Offset(m_CompactMiniature, 0f, 0f);
            Offset(m_CompactToolbar, 0f, 0f);
            Offset(m_Participants, 0f, 0f);
            Offset(m_OriginalParticipants.transform, 0f, 0f);
        }

        static void Offset(Transform root, float x, float y)
        {
            if (root && (root.localPosition.x != x || root.localPosition.y != y))
                root.localPosition = new Vector3(x, y, root.localPosition.z);
        }
    }
}
