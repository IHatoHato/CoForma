using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEngine;

namespace CoForma.Build.Editor
{
    /// <summary>
    /// The Gaussian Splatting package keeps its shaders in a Resources folder, so Unity includes
    /// them in every build. On Quest (Android/Vulkan, Single Pass Multiview) DXC fails to compile
    /// the STEREO_MULTIVIEW_ON variant of "Gaussian Splatting/Render Splats", which fails the whole
    /// build. Quest scenes don't use splats, so remove all their variants from Android builds.
    /// Desktop builds (e.g. MinhouHall) are not affected.
    ///
    /// Stripping alone is not enough: once the editor has compiled that variant (e.g. while a splat
    /// scene was open with the Android target), the error is stored on the shader, and a strict
    /// "Build And Run" fails at "Packaging resources.assets" even though no variant is built.
    /// So the stored messages are cleared before every Android build.
    /// </summary>
    class StripGaussianSplatsAndroid : IPreprocessShaders, IPreprocessComputeShaders, IPreprocessBuildWithReport
    {
        static readonly string[] ShaderNames =
        {
            "Gaussian Splatting/Render Splats",
            "Gaussian Splatting/Debug/Render Points",
            "Hidden/Gaussian Splatting/Composite",
        };

        public int callbackOrder => 0;

        static bool IsAndroid => EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.Android) return;
            foreach (var n in ShaderNames)
            {
                var s = Shader.Find(n);
                if (s != null && ShaderUtil.ShaderHasError(s))
                {
                    ShaderUtil.ClearShaderMessages(s);
                    Debug.Log($"[StripGaussianSplatsAndroid] cleared stale compile errors on '{n}' (stripped from Android builds)");
                }
            }
        }

        public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
        {
            if (IsAndroid && shader != null && shader.name.Contains("Gaussian Splatting"))
                data.Clear();
        }

        public void OnProcessComputeShader(ComputeShader shader, string kernelName, IList<ShaderCompilerData> data)
        {
            if (IsAndroid && shader != null && shader.name.StartsWith("GaussianSplat"))
                data.Clear();
        }
    }
}
