using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace CoForma.MRUI
{
    public sealed partial class RemoteFollowMock
    {
        const string ModelFile = "ggml-base.bin";
        static readonly SemaphoreSlim Inference = new SemaphoreSlim(1, 1);

        [DllImport("CoFormaVoice", CallingConvention = CallingConvention.Cdecl)]
        static extern int transcribe([MarshalAs(UnmanagedType.LPUTF8Str)] string model,
            [In] float[] samples, int count, [Out] byte[] text, int capacity);

        static async Task<string> ModelPath()
        {
            string source = Path.Combine(Application.streamingAssetsPath, ModelFile);
#if UNITY_ANDROID && !UNITY_EDITOR
            // StreamingAssets lives inside the APK. Extract once, without buffering it in managed memory.
            string path = Path.Combine(Application.temporaryCachePath, "60ed5bc3-" + ModelFile);
            if (File.Exists(path) && new FileInfo(path).Length == 147951465) return path;
            string temp = path + ".part";
            using (var request = UnityWebRequest.Get(source))
            {
                request.downloadHandler = new DownloadHandlerFile(temp) { removeFileOnAbort = true };
                await request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success || new FileInfo(temp).Length != 147951465)
                    throw new IOException("Offline model extraction failed: " + request.error);
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
            return path;
#else
            await Task.CompletedTask;
            return source;
#endif
        }

        static string Recognize(string model, float[] samples, int rate, int channels)
        {
            int frames = samples.Length / channels;
            var mono = new float[(int)((long)frames * RecordingRate / rate)];
            float peak = 0;
            for (int i = 0; i < mono.Length; i++)
            {
                int offset = (int)((long)i * rate / RecordingRate) * channels;
                for (int c = 0; c < channels; c++) mono[i] += samples[offset + c] / channels;
                peak = Math.Max(peak, Math.Abs(mono[i]));
            }
            if (peak < .003f) return "";
            var buffer = new byte[16384];
            int length = transcribe(model, mono, mono.Length, buffer, buffer.Length);
            if (length < 0) throw new InvalidOperationException("Offline transcription error " + length);
            return CleanTranscript(Encoding.UTF8.GetString(buffer, 0, length).Trim());
        }

        // Whisper can loop on a single Han character at the end of a recording.
        // Leave normal reduplication and repeats within the sentence untouched.
        internal static string CleanTranscript(string text)
        {
            const int minRepeats = 6;
            if (string.IsNullOrEmpty(text) || text.Length < minRepeats) return text;

            int end = text.Length - 1;
            while (end >= 0 && (char.IsWhiteSpace(text[end]) || char.IsPunctuation(text[end]))) end--;
            if (end < minRepeats - 1) return text;
            char repeated = text[end];
            bool han = (repeated >= '\u4E00' && repeated <= '\u9FFF') ||
                       (repeated >= '\u3400' && repeated <= '\u4DBF');
            if (!han) return text;

            int start = end, count = 1;
            for (int i = end - 1; i >= 0; i--)
            {
                if (text[i] == repeated) { start = i; count++; }
                else if (!char.IsWhiteSpace(text[i]) && !char.IsPunctuation(text[i])) break;
            }
            if (count < minRepeats) return text;
            string prefix = text.Substring(0, start).TrimEnd();
            if (prefix.Length > 0 && "。！？!?.".IndexOf(prefix[prefix.Length - 1]) >= 0) return prefix;
            return text.Substring(0, start + 1) + text.Substring(end + 1);
        }

        async void TranscribeVoice(WallPoint point, int revision, string ownerId, string take, float[] samples, int rate, int channels)
        {
            await Inference.WaitAsync();
            try
            {
                if (!this || !point || !File.Exists(NoteAudioPath(take))) return;
                string model = await ModelPath();
                string text = await Task.Run(() => Recognize(model, samples, rate, channels));
                if (!this || !point || !File.Exists(NoteAudioPath(take))) return;
                PointJournal.WriteText(take, ".txt", text);
                JournalChanged?.Invoke(point);
                if (point.VoiceId != ownerId || point.VoiceRevision != revision) return;
                point.Transcript = text;
                if (m_FeedMarkers.TryGetValue(point, out var record))
                {
                    record.transcript = text;
                    SaveFeedPoints();
                }
                else m_Points.SaveVoice(point);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
            }
            finally
            {
                Inference.Release();
                if (this && m_ProcessingTake == take) ClearPointOverlays();
            }
        }
    }
}
