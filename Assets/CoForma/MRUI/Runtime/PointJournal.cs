using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CoForma.MRUI
{
    // The original unsuffixed PCM remains playable. Each new take owns its transcript,
    // so a slow recognition result cannot replace a more recent recording.
    internal static class PointJournal
    {
        static string Root => Path.Combine(Application.persistentDataPath, "RemoteFollowVoice");
        internal static string PathFor(string id, string ext) => Path.Combine(Root, id + ext);
        internal static string NewTake(string id) => id + "_" + DateTime.UtcNow.Ticks.ToString("D19");
        internal static string Read(string id, string ext, string fallback = "")
        {
            string path = PathFor(id, ext);
            try { return File.Exists(path) ? File.ReadAllText(path) : fallback; }
            catch (IOException e) { Debug.LogWarning(e.Message); return fallback; }
        }

        internal static event Action<string,string> Changed;
        internal static void Notify(string id, string ext) => Changed?.Invoke(id, ext);
        internal static void Write(string id, string ext, byte[] bytes, bool notify = true)
        {
            Directory.CreateDirectory(Root);
            string path = PathFor(id, ext), tmp = path + ".tmp";
            try
            {
                File.WriteAllBytes(tmp, bytes);
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
            if (notify) Notify(id, ext);
        }

        internal static void WriteText(string id, string ext, string text) =>
            Write(id, ext, System.Text.Encoding.UTF8.GetBytes(text ?? ""));

        internal static List<string> Takes(string id) => History(id, ".pcm");
        internal static List<string> Photos(string id) => History(id, ".jpg");
        static List<string> History(string id, string ext)
        {
            var result = new List<string>();
            if (!Directory.Exists(Root)) return result;
            foreach (string path in Directory.GetFiles(Root, id + "_*" + ext))
                result.Add(Path.GetFileNameWithoutExtension(path));
            result.Sort((a, b) => string.CompareOrdinal(b, a));
            if (File.Exists(PathFor(id, ext))) result.Add(id);
            return result;
        }

        internal static void Delete(string id)
        {
            foreach (string take in Takes(id))
            {
                File.Delete(PathFor(take, ".pcm"));
                File.Delete(PathFor(take, ".txt"));
            }
            File.Delete(PathFor(id, ".note"));
            File.Delete(PathFor(id, ".included"));
            foreach (var photo in Photos(id)) File.Delete(PathFor(photo, ".jpg"));
        }
    }
}
