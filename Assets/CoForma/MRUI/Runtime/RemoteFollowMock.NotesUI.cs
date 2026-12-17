using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    public sealed partial class RemoteFollowMock
    {
        const string PointHint = "Hold the point to record or press to open";
        Text m_VoiceInstruction;
        CanvasGroup m_Waveform;
        string m_ProcessingTake;
        internal RectTransform ProcessingCard(WallPoint point) =>
            m_ProcessingTake != null && m_WaveCard && m_WaveCard.transform.parent == point.initialLabel.transform.parent
                ? (RectTransform)m_WaveCard.transform : null;
        CanvasGroup m_WaveCard;
        RectTransform[] m_WaveBars;
        FigmaRect m_VoiceRing;
        readonly float[] m_WaveLevels = new float[18];
        float m_WaveTime;
        Spring m_WaveSpring = new Spring(.32f, .84f);

        void BuildPointOverlays(Transform canvas)
        {
            var wave = Place("Recording Waveform", canvas, new Rect(0, 0, 225, 138));
            wave.localPosition -= Vector3.forward * 22f;
            m_WaveCard = wave.gameObject.AddComponent<CanvasGroup>();
            var waveform = Frame("Waveform", wave);
            m_Waveform = waveform.gameObject.AddComponent<CanvasGroup>();
            Shape("Waveform Glass", waveform, new Rect(0, 0, 225, 72), new Color(.61f, .61f, .61f, .53f), 36);
            m_WaveBars = new RectTransform[18];
            for (int i = 0; i < m_WaveBars.Length; i++)
            {
                m_WaveBars[i] = Shape("Waveform bar", waveform, new Rect(23 + i * 10, 28, 5, 16), Color.white, 3).rectTransform;
            }
            Shape("Release Glass", wave, new Rect(18, 84, 189, 44), Color.white, 22, m_CardMaterial);
            m_VoiceInstruction = Label("Voice status", wave, new Rect(18, 84, 189, 44), "", 23, Color.white, TextAnchor.MiddleCenter);
            Fade(m_WaveCard, 0f);

        }

        internal string ExistingNote(WallPoint point) =>
            m_FeedMarkers.TryGetValue(point, out var record) ? record.note : null;

        internal void PersistIdentity(WallPoint point)
        {
            if (m_FeedMarkers.ContainsKey(point)) SaveFeedPoints();
            else m_Points.SaveVoice(point);
        }

        RawImage ActiveFeed => !IsFollowing ? null : FollowingLive ? m_LiveImage : m_UsesPassthrough ? null : m_FeedImage;
        internal Canvas FeedCanvas => ActiveFeed ? ActiveFeed.canvas : null;
        internal Texture FeedTexture => ActiveFeed ? ActiveFeed.texture : null;
        internal Rect FeedCrop => ActiveFeed.uvRect;

        void SelectPoint(WallPoint point)
        {
            m_Point = point;
            RefreshLabels();
        }

        void ShowPointDetails(WallPoint point)
        {
            if (!point || Recording || !IsFollowing || m_Points.popup.IsOpen || m_Points.IsPlacing) return;
            SelectPoint(point);
            GetComponent<OnSiteRestoration>()?.SelectPoint(point);
        }

        void ClosePointDetails()
        {
            StopNotePlayback();
            GetComponent<OnSiteRestoration>()?.ClosePoint();
        }

        void PositionVoiceCard(Transform face)
        {
            var screen = m_Session.eye.WorldToViewportPoint(face.position);
            BackTraceUIController.SetRect((RectTransform)m_WaveCard.transform,
                new Rect(screen.x > .78f ? -253 : 100, 0, 225, 138));
        }

        void ShowProcessing(WallPoint point, string take)
        {
            if (!m_WaveCard) BuildPointOverlays(m_Canvas);
            RemoveRecordingRing();
            m_ProcessingTake = take;
            var face = point.initialLabel.rectTransform.parent;
            m_WaveCard.transform.SetParent(face, false);
            m_WaveCard.transform.localScale = Vector3.one;
            PositionVoiceCard(face);
            m_Waveform.alpha = 1f;
            m_VoiceInstruction.text = "Translating…";
            Fade(m_WaveCard, 1f);
        }

        void ClearPointOverlays()
        {
            m_ProcessingTake = null;
            if (!m_WaveCard) return;
            m_WaveCard.transform.SetParent(m_Canvas, false);
            m_WaveTime = 0;
            System.Array.Clear(m_WaveLevels, 0, m_WaveLevels.Length);
            m_WaveSpring.Snap(0f);
            Fade(m_WaveCard, 0f);
            RemoveRecordingRing();
        }

        void RemoveRecordingRing()
        {
            if (m_VoiceRing) UnityEngine.Rendering.CoreUtils.Destroy(m_VoiceRing.gameObject);
            m_VoiceRing = null;
        }

        void UpdatePointOverlays(float dt)
        {
            if (m_ProcessingTake != null && m_WaveCard)
            {
                // Pulse the last recorded waveform without sampling the stopped microphone.
                m_Waveform.alpha = .8f + .2f * Mathf.Cos(Time.unscaledTime * 5f);
                return;
            }
            if (!m_RecordingClip || !m_RecordingPoint) return;
            var face = m_RecordingPoint.initialLabel.rectTransform.parent;
            if (!m_VoiceRing)
            {
                if (!m_WaveCard) BuildPointOverlays(m_Canvas);
                m_WaveCard.transform.SetParent(face, false);
                m_Waveform.alpha = 1f;
                m_VoiceInstruction.text = "Release to save";
                m_VoiceRing = Shape("Recording glow", face, new Rect(0,0,72,72), new Color32(39,236,98,200), 36);
                m_VoiceRing.mode = FigmaRect.ShapeMode.OuterStroke;
                m_VoiceRing.strokeWidth = 9;
                m_VoiceRing.blur = 9;
                var rim = Shape("Recording rim", m_VoiceRing.transform, new Rect(1,1,70,70), new Color32(42,255,111,255), 35);
                rim.mode = FigmaRect.ShapeMode.OuterStroke;
                rim.strokeWidth = 4;
            }
            PositionVoiceCard(face);
            var wave = (RectTransform)m_WaveCard.transform;
            m_WaveSpring.target = 1;
            float t = Mathf.Clamp01(m_WaveSpring.Step(dt));
            Fade(m_WaveCard, t);
            wave.localScale = Vector3.one * Mathf.Lerp(.94f, 1, t);

            // Scroll measured microphone peaks, including silence.
            m_WaveTime += dt;
            if (m_WaveTime < .04f) return;
            m_WaveTime %= .04f;
            System.Array.Copy(m_WaveLevels, 1, m_WaveLevels, 0, m_WaveLevels.Length - 1);
            m_WaveLevels[m_WaveLevels.Length - 1] = m_VoiceLevel;
            for (int i = 0; i < m_WaveBars.Length; i++)
            {
                float height = 7 + 51 * Mathf.Sqrt(m_WaveLevels[i]);
                BackTraceUIController.SetRect(m_WaveBars[i], new Rect(25 + i * 10, 36 - height * .5f, 5, height));
            }
        }
    }
}
