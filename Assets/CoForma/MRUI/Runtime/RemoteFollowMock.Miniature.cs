using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    public sealed partial class RemoteFollowMock
    {
        RectTransform m_MiniatureWindow;
        internal Transform DetachedMiniature => m_DetachedMiniature ? m_MiniatureWindow : null;
        WindowGrabBar m_MiniatureGrabBar;
        FigmaRect m_MiniatureBacking;
        readonly Dictionary<Material, Material> m_LiveMiniatureMaterials = new();
        readonly Dictionary<Material, Material> m_LowerMaterials = new Dictionary<Material, Material>();
        readonly Dictionary<Material, Material> m_ForegroundMaterials = new Dictionary<Material, Material>();
        readonly Dictionary<Graphic, Material> m_ForegroundOriginals = new Dictionary<Graphic, Material>();
        DevMenu m_ForegroundMenu;
        Pose m_ReturnMiniaturePose;
        Vector3 m_ReturnMiniatureScale;
        float m_ReturnStartSize;
        int m_MiniatureSibling;
        bool m_DetachedMiniature, m_ReturningMiniature;

        void PrepareMiniatureWindow()
        {
            if (!m_CompactMiniature) return;
            m_MiniatureSibling = m_CompactMiniature.GetSiblingIndex();

            m_MiniatureBacking = Shape("Miniature Backing", m_CompactMiniature, m_Window.panelBig,
                new Color(.12f, .13f, .15f, .82f), m_Window.radiusOpen, m_Shape);
            m_MiniatureBacking.transform.SetAsFirstSibling();
            m_MiniatureBacking.gameObject.SetActive(false);
        }

        void CreateMiniatureWindow()
        {
            m_MiniatureWindow = CreateDetachedCanvas("Expanded Miniature Window",
                new Vector2(BackTraceUIController.FrameW, BackTraceUIController.FrameH));
            if (!m_GrabBar) return;
            var panel = m_Window.panelBig;
            m_MiniatureGrabBar = CreatePanelGrabBar("Miniature Move Bar", m_MiniatureWindow,
                panel.center.x, panel.yMax);
            ConfigureDockBar(m_MiniatureGrabBar, m_MiniatureWindow);
        }

        RectTransform CreateDetachedCanvas(string name, Vector2 size)
        {
            var root = NewRect(name, transform);
            root.sizeDelta = size;
            var source = m_Canvas.GetComponent<Canvas>();
            var canvas = root.gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = source.worldCamera;
            canvas.vertexColorAlwaysGammaSpace = source.vertexColorAlwaysGammaSpace;
            canvas.additionalShaderChannels = source.additionalShaderChannels;
            canvas.sortingOrder = source.sortingOrder - 1;
            return root;
        }

        WindowGrabBar CreatePanelGrabBar(string name, RectTransform window, float centerX, float bottom)
        {
            var bar = Instantiate(m_GrabBar, window);
            bar.name = name;
            bar.window = window;
            var rect = (RectTransform)bar.transform;
            BackTraceUIController.SetRect(rect, new Rect(centerX - 230f, bottom + 24f, 460f, 84f));
            // The grab area must sit ahead of the panel while retaining its authored scale.
            rect.localPosition = new Vector3(rect.localPosition.x, rect.localPosition.y, -26f);
            if (rect.TryGetComponent<BoxCollider>(out var collider) && bar.pill)
            {
                var pill = bar.pill.rectTransform;
                collider.center = rect.InverseTransformPoint(pill.TransformPoint(pill.rect.center));
                collider.size = new Vector3(510f, 124f, 24f);
            }
            bar.gameObject.SetActive(true);
            return bar;
        }

        void DetachMiniature()
        {
            if (!m_MiniatureWindow) CreateMiniatureWindow();
            if (HeadFollows) m_HeadLock.Snap();
            m_MiniatureGrabBar?.StopSettling();
            m_MiniatureWindow.localScale = m_Canvas.lossyScale;
            m_MiniatureWindow.SetPositionAndRotation(m_Canvas.position + m_Canvas.forward * .22f, m_Canvas.rotation);
            m_MiniatureWindow.gameObject.SetActive(true);
            m_CompactMiniature.SetParent(m_MiniatureWindow, false);
            if (m_MiniatureGrabBar) m_MiniatureGrabBar.transform.SetAsLastSibling();
            m_MiniatureBacking.gameObject.SetActive(true);
            m_DetachedMiniature = true;
            DockOpened(m_MiniatureWindow);
            SetMiniatureBackgroundLayer(true);
            RaiseForeground(m_Canvas);
            RaiseForeground(m_Points.popup.transform);
            m_ForegroundMenu = DevMenu.Instance;
            if (m_ForegroundMenu)
            {
                m_ForegroundMenu.RowsRebuilt += RaiseDeveloperMenu;
                RaiseDeveloperMenu();
            }
        }

        void UpdateDetachedMiniature()
        {
            if (!m_CompactMiniature) return;
            if (m_Window.Expanded && !m_DetachedMiniature) DetachMiniature();
            if (!m_DetachedMiniature) return;

            float progress = Mathf.Clamp01(m_Window.panelSpring.value);
            float returnProgress = 0f;
            if (!m_Window.Expanded)
            {
                if (!m_ReturningMiniature)
                {
                    RemovePanel(m_MiniatureWindow);
                    m_ReturningMiniature = true;
                    m_ReturnStartSize = Mathf.Max(progress, .001f);
                    m_ReturnMiniaturePose = new Pose(m_MiniatureWindow.position, m_MiniatureWindow.rotation);
                    m_ReturnMiniatureScale = m_MiniatureWindow.localScale;
                }

                if (HeadFollows) m_HeadLock.Snap();
                returnProgress = 1f - progress / m_ReturnStartSize;
                float blend = Ease.Step(0f, .98f, returnProgress);
                m_MiniatureWindow.SetPositionAndRotation(
                    Vector3.Lerp(m_ReturnMiniaturePose.position, m_Canvas.position, blend),
                    Quaternion.Slerp(m_ReturnMiniaturePose.rotation, m_Canvas.rotation, blend));
                m_MiniatureWindow.localScale = Vector3.Lerp(m_ReturnMiniatureScale, m_Canvas.lossyScale, blend);

                if (returnProgress >= .98f && progress <= .015f)
                {
                    ReattachMiniature();
                    return;
                }
            }
            else m_ReturningMiniature = false;

            if (m_MiniatureGrabBar)
                m_MiniatureGrabBar.gameObject.SetActive(m_Window.Expanded && progress > .9f);

            var backing = m_MiniatureBacking.rectTransform;
            var glass = m_Window.panelGlass;
            if (backing.anchoredPosition != glass.anchoredPosition) backing.anchoredPosition = glass.anchoredPosition;
            if (backing.sizeDelta != glass.sizeDelta) backing.sizeDelta = glass.sizeDelta;
            var tint = m_MiniatureBacking.color;
            tint.a = .82f * (1f - Ease.Step(.64f, .98f, returnProgress));
            if (m_MiniatureBacking.color != tint) m_MiniatureBacking.color = tint;
        }

        void ReattachMiniature()
        {
            if (!m_DetachedMiniature) return;
            RemovePanel(m_MiniatureWindow);
            m_DetachedMiniature = false;
            m_ReturningMiniature = false;
            if (m_MiniatureGrabBar) m_MiniatureGrabBar.gameObject.SetActive(false);
            m_CompactMiniature.SetParent(m_Canvas, false);
            m_CompactMiniature.SetSiblingIndex(m_MiniatureSibling);
            m_MiniatureBacking.gameObject.SetActive(false);
            m_MiniatureWindow.gameObject.SetActive(false);
            SetMiniatureBackgroundLayer(false);
            ReleaseForeground();
        }

        void ReleaseForeground()
        {
            if (m_ForegroundMenu) m_ForegroundMenu.RowsRebuilt -= RaiseDeveloperMenu;
            m_ForegroundMenu = null;
            foreach (var pair in m_ForegroundOriginals)
                if (pair.Key) pair.Key.material = pair.Value;
            m_ForegroundOriginals.Clear();
        }

        void SetMiniatureBackgroundLayer(bool behind)
        {
            foreach (var target in m_CompactMiniature.GetComponentsInChildren<RayInteractable>(true))
                target.BackgroundPriority = behind && target is MiniatureRotator;

            var root = behind ? m_MiniatureWindow : m_CompactMiniature;
            foreach (var graphic in root.GetComponentsInChildren<Graphic>(true))
                graphic.material = behind ? LowerMaterial(graphic.material) : OriginalMaterial(graphic.material);
            RefreshMiniatureRenderers();
        }

        void RefreshMiniatureRenderers()
        {
            if (!m_CompactMiniature) return;
            foreach (var model in m_CompactMiniature.GetComponentsInChildren<Renderer>(true))
            {
                var materials = model.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < materials.Length; i++)
                {
                    // Resolve both layers before applying the current combination. Follow
                    // may start or stop while the miniature is in its detached window.
                    var source = OriginalMaterial(materials[i]);
                    foreach (var pair in m_LiveMiniatureMaterials)
                        if (pair.Value == source) { source = pair.Key; break; }
                    if (!source) continue;
                    var next = source;
                    if (FollowingLive && source.renderQueue <= (int)UnityEngine.Rendering.RenderQueue.GeometryLast)
                    {
                        // URP resets opaque Lit assets to queue 2000. Draw after the video
                        // and panel glass, before the annotations, without changing blending or ZWrite.
                        if (!m_LiveMiniatureMaterials.TryGetValue(source, out next))
                        {
                            next = new Material(source) { renderQueue = 3001 };
                            m_LiveMiniatureMaterials.Add(source, next);
                        }
                    }
                    if (m_DetachedMiniature) next = LowerMaterial(next);
                    if (materials[i] == next) continue;
                    materials[i] = next;
                    changed = true;
                }
                if (changed) model.sharedMaterials = materials;
            }
        }

        Material LowerMaterial(Material original)
        {
            if (!original || m_LowerMaterials.ContainsValue(original)) return original;
            if (m_LowerMaterials.TryGetValue(original, out var lower)) return lower;
            lower = new Material(original) { renderQueue = Mathf.Clamp(original.renderQueue - 30, 2501, 2999) };
            // Keep the model's depth writes so that the roof occludes the building below it.
            m_LowerMaterials.Add(original, lower);
            return lower;
        }

        Material OriginalMaterial(Material material)
        {
            foreach (var pair in m_LowerMaterials)
                if (pair.Value == material) return pair.Key;
            return material;
        }

        void RaiseDeveloperMenu()
        {
            if (m_ForegroundMenu.canvas)
                RaiseForeground(m_ForegroundMenu.canvas.transform,
                    m_ForegroundMenu.rowTemplate ? m_ForegroundMenu.rowTemplate.transform : null);
        }

        void RaiseForeground(Transform root, Transform template = null, bool restoreOnDock = true,
            Dictionary<Graphic, Material> originals = null)
        {
            originals ??= m_ForegroundOriginals;
            var overlayShader = Resources.Load<Shader>("RemoteFollow/ForegroundGraphic");
            foreach (var graphic in root.GetComponentsInChildren<Graphic>(true))
            {
                if (template && graphic.transform.IsChildOf(template)) continue;
                var original = graphic.material;
                if (!original || originals.ContainsKey(graphic)) continue;
                if (!m_ForegroundMaterials.TryGetValue(original, out var overlay))
                {
                    if (original.HasProperty("_ZTest"))
                    {
                        overlay = new Material(original);
                        overlay.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
                    }
                    else if (overlayShader && original.shader.name == "UI/Default")
                    {
                        overlay = new Material(overlayShader);
                        overlay.CopyPropertiesFromMaterial(original);
                        overlay.renderQueue = original.renderQueue;
                    }
                    else continue;
                    m_ForegroundMaterials.Add(original, overlay);
                }
                if (restoreOnDock) originals.Add(graphic, original);
                graphic.material = overlay;
            }
        }
    }
}
