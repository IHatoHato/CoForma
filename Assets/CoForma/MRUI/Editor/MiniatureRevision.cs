using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine.SceneManagement;

namespace CoForma.MRUI.Editor
{
    // Bake the authored model's revision into the build even when the scene wasn't regenerated.
    sealed class MiniatureRevision : IProcessSceneWithReport
    {
        public int callbackOrder => 0;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            foreach (var root in scene.GetRootGameObjects())
            foreach (var tracker in root.GetComponentsInChildren<MiniatureUserTracker>(true))
            {
                var turntable = tracker.GetComponentInChildren<MiniatureRotator>(true);
                if (!turntable || !tracker.model) continue;
                turntable.PrepareHitSurface();
                var filter = tracker.model.GetComponentInChildren<UnityEngine.MeshFilter>(true);
                if (!filter) continue;
                string path = AssetDatabase.GetAssetPath(filter.sharedMesh);
                if (!File.Exists(path)) continue;
                var date = File.GetLastWriteTimeUtc(path);
                turntable.modelRevisionDate = date.Year * 10000 + date.Month * 100 + date.Day;
            }
        }
    }
}
