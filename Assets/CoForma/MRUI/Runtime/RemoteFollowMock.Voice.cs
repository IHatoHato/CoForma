using System.IO;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace CoForma.MRUI
{
    public sealed partial class RemoteFollowMock
    {
        const int RecordingSeconds = 60;
        const int RecordingRate = 16000;
        const string LegacyDemoNote = "The damaged area is an irregular cavity. Check its width and depth and document the missing surface against the adjacent intact element. Review the cracks and voids before proposing a restoration treatment.";

        WallPoint m_RecordingPoint;
        AudioClip m_RecordingClip, m_PlaybackClip;
        AudioSource m_NoteAudio;
        int m_RecordedFrames;
        readonly float[] m_VoiceMeter = new float[128];
        float m_VoiceLevel;
        string m_MicDevice;
        internal event System.Action<WallPoint> JournalChanged;
        internal bool IsRecording(WallPoint point) => point && m_RecordingPoint == point;
        internal bool IsPlaying(string id) => m_NoteAudio && m_NoteAudio.isPlaying && m_PlayingId == id;

        internal bool Recording => m_RecordingPoint;
        int m_Request;
        float m_StartTime;
        string m_PlayingId;

        internal void BeginPointVoice(WallPoint point)
        {
            if (!isActiveAndEnabled || !point || point.isGhost || Recording || m_Points.IsPlacing ||
                m_Points.popup.IsOpen || DevMenu.IsOpen) return;
            if (m_FeedMarkers.ContainsKey(point)) SelectPoint(point);
            StopNotePlayback();
            m_RecordingPoint = point;
            RoomComms.PauseForNote(this);
            m_RecordedFrames = 0;
            m_VoiceLevel = 0f;
            int request = ++m_Request;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.Microphone))
            {
                point.VoiceFeedback("Allow microphone access, then hold again.");
                var callbacks = new PermissionCallbacks();
                callbacks.PermissionGranted += _ =>
                {
                    if (this && point && request == m_Request && m_RecordingPoint == point) StartMicrophone();
                };
                callbacks.PermissionDenied += _ =>
                {
                    if (!this || !point || request != m_Request) return;
                    EndPointVoice(point, false);
                    point.VoiceFeedback("Microphone permission denied.");
                };
                Permission.RequestUserPermission(Permission.Microphone, callbacks);
                return;
            }
#endif
            StartMicrophone();
        }

        void StartMicrophone()
        {
            var point = m_RecordingPoint;
            try
            {
                var devices = Microphone.devices;
                if (devices.Length > 0)
                {
                    m_MicDevice = devices[0];
                    m_RecordingClip = Microphone.Start(m_MicDevice, false, RecordingSeconds, RecordingRate);
                }
            }
            catch (System.Exception error) { Debug.LogException(error); }
            if (!m_RecordingClip)
            {
                EndPointVoice(point, false);
                point.VoiceFeedback("Microphone unavailable");
                return;
            }
            m_StartTime = Time.unscaledTime;
            ShowRecording();
        }

        void ShowRecording()
        {
            m_RecordingPoint.VoiceFeedback("");
            m_MarkedFeedbackUntil = 0;
            m_Participants.gameObject.SetActive(false);
            m_OriginalParticipants.SetActive(false);
            ClearPointOverlays();
        }

        void TickVoice(float dt)
        {
            if (!Recording) return;
            if (OVRInput.GetDown(OVRInput.RawButton.B, OVRInput.Controller.RTouch) || DesktopSimulator.BButtonDown)
            {
                EndPointVoice(m_RecordingPoint, false);
                return;
            }
            if (!m_RecordingClip) return;
            UpdateVoiceMeter(dt);
            if (!Microphone.IsRecording(m_MicDevice) && Time.unscaledTime - m_StartTime > 1f)
                EndPointVoice(m_RecordingPoint, true);
        }

        void UpdateVoiceMeter(float dt)
        {
            float level;
            if (m_RecordingClip)
            {
                int frames = Microphone.GetPosition(m_MicDevice);
                if (!Microphone.IsRecording(m_MicDevice) && m_RecordedFrames > m_RecordingClip.samples * .95f)
                    frames = m_RecordingClip.samples;
                m_RecordedFrames = Mathf.Max(m_RecordedFrames, frames);
                level = 0f;
                if (m_RecordedFrames >= m_VoiceMeter.Length)
                {
                    m_RecordingClip.GetData(m_VoiceMeter, m_RecordedFrames - m_VoiceMeter.Length);
                    foreach (float sample in m_VoiceMeter) level = Mathf.Max(level, Mathf.Abs(sample));
                }
                level = Mathf.Clamp01(level * 4f);
            }
            else level = 0f;
            m_VoiceLevel = Mathf.Lerp(m_VoiceLevel, level, 1f - Mathf.Exp(-16f * dt));
        }

        internal void EndPointVoice(WallPoint point, bool save)
        {
            if (!Recording || point != m_RecordingPoint) return;
            m_RecordingPoint = null;
            bool remote = m_Session.CurrentRole == SessionRoleManager.Role.Remote;
            m_Participants.gameObject.SetActive(remote);
            m_OriginalParticipants.SetActive(!remote);
            var clip = m_RecordingClip;
            if (!clip) { JournalChanged?.Invoke(point); return; }
            m_RecordingClip = null;
            try
            {
                m_RecordedFrames = Mathf.Max(m_RecordedFrames, Microphone.GetPosition(m_MicDevice));
                Microphone.End(m_MicDevice);
                point.VoiceFeedback("");
                if (!save) return;
                if (m_RecordedFrames < clip.frequency / 4)
                {
                    point.VoiceFeedback("Recording too short. Hold and speak again.");
                    return;
                }
                if (File.Exists(NoteAudioPath(point.VoiceId)) && !File.Exists(PointJournal.PathFor(point.VoiceId, ".txt")))
                    PointJournal.WriteText(point.VoiceId, ".txt", point.Transcript);
                string take = PointJournal.NewTake(point.VoiceId);
                var samples = SaveAudio(take, clip, m_RecordedFrames);
                int revision = ++point.VoiceRevision;
                point.Transcript = "";
                if (m_FeedMarkers.TryGetValue(point, out var record))
                {
                    record.hasVoiceNote = true;
                    record.transcript = "";
                    SaveFeedPoints();
                }
                else m_Points.SaveVoice(point);
                point.Pulse();
                GetComponent<OnSiteRestoration>()?.OpenPointNotes(point);
                ShowProcessing(point, take);
                TranscribeVoice(point, revision, point.VoiceId, take, samples, clip.frequency, clip.channels);
            }
            catch (System.Exception error)
            {
                Debug.LogException(error);
                point.VoiceFeedback("Could not save voice note");
            }
            finally
            {
                if (m_ProcessingTake == null) ClearPointOverlays();
                Destroy(clip);
                m_MicDevice = null;
                JournalChanged?.Invoke(point);
            }
        }

        internal static void DeleteVoice(WallPoint point)
        {
            point.VoiceRevision++;
            try { PointJournal.Delete(point.VoiceId); }
            catch (System.Exception error) { Debug.LogWarning(error.Message); }
        }

        static string NoteAudioPath(string id) => Path.Combine(Application.persistentDataPath, "RemoteFollowVoice", id + ".pcm");

        static float[] SaveAudio(string id, AudioClip clip, int frames)
        {
            int channels = clip.channels;
            var samples = new float[frames * channels];
            if (!clip.GetData(samples, 0)) throw new IOException("Microphone read failed");
            string path = NoteAudioPath(id);
            string temporary = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var writer = new BinaryWriter(File.Create(temporary)))
                {
                    writer.Write(clip.frequency);
                    writer.Write(channels);
                    writer.Write(frames);
                    var bytes = new byte[samples.Length * sizeof(float)];
                    System.Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
                    writer.Write(bytes);
                }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
                PointJournal.Notify(id, ".pcm");
                return samples;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        internal void ReplayVoice(string take)
        {
            if (Recording) return;
            if (IsPlaying(take)) { StopNotePlayback(); return; }
            string path = NoteAudioPath(take);
            if (!File.Exists(path)) return;
            StopNotePlayback();
            try
            {
                using (var reader = new BinaryReader(File.OpenRead(path)))
                {
                    int rate = reader.ReadInt32();
                    int channels = reader.ReadInt32();
                    int frames = reader.ReadInt32();
                    if (rate < 8000 || rate > 192000 || channels < 1 || channels > 8 ||
                        frames < 1 || frames > rate * RecordingSeconds ||
                        reader.BaseStream.Length != 12L + (long)frames * channels * sizeof(float)) return;
                    var samples = new float[frames * channels];
                    int size = samples.Length * sizeof(float);
                    var bytes = reader.ReadBytes(size);
                    if (bytes.Length != size) return;
                    System.Buffer.BlockCopy(bytes, 0, samples, 0, size);
                    m_PlaybackClip = AudioClip.Create("Point voice note", frames, channels, rate, false);
                    m_PlaybackClip.SetData(samples, 0);
                }
                if (!m_NoteAudio) m_NoteAudio = gameObject.AddComponent<AudioSource>();
                m_NoteAudio.spatialBlend = 0f;
                m_NoteAudio.playOnAwake = false;
                m_NoteAudio.clip = m_PlaybackClip;
                m_PlayingId = take;
                m_NoteAudio.Play();
            }
            catch (IOException error) { Debug.LogWarning("[Remote Follow] " + error.Message); }
        }

        internal void StopNotePlayback()
        {
            if (m_NoteAudio)
            {
                m_NoteAudio.Stop();
                m_NoteAudio.clip = null;
            }
            if (m_PlaybackClip) Destroy(m_PlaybackClip);
            m_PlaybackClip = null;
        }

        void ResetVoiceAndDetails()
        {
            if (m_RecordingPoint) EndPointVoice(m_RecordingPoint, false);
            ClosePointDetails();
            ClearPointOverlays();
            m_Participants.gameObject.SetActive(true);
        }

        void DisposeVoice()
        {
            if (m_RecordingClip)
            {
                Microphone.End(m_MicDevice);
                Destroy(m_RecordingClip);
            }
            StopNotePlayback();
        }

        void OnDisable()
        {
            if (FollowingLive) StopFollowing();
            else if (InImmersiveViewpoint) CloseViewpoint();
            if (Recording) EndPointVoice(m_RecordingPoint, false);
            ClearPointOverlays();
            StopNotePlayback();
        }

        void OnApplicationPause(bool paused)
        {
            if (!paused) return;
            if (FollowingLive) EndLiveMark();
            if (m_RecordingPoint) EndPointVoice(m_RecordingPoint, false);
            StopNotePlayback();
        }
    }
}
