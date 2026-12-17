using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    public sealed partial class RemoteFollowMock
    {
        MiniatureRotator m_LocalRotator;
        RectTransform m_WimControls;
        GameObject m_WimEntry;
        Text m_UpdateDate;
        int m_LastShownDate = -1;

        void BuildWimControls()
        {
            if (!m_Window.expandedOverlay || !m_Session.tracker) return;
            m_LocalRotator = m_Session.tracker.GetComponentInChildren<MiniatureRotator>(true);
            m_WimControls = Frame("Shared WIM controls", m_Window.expandedOverlay.transform);
            var panel = m_Window.panelBig;
            var button = Button("Collaborate in WIM", m_WimControls,
                new Rect(panel.center.x - 254.5f, panel.yMax - 169, 509, 97), EnterWimFromPanel);
            m_WimEntry = button.gameObject;
            m_WimEntry.SetActive(!m_Session.InWim);
            // Keep the hit region steady while the visual presses in and the pointer wobbles.
            button.visual = Frame("WIM action", button.transform);
            button.GetComponent<BoxCollider>().size = new Vector3(553, 139, 24);
            var overlay = m_Session.tracker.labelPill.GetComponent<FigmaRect>().material;
            Shape("Background", button.visual, new Rect(0, 0, 509, 97),
                new Color(.216f, .216f, .216f, .84f), 48.5f, overlay);
            var action = Label("Action", button.visual, new Rect(0, 0, 509, 97),
                "Collaborate in WIM", 50, Color.white, TextAnchor.MiddleCenter);
            m_UpdateDate = Label("Last Update", m_WimControls,
                new Rect(panel.xMax - 610, panel.y + 33, 545, 51), "", 36, Color.white, TextAnchor.MiddleRight);
            if (m_Session.wallPoints.popup.title.material)
                m_UpdateDate.material = action.material = m_Session.wallPoints.popup.title.material;
            button.transform.localPosition += Vector3.back * 45f;
            RefreshWimControls();
        }

        void EnterWimFromPanel()
        {
            if (!m_Window.Expanded || m_Session.InWim) return;
            m_Session.ToggleWim();
            if (!m_Session.InWim) return;
            if (VideoWindowOpen) CloseLiveWindow();
            m_Window.SetExpanded(false);
        }

        void RefreshWimControls()
        {
            if (!m_WimControls) return;
            int date = m_LocalRotator ? m_LocalRotator.RevisionDate : 0;
            if (date == m_LastShownDate) return;
            m_LastShownDate = date;
            m_UpdateDate.text = date > 0
                ? $"Last Update: {date / 10000:0000}.{date / 100 % 100:00}.{date % 100:00}" : "Last Update: —";
        }
    }
}
