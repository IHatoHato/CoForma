using UnityEditor;
using UnityEngine;

namespace CoForma.MRUI.Editor
{
    internal static class FollowRenderProbe
    {
        [MenuItem("CoForma/Checks/Follow shaders")]
        public static void Run()
        {
            bool valid = true;
            foreach (var name in new[] { "RemoteFollow/StampedVideo", "RemoteFollow/ForegroundGraphic" })
            {
                var shader = Resources.Load<Shader>(name);
                if (shader && shader.isSupported && !ShaderUtil.ShaderHasError(shader)) continue;
                valid = false;
                Debug.LogError($"Follow shader missing, unsupported or failed to compile: {name}", shader);
            }
            if (valid) Debug.Log("Follow shaders are available in the editor.");
        }
    }
}
