using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    // Modify only the submitted material. Layout changes, masking and detached windows
    // can still replace Graphic.material while WIM is open.
    [DisallowMultipleComponent]
    internal sealed class WimForeground : MonoBehaviour, IMaterialModifier
    {
        static readonly Dictionary<Material, Material> Overrides = new();
        static readonly int DepthTest = Shader.PropertyToID("_ZTest");
        static Shader overlay;
        static bool active;

        internal static void SetActive(bool value)
        {
            if (active == value) return;
            active = value;
            if (value) overlay = Resources.Load<Shader>("RemoteFollow/ForegroundGraphic");

            // Include inactive templates so that cloned menu rows and point labels inherit the modifier.
            foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include))
            {
                if (canvas.renderMode != RenderMode.WorldSpace) continue;
                foreach (var graphic in canvas.GetComponentsInChildren<Graphic>(true))
                {
                    if (value) Attach(graphic);
                    graphic.SetMaterialDirty();
                }
            }
            if (value) return;
            foreach (var material in Overrides.Values) Destroy(material);
            Overrides.Clear();
        }

        internal static void Attach(Graphic graphic)
        {
            if (active && !graphic.TryGetComponent<WimForeground>(out _))
                graphic.gameObject.AddComponent<WimForeground>();
        }

        public Material GetModifiedMaterial(Material original)
        {
            if (!active || !original) return original;
            if (Overrides.TryGetValue(original, out var result)) return result;
            if (original.HasProperty(DepthTest))
            {
                result = new Material(original);
                result.SetFloat(DepthTest, (float)CompareFunction.Always);
            }
            else if (overlay && original.shader.name == "UI/Default")
            {
                result = new Material(overlay);
                result.CopyPropertiesFromMaterial(original);
            }
            else return original;

            // Leave the relative order of the window, its controls and popup layers intact.
            result.renderQueue = original.renderQueue;
            Overrides.Add(original, result);
            return result;
        }
    }

    internal static class WorldGraphics
    {
        internal static T AddWorldGraphic<T>(this GameObject owner) where T : Graphic
        {
            var graphic = owner.AddComponent<T>();
            WimForeground.Attach(graphic);
            return graphic;
        }
    }
}
