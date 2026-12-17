using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace CoForma.MRUI.Editor
{
    public static class PointVoiceChecks
    {
        const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
        const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;

        static void Require(bool ok, string error)
        {
            if (!ok) throw new InvalidOperationException(error);
        }

        static void CheckTranscripts()
        {
            var method = typeof(RemoteFollowMock).GetMethod("CleanTranscript", Static);
            string Clean(string value) => (string)method.Invoke(null, new object[] { value });
            Require(Clean("这里有裂缝缝缝缝缝缝缝。") == "这里有裂缝。", "Repeated final character");
            Require(Clean("木柱开裂。啊啊啊啊啊啊") == "木柱开裂。", "Noise after sentence");
            Require(Clean("注意梁 梁 梁 梁 梁 梁！") == "注意梁！", "Spaced tail");
            Require(Clean("修复好，好，好，好，好，好。") == "修复好。", "Punctuated tail");
            Require(Clean("再看看，慢慢来。") == "再看看，慢慢来。", "Normal repeated words");
            Require(Clean("哈哈哈哈哈哈，然后继续。") == "哈哈哈哈哈哈，然后继续。", "Mid-sentence repetition");
            Require(Clean("编号 111111") == "编号 111111", "Numeric identifier");
            Require(Clean("好好好好好") == "好好好好好", "Below threshold");
            Require(Clean("") == "" && Clean("。。。。。。") == "。。。。。。", "No speech");
        }

        [MenuItem("CoForma/Checks/Point voice")]
        public static void Run()
        {
            CheckTranscripts();
            var plugin = AssetImporter.GetAtPath("Assets/Plugins/Android/arm64-v8a/libCoFormaVoice.so") as PluginImporter;
            Require(plugin && plugin.GetCompatibleWithPlatform(BuildTarget.Android) &&
                plugin.GetPlatformData(BuildTarget.Android, "CPU") == "ARM64", "Android plugin import");
            var go = new GameObject("Voice test");
            var point = go.AddComponent<WallPoint>();
            var type = typeof(WallPoint);
            var voice = typeof(RemoteFollowMock);
            var id = Guid.NewGuid().ToString("N");
            var path = (string)voice.GetMethod("NoteAudioPath", Static).Invoke(null, new object[] { id });
            var clip = AudioClip.Create("Check", 16000, 1, 16000, false);
            try
            {
                int holds = 0, releases = 0, cancels = 0, clicks = 0;
                type.GetField("Held", Instance).SetValue(point, (Action<WallPoint>)(_ => holds++));
                type.GetField("Clicked", Instance).SetValue(point, (Action<WallPoint>)(_ => clicks++));
                type.GetField("HoldReleased", Instance).SetValue(point, (Action<WallPoint, bool>)((_, save) =>
                {
                    if (save) releases++;
                    else cancels++;
                }));
                point.Appear(true);
                Require(!point.OnPress(go, default, default), "Ghost captured a press");
                point.Solidify();
                point.OnPress(go, default, default);
                point.OnRelease(go, true);
                for (int i = 0; i < 2; i++)
                {
                    Require(point.OnPress(go, default, default), "Press ignored");
                    type.GetField("m_PressTime", Instance).SetValue(point, Time.unscaledTime - 1);
                    point.OnDrag(go, default);
                    point.OnDrag(go, default);
                    if (i == 0) point.OnRelease(go, false);
                    else point.OnCancel(go);
                }
                Require(holds == 2 && releases == 1 && cancels == 1 && clicks == 1, "Gesture dispatch");
                var samples = new float[16000];
                var saveAudio = voice.GetMethod("SaveAudio", Static);
                foreach (float value in new[] { .25f, -.25f })
                {
                    samples[0] = value;
                    clip.SetData(samples, 0);
                    saveAudio.Invoke(null, new object[] { id, clip, 8000 });
                    using var reader = new BinaryReader(File.OpenRead(path));
                    Require(reader.BaseStream.Length == 32012 && reader.ReadInt32() == 16000 &&
                        reader.ReadInt32() == 1 && reader.ReadInt32() == 8000 && reader.ReadSingle() == value,
                        "PCM save / replace");
                }
                var raw = Environment.GetEnvironmentVariable("COFORMA_TEST_PCM");
                if (!string.IsNullOrEmpty(raw))
                {
                    var bytes = File.ReadAllBytes(raw);
                    var pcm = new float[bytes.Length / 4];
                    Buffer.BlockCopy(bytes, 0, pcm, 0, bytes.Length);
                    var model = Path.Combine(Application.streamingAssetsPath, "ggml-base.bin");
                    var text = (string)voice.GetMethod("Recognize", Static).Invoke(null, new object[] { model, pcm, 16000, 1 });
                    Require(!string.IsNullOrWhiteSpace(text), "Missing transcript");
                    Debug.Log("Offline transcript: " + text);
                }
                Debug.Log("Point voice checks passed");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(clip);
                UnityEngine.Object.DestroyImmediate(go);
                File.Delete(path);
            }
        }
    }
}
