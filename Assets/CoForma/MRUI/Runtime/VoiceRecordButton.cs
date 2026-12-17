using UnityEngine;

namespace CoForma.MRUI
{
    // Keep the original point and pointer until release, even if the ray leaves the button.
    internal sealed class VoiceRecordButton : RayButton
    {
        internal RemoteFollowMock recorder;
        internal System.Func<WallPoint> target;
        object m_Owner;
        WallPoint m_Target;
        float m_Start;
        bool m_Held;

        public override bool OnPress(object pointer, Ray ray, Vector3 hitPoint)
        {
            if (m_Owner != null || recorder.Recording || !target() || !base.OnPress(pointer, ray, hitPoint)) return false;
            m_Owner = pointer;
            m_Target = target();
            m_Start = Time.unscaledTime;
            m_Held = false;
            return true;
        }

        public override void OnDrag(object pointer, Ray ray)
        {
            if (pointer != m_Owner || m_Held || Time.unscaledTime - m_Start < .28f) return;
            m_Held = true;
            if (m_Target && target() == m_Target && !recorder.Recording) recorder.BeginPointVoice(m_Target);
            else m_Target = null;
        }

        public override void OnRelease(object pointer, bool over) => Finish(pointer, over, true);
        public override void OnCancel(object pointer) => Finish(pointer, false, false);

        void Finish(object pointer, bool over, bool save)
        {
            if (pointer != m_Owner) return;
            m_Owner = null;
            if (m_Held && recorder && m_Target) recorder.EndPointVoice(m_Target, save);
            base.OnRelease(pointer, !m_Held && over && target() == m_Target);
            m_Target = null;
        }

        protected override void OnDisable()
        {
            if (m_Owner != null) OnCancel(m_Owner);
            base.OnDisable();
        }
    }
}
