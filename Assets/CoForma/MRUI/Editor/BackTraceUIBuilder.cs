using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using Unity.VectorGraphics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CoForma.MRUI.Editor
{
    /// <summary>
    /// Rebuilds the BackTrace MR call UI (Figma file "BackTrace (Copy)", Frame 7, node 2576:2166)
    /// as a world-space canvas where 1 Figma px = 1 mm. Text and SF Symbols are baked from the
    /// Figma SVG exports in Figma/Source (outlined vector paths) into alpha textures.
    /// </summary>
    public static class BackTraceUIBuilder
    {
        const string Root = "Assets/CoForma/MRUI";
        const string SourceDir = Root + "/Figma/Source";
        const string GlyphDir = Root + "/Textures/Glyphs";
        const string MatDir = Root + "/Materials";
        const string ScenePath = Root + "/Scenes/BackTraceMR.unity";
        const string DirectionPath = Root + "/Textures/DirectionMarker.png";
        const string AxesPath = Root + "/Textures/AxesXYZ.png";
        const string ArrowPath = Root + "/Textures/GlassArrow.png"; // Figma glass arrow (node 2739:2582 "image 1"), points right
        // Miniature model (placeholder history: Medieval Village "Inn.fbx"). Minhou hall frame: metres, Y up, front = -Z.
        const string InnPath = "Assets/CoForma/Models/MinhouHall/MinhouHall_Baked.obj";
        const string RigPrefab = "Packages/com.meta.xr.sdk.core/Prefabs/OVRCameraRig.prefab";

        public const float FrameW = 2992f, FrameH = 1684f;
        // 1 Figma px = 1 mm * UIScale on the 1.8 m UI plane. 1.0 matched the design's visionOS angular size,
        // but on Quest 3 (~25 px/deg) 1 px was only ~0.8 display pixels and text was unreadably soft.
        public const float UIScale = 1.5f;
        public const float PxToMeters = 0.001f * UIScale;
        public const float ViewDistance = 1.8f;
        const float GlyphScale = 4f;

        /// <summary>
        /// MR mode (false): the real world is passthrough, which apps cannot read, so glass panels are
        /// see-through tinted glass. True re-enables the screen-copy blur (only meaningful for VR/PC scenes).
        /// </summary>
        static readonly bool UseBackdropBlur = false;

        struct Glyph
        {
            public Texture2D tex;
            public Rect rect; // Figma frame coordinates (y down)
        }

        // Paths with an id under "Frame 7" in each SVG export, in document order.
        static readonly (string file, string[] names)[] GlyphSources =
        {
            ("toolbar", new[] { "MessageAll", "Mic", "XmarkToolbar", "Plus", "Waveform" }),
            ("miniX", new[] { "XmarkMini" }),
            ("cardloc", new[] { "Parthenon", "LiveWith", "ChevronRight", "RectSplit", "SG_Card", "SoyGuo_Card" }),
            ("chevron", new[] { "ChevronLeft" }),
            ("more", new[] { "Ellipsis" }),
            ("remote", new[] { "SG_Remote", "SoyGuo_Remote", "AI_Small", "AI_Large", "AILona" }),
            // Frame 10 (expanded miniature view)
            ("chat", new[] { "ChatBubble" }),
            ("curpos", new[] { "CurrentPosition" }),
            // Frame 9 (miniature closed to the small "Overview" card)
            ("overview", new[] { "OverviewLabel" }),
        };

        [MenuItem("CoForma/MR UI/Build BackTrace Call Scene")]
        public static void BuildFromMenu() => Build();

        public static string Build()
        {
            var log = new System.Text.StringBuilder();
            if (SceneManager.GetActiveScene().isDirty)
                throw new InvalidOperationException("The open scene has unsaved changes. Save it first, then rebuild.");

            EnsureFolder(GlyphDir);
            EnsureFolder(MatDir);
            EnsureFolder(Root + "/Scenes");

            var glyphs = BakeGlyphs(log);
            ConfigureTexture(DirectionPath, 1024, true);
            ConfigureTexture(AxesPath, 1024, true);
            ConfigureTexture(ArrowPath, 1024, true);
            EnsureBackdropFeature(log);
            Shader.SetGlobalFloat("_GlassBackdropValid", UseBackdropBlur ? 1f : 0f);
            SetupPassthroughProjectConfig(log);

            var mats = CreateMaterials();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            Camera eye = CreateRig(log);

            CreatePointers(eye, log);

            // World-locked window (standard MR): placed in front of the user once at start, then it stays put;
            // the user moves it by grabbing the window bar under it.
            var root = new GameObject("BackTraceCallUI");
            root.transform.position = new Vector3(0f, 1.6f, ViewDistance);
            root.AddComponent<MRPanelPlacer>().distance = ViewDistance;

            var canvas = CreateCanvas(root.transform, eye, "Canvas_Frame7", new Vector2(FrameW, FrameH));
            var ctl = root.AddComponent<BackTraceUIController>();
            ctl.uiRoot = root.transform;
            ctl.viewDistance = ViewDistance;
            BuildUI(canvas.transform, glyphs, mats, log, ctl);
            CreateWindowBar(canvas.transform, root.transform, mats);
            ctl.Apply(0f, 1f);
            CreatePreviewCamera(root.transform);

            var wallPoints = CreateWallPoints(eye, mats, log);
            var composer = root.GetComponentInChildren<MessageComposer>(true);
            if (composer) { composer.points = wallPoints; composer.author = wallPoints.author; }

            CreateTracking(root, eye, mats, wallPoints, log);
            CreateDesktopSim(eye, log);
            CreateDevMenu(eye, mats, log);
            CreateSession(eye, root.transform, log);

            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            log.AppendLine("Saved " + ScenePath);
            EnsureFirstBuildScene(ScenePath, log);
            Debug.Log("[BackTraceUIBuilder]\n" + log);
            return log.ToString();
        }

        // ------------------------------------------------------------------ glyphs

        static Dictionary<string, Glyph> BakeGlyphs(System.Text.StringBuilder log)
        {
            var result = new Dictionary<string, Glyph>();
            foreach (var (file, names) in GlyphSources)
            {
                var doc = LoadSvg(file);
                var frame = FindById(doc.DocumentElement, "Frame 7") ?? FindById(doc.DocumentElement, "Frame 10") ?? FindById(doc.DocumentElement, "Frame 9");
                if (frame == null) throw new Exception(file + ": Frame 7 / 9 / 10 group not found");
                Vector2 origin = FrameOrigin(frame);
                var vb = ParseFloats(doc.DocumentElement.GetAttribute("viewBox"));
                var paths = frame.GetElementsByTagName("path").Cast<XmlElement>()
                    .Where(e => !string.IsNullOrEmpty(e.GetAttribute("id"))).ToList();
                if (paths.Count != names.Length)
                    throw new Exception($"{file}: expected {names.Length} glyph paths, found {paths.Count} ({string.Join(" | ", paths.Select(p => p.GetAttribute("id")))})");

                for (int i = 0; i < names.Length; i++)
                {
                    string attrs = " fill=\"white\"" + CopyAttr(paths[i], "fill-rule") + CopyAttr(paths[i], "clip-rule");
                    string svg = Svg(vb[2], vb[3], $"<path d=\"{paths[i].GetAttribute("d")}\"{attrs}/>");
                    BakeSvg(names[i], svg, out Rect bounds);
                    result[names[i]] = new Glyph { rect = new Rect(origin + bounds.position, bounds.size) };
                }
            }

            // Resize handle: a stroked arc exported in its own (unrotated) 62x62 box.
            var rdoc = LoadSvg("resize");
            var rp = (XmlElement)rdoc.GetElementsByTagName("path")[0];
            var rvb = ParseFloats(rdoc.DocumentElement.GetAttribute("viewBox"));
            string stroke = $"<path d=\"{rp.GetAttribute("d")}\" stroke=\"white\" stroke-width=\"{rp.GetAttribute("stroke-width")}\" stroke-linecap=\"round\" fill=\"none\"/>";
            BakeSvg("ResizeHandle", Svg(rvb[2], rvb[3], stroke), out Rect rb);
            result["ResizeHandle"] = new Glyph { rect = rb }; // local to the 62x62 box

            AssetDatabase.Refresh();
            foreach (var k in result.Keys.ToList())
            {
                var g = result[k];
                g.tex = ImportGlyph(GlyphDir + "/" + k + ".png");
                result[k] = g;
            }
            log.AppendLine($"Baked {result.Count} glyph textures into {GlyphDir}");
            return result;
        }

        static XmlDocument LoadSvg(string name)
        {
            var doc = new XmlDocument { XmlResolver = null };
            doc.LoadXml(File.ReadAllText(SourceDir + "/" + name + ".svg.txt"));
            return doc;
        }

        static string Svg(float w, float h, string body) =>
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(w)}\" height=\"{F(h)}\" viewBox=\"0 0 {F(w)} {F(h)}\">{body}</svg>";

        static string CopyAttr(XmlElement e, string a) =>
            e.HasAttribute(a) ? $" {a}=\"{e.GetAttribute(a)}\"" : "";

        static XmlElement FindById(XmlElement e, string id)
        {
            if (e.GetAttribute("id") == id) return e;
            foreach (XmlNode c in e.ChildNodes)
                if (c is XmlElement ce && FindById(ce, id) is { } found) return found;
            return null;
        }

        // The white frame background rect carries translate(-x -y): the export origin in frame space.
        static Vector2 FrameOrigin(XmlElement frame)
        {
            foreach (XmlNode c in frame.ChildNodes)
            {
                if (c is XmlElement e && e.Name == "rect" && e.HasAttribute("transform"))
                {
                    var v = ParseFloats(e.GetAttribute("transform").Replace("translate", ""));
                    return new Vector2(-v[0], -v[1]);
                }
            }
            return Vector2.zero;
        }

        static void BakeSvg(string name, string svg, out Rect bounds)
        {
            var info = SVGParser.ImportSVG(new StringReader(svg), ViewportOptions.DontPreserve);
            var opts = new VectorUtils.TessellationOptions
            {
                StepDistance = 0.05f,
                MaxCordDeviation = 0.005f,
                MaxTanAngleDeviation = 0.01f,
                SamplingStepSize = 0.005f
            };
            var geoms = VectorUtils.TessellateScene(info.Scene, opts);

            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
            foreach (var g in geoms)
                foreach (var v in g.Vertices)
                {
                    var p = g.WorldTransform.MultiplyPoint(v);
                    min = Vector2.Min(min, p);
                    max = Vector2.Max(max, p);
                }
            bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);

            // Pad by one texel so anti-aliased edges are not clipped.
            float pad = 1f / GlyphScale;
            bounds = Rect.MinMaxRect(min.x - pad, min.y - pad, max.x + pad, max.y + pad);
            int w = Mathf.Max(1, Mathf.CeilToInt(bounds.width * GlyphScale));
            int h = Mathf.Max(1, Mathf.CeilToInt(bounds.height * GlyphScale));
            bounds.size = new Vector2(w / GlyphScale, h / GlyphScale);

            var tex = Rasterize(geoms, bounds, w, h);
            string path = GlyphDir + "/" + name + ".png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        // Software rasterizer: 4x4 supersampled coverage of the tessellated triangles (SVG space, y down).
        static Texture2D Rasterize(List<VectorUtils.Geometry> geoms, Rect bounds, int w, int h)
        {
            const int SS = 4;
            int sw = w * SS, sh = h * SS;
            var hit = new bool[sw * sh];
            float k = GlyphScale * SS;
            foreach (var g in geoms)
            {
                var v = g.Vertices;
                var idx = g.Indices;
                var pts = new Vector2[v.Length];
                for (int i = 0; i < v.Length; i++)
                    pts[i] = (g.WorldTransform.MultiplyPoint(v[i]) - bounds.min) * k;
                for (int t = 0; t + 2 < idx.Length; t += 3)
                {
                    Vector2 a = pts[idx[t]], b = pts[idx[t + 1]], c = pts[idx[t + 2]];
                    float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                    if (Mathf.Abs(area) < 1e-9f) continue;
                    int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))));
                    int x1 = Mathf.Min(sw - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
                    int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))));
                    int y1 = Mathf.Min(sh - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
                    float s = Mathf.Sign(area);
                    for (int y = y0; y <= y1; y++)
                    {
                        float py = y + 0.5f;
                        for (int x = x0; x <= x1; x++)
                        {
                            float px = x + 0.5f;
                            float e0 = ((b.x - a.x) * (py - a.y) - (b.y - a.y) * (px - a.x)) * s;
                            float e1 = ((c.x - b.x) * (py - b.y) - (c.y - b.y) * (px - b.x)) * s;
                            float e2 = ((a.x - c.x) * (py - c.y) - (a.y - c.y) * (px - c.x)) * s;
                            if (e0 >= 0 && e1 >= 0 && e2 >= 0) hit[y * sw + x] = true;
                        }
                    }
                }
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var px32 = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int n = 0;
                    for (int j = 0; j < SS; j++)
                        for (int i = 0; i < SS; i++)
                            if (hit[(y * SS + j) * sw + x * SS + i]) n++;
                    // SVG y-down -> texture y-up.
                    px32[(h - 1 - y) * w + x] = new Color32(255, 255, 255, (byte)(n * 255 / (SS * SS)));
                }
            tex.SetPixels32(px32);
            tex.Apply();
            return tex;
        }

        static Texture2D ImportGlyph(string path)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.textureType = TextureImporterType.Default;
            imp.alphaIsTransparency = true;
            imp.mipmapEnabled = true;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.filterMode = FilterMode.Trilinear;
            imp.anisoLevel = 4;        // panels are often seen at an angle
            imp.mipMapBias = -0.5f;    // pick the sharper mip; glyphs are supersampled, so no shimmer
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.maxTextureSize = 4096;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static void ConfigureTexture(string path, int maxSize, bool mips)
        {
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) return;
            imp.textureType = TextureImporterType.Default;
            imp.mipmapEnabled = mips;
            imp.filterMode = FilterMode.Trilinear;
            imp.anisoLevel = 4;
            if (mips) imp.mipMapBias = -0.5f;
            imp.maxTextureSize = maxSize;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.SaveAndReimport();
        }

        // ------------------------------------------------------------------ materials

        class Mats
        {
            public Material shape, plusDarker, shapeOverlay, glassBlob;
            public Material popupShape, popupGlass, popupText; // queue 3100: drawn over the 3D miniature
            public Material glassBubble; // message cards and the attach tray
            public Material glassIOS, glassIOSOnPanel, glassBack, glassMore, glassCard, glassPanel, glassCell;
        }

        static Mats CreateMaterials()
        {
            var m = new Mats();
            m.shape = SaveMat("M_FigmaShape", new Material(Shader.Find("CoForma/UI/FigmaShape")));
            var pd = new Material(Shader.Find("CoForma/UI/FigmaShape"));
            pd.SetFloat("_PlusDarker", 1f);
            pd.SetFloat("_SrcBlend", (float)BlendMode.DstColor);
            pd.SetFloat("_DstBlend", (float)BlendMode.Zero);
            pd.SetFloat("_BlendOp", (float)BlendOp.Add);
            m.plusDarker = SaveMat("M_FigmaShape_PlusDarker", pd);
            // Annotations drawn over the 3D miniature (Figma draws them on top of the overview image).
            var ov = new Material(Shader.Find("CoForma/UI/FigmaShape"));
            ov.SetFloat("_ZTest", (float)CompareFunction.Always);
            m.shapeOverlay = SaveMat("M_FigmaShape_Overlay", ov);
            m.shapeOverlay.renderQueue = 3002;

            Vector4 panelTint = new Vector4(76 / 255f, 76 / 255f, 76 / 255f, 0.48f);
            // iOS 26 glass control (Search Field / round buttons): white 65% + color-burn #DDD + darken #F7F7F7.
            m.glassIOS = Glass("M_Glass_iOS", 14, Vector4.zero, new Vector4(1, 1, 1, 0.65f), true, true, 1f, 16, 0, 0.8f, 315,
                new Vector4(0.96f, 0.96f, 0.96f, 0.8f));
            m.glassIOSOnPanel = Glass("M_Glass_iOS_OnPanel", 14, panelTint, new Vector4(1, 1, 1, 0.65f), true, true, 1f, 16, 0, 0.8f, 315,
                new Vector4(0.96f, 0.96f, 0.96f, 0.8f));
            m.glassBack = Glass("M_Glass_ClearBack", 160, Vector4.zero, new Vector4(217 / 255f, 217 / 255f, 217 / 255f, 0.2f), false, false, 0.8f, 40, 0.5f, 0.8f, -45,
                new Vector4(0.42f, 0.42f, 0.42f, 0.45f));
            m.glassMore = Glass("M_Glass_ClearMore", 200, Vector4.zero, new Vector4(217 / 255f, 217 / 255f, 217 / 255f, 0.2f), false, false, 0.8f, 40, 0.5f, 0.8f, -45,
                new Vector4(0.42f, 0.42f, 0.42f, 0.45f));
            m.glassCard = Glass("M_Glass_Card", 100, Vector4.zero, new Vector4(11 / 255f, 11 / 255f, 11 / 255f, 0.1f), false, false, 0.8f, 40, 0.5f, 0.8f, -45,
                new Vector4(0.16f, 0.15f, 0.14f, 0.55f));
            m.glassPanel = Glass("M_Glass_Panel", 9, Vector4.zero, panelTint, false, false, 0.8f, 71, 0.94f, 0.8f, -45,
                new Vector4(0.3f, 0.3f, 0.3f, 0.55f));
            m.glassCell = Glass("M_Glass_Cell", 9, panelTint, new Vector4(197 / 255f, 197 / 255f, 197 / 255f, 0.2f), false, false, 0.8f, 71, 0.94f, 0.8f, -45,
                new Vector4(0.77f, 0.77f, 0.77f, 0.2f));
            // Message toolbar glass (search capsule + round button as one smooth-union blob; tint from vertex colour).
            m.glassBlob = Glass("M_Glass_Blob", 14, Vector4.zero, new Vector4(1, 1, 1, 0.65f), true, true, 1f, 16, 0, 0.8f, 315,
                new Vector4(0.96f, 0.96f, 0.96f, 0.8f));
            m.glassBlob.EnableKeyword("_GLASS_BLOB");

            // Message card / attach tray (Figma Frame 15 card: rgba(173,173,173,0.3), r37.6); a bit deeper in MR for white text.
            m.glassBubble = Glass("M_Glass_Bubble", 30, Vector4.zero, new Vector4(173 / 255f, 173 / 255f, 173 / 255f, 0.3f), false, false, 0.8f, 40, 0.5f, 0.8f, -45,
                new Vector4(0.46f, 0.46f, 0.46f, 0.62f));

            // Point dialog (Figma Frame 21: rgba(216,216,216,0.53), r55) over dimmed passthrough.
            m.popupGlass = Glass("M_Glass_Popup", 40, Vector4.zero, new Vector4(216 / 255f, 216 / 255f, 216 / 255f, 0.53f), false, false, 0.8f, 60, 0.5f, 0.8f, -45,
                new Vector4(0.56f, 0.56f, 0.56f, 0.66f));
            m.popupGlass.renderQueue = 3100;
            EditorUtility.SetDirty(m.popupGlass);
            var ps = new Material(Shader.Find("CoForma/UI/FigmaShape"));
            ps.renderQueue = 3100;
            m.popupShape = SaveMat("M_FigmaShape_Popup", ps);
            var pt = new Material(Shader.Find("UI/Default"));
            pt.renderQueue = 3100;
            m.popupText = SaveMat("M_UIText_Popup", pt);
            EditorUtility.SetDirty(m.glassBlob);
            return m;
        }

        static Material Glass(string name, float blur, Vector4 under, Vector4 fill, bool burn, bool darken,
            float refraction, float depth, float dispersion, float light, float angle, Vector4 mr)
        {
            var mat = new Material(Shader.Find("CoForma/UI/FigmaGlass"));
            mat.SetFloat("_BlurRadius", blur);
            mat.SetVector("_UnderTint", under);
            mat.SetVector("_FillColor", fill);
            mat.SetVector("_BurnColor", new Vector4(221 / 255f, 221 / 255f, 221 / 255f, 1));
            mat.SetFloat("_BurnOn", burn ? 1 : 0);
            mat.SetVector("_DarkenColor", new Vector4(247 / 255f, 247 / 255f, 247 / 255f, 1));
            mat.SetFloat("_DarkenOn", darken ? 1 : 0);
            mat.SetFloat("_Refraction", refraction);
            mat.SetFloat("_Depth", depth);
            mat.SetFloat("_Dispersion", dispersion);
            mat.SetFloat("_LightIntensity", light);
            mat.SetFloat("_LightAngle", angle);
            mat.SetVector("_MRColor", mr);
            return SaveMat(name, mat);
        }

        static Material SaveMat(string name, Material mat)
        {
            string path = MatDir + "/" + name + ".mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                existing.shader = mat.shader;
                existing.CopyPropertiesFromMaterial(mat);
                existing.renderQueue = mat.renderQueue;
                EditorUtility.SetDirty(existing);
                return existing;
            }
            mat.name = name;
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        // ------------------------------------------------------------------ rendering / XR setup

        static void EnsureBackdropFeature(System.Text.StringBuilder log)
        {
            foreach (var guid in AssetDatabase.FindAssets("t:UniversalRendererData", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                if (data == null) continue;
                var existing = data.rendererFeatures.FirstOrDefault(f => f is GlassBackdropFeature);
                if (existing != null)
                {
                    if (existing.isActive != UseBackdropBlur)
                    {
                        existing.SetActive(UseBackdropBlur);
                        EditorUtility.SetDirty(existing);
                        EditorUtility.SetDirty(data);
                        log.AppendLine($"GlassBackdropFeature {(UseBackdropBlur ? "enabled" : "disabled")} on {path}");
                    }
                    continue;
                }
                if (!UseBackdropBlur) continue;

                var feat = ScriptableObject.CreateInstance<GlassBackdropFeature>();
                feat.name = "GlassBackdrop";
                AssetDatabase.AddObjectToAsset(feat, data);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feat, out string _, out long localId);

                var so = new SerializedObject(data);
                var feats = so.FindProperty("m_RendererFeatures");
                var map = so.FindProperty("m_RendererFeatureMap");
                feats.arraySize++;
                feats.GetArrayElementAtIndex(feats.arraySize - 1).objectReferenceValue = feat;
                map.arraySize++;
                map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(data);
                log.AppendLine("Added GlassBackdropFeature to " + path);
            }
        }

        static Type FindType(string name) =>
            AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => { try { return a.GetType(name); } catch { return null; } })
                .FirstOrDefault(t => t != null);

        static void SetMember(object obj, string member, object value)
        {
            var t = obj.GetType();
            var f = t.GetField(member, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f != null)
            {
                f.SetValue(obj, value is string s && f.FieldType.IsEnum ? Enum.Parse(f.FieldType, s) : value);
                return;
            }
            var p = t.GetProperty(member, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (p != null && p.CanWrite)
                p.SetValue(obj, value is string s2 && p.PropertyType.IsEnum ? Enum.Parse(p.PropertyType, s2) : value);
            else
                Debug.LogWarning($"[BackTraceUIBuilder] {t.Name}.{member} not found");
        }

        static void SetupPassthroughProjectConfig(System.Text.StringBuilder log)
        {
            try
            {
                var cfgType = FindType("OVRProjectConfig");
                if (cfgType == null) { log.AppendLine("OVRProjectConfig not found; check passthrough support manually."); return; }
                var get = cfgType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                    .First(m => m.Name == "GetOrCreateProjectConfig" || m.Name == "GetProjectConfig");
                var args = get.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
                var cfg = get.Invoke(null, args);
                var f = cfgType.GetField("insightPassthroughSupport", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                        ?? cfgType.GetField("_insightPassthroughSupport", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (f == null) { log.AppendLine("insightPassthroughSupport field not found."); return; }
                var cur = f.GetValue(cfg).ToString();
                var enabled = cfgType.GetField("insightPassthroughEnabled", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (cur == "None" || (enabled != null && !(bool)enabled.GetValue(cfg)))
                {
                    if (cur == "None") f.SetValue(cfg, Enum.Parse(f.FieldType, "Supported"));
                    enabled?.SetValue(cfg, true);
                    var commit = cfgType.GetMethod("CommitProjectConfig", BindingFlags.Public | BindingFlags.Static);
                    commit?.Invoke(null, new[] { cfg });
                    log.AppendLine($"Passthrough support: {cur} -> {f.GetValue(cfg)}, insightPassthroughEnabled = true (OVRProjectConfig)");
                }
                else log.AppendLine("Passthrough support already " + cur);

                // Boundary visibility (adds com.oculus.permission.BOUNDARY_VISIBILITY to the manifest), so
                // MRDisplaySettings can hide the Guardian boundary while passthrough is on.
                var bv = cfgType.GetField("boundaryVisibilitySupport", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (bv != null && bv.GetValue(cfg).ToString() != "Required")
                {
                    var was = bv.GetValue(cfg).ToString();
                    bv.SetValue(cfg, Enum.Parse(bv.FieldType, "Required"));
                    cfgType.GetMethod("CommitProjectConfig", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, new[] { cfg });
                    log.AppendLine($"Boundary visibility support: {was} -> Required (OVRProjectConfig)");
                }
                else if (bv == null) log.AppendLine("boundaryVisibilitySupport field not found.");

                // Wall points: names are typed on the Quest system keyboard.
                var kb = cfgType.GetField("requiresSystemKeyboard", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (kb != null && !(bool)kb.GetValue(cfg))
                {
                    kb.SetValue(cfg, true);
                    cfgType.GetMethod("CommitProjectConfig", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, new[] { cfg });
                    log.AppendLine("System keyboard enabled (OVRProjectConfig.requiresSystemKeyboard)");
                }
            }
            catch (Exception e)
            {
                log.AppendLine("Passthrough project config not changed: " + e.Message);
            }
        }

        static Camera CreateRig(System.Text.StringBuilder log)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RigPrefab);
            var rig = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            rig.name = "OVRCameraRig";

            var mgrType = FindType("OVRManager");
            var mgr = mgrType != null ? rig.GetComponent(mgrType) : null;
            if (mgr != null)
            {
                SetMember(mgr, "isInsightPassthroughEnabled", true);
                // Stage space is fixed to the room. The prefab default (EyeLevel = OpenXR LOCAL space) is redefined
                // by every recenter, which swung all world-locked UI around the user and left it skewed.
                SetMember(mgr, "_trackingOriginType", "Stage");
            }

            var ptType = FindType("OVRPassthroughLayer");
            if (ptType != null)
                rig.AddComponent(ptType); // Meta XR SDK v209: full-screen underlay by default.
            else log.AppendLine("OVRPassthroughLayer type not found.");
            rig.AddComponent<MRDisplaySettings>(); // boundary suppression + foveation level

            var eyeT = rig.transform.Find("TrackingSpace/CenterEyeAnchor");
            var eye = eyeT ? eyeT.GetComponent<Camera>() : rig.GetComponentInChildren<Camera>();
            if (eye != null)
            {
                eye.clearFlags = CameraClearFlags.SolidColor;
                eye.backgroundColor = new Color(0, 0, 0, 0);
                eye.nearClipPlane = 0.05f;
            }
            return eye;
        }

        // Touch controller rays (index trigger drags the miniature).
        // ------------------------------------------------------------------ point tracking (Figma Frame 23)

        static void CreateTracking(GameObject uiRoot, Camera eye, Mats m, WallPointManager pts, System.Text.StringBuilder log)
        {
            var font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);
            var go = new GameObject("Tracking");
            var tc = go.AddComponent<TrackingController>();
            var top = uiRoot.transform.Find("Canvas_Frame7/TopBar");
            tc.cardNormal = top.Find("CardNormal").GetComponent<CanvasGroup>();
            var ct = top.Find("CardTracking");
            tc.cardTracking = ct.GetComponent<CanvasGroup>();
            tc.cardTrackingText = ct.GetComponentInChildren<Text>(true);
            tc.backButton = top.Find("BackButton").GetComponent<RayButton>();
            tc.points = pts;
            Color white = Color.white;

            // Guide arrow (Figma glass arrow, node 2739:2582): in the middle of the view, ~1 m ahead,
            // turning to point at the tracked point and nudging that way; "name · distance" label under it.
            var edgeRoot = new GameObject("GuideArrow").transform;
            edgeRoot.SetParent(go.transform, false);
            var edgeCanvas = CreateCanvas(edgeRoot, eye, "Canvas_GuideArrow", new Vector2(900, 900));
            edgeCanvas.transform.localScale = Vector3.one * (PxToMeters * 1.0f / ViewDistance);
            edgeCanvas.gameObject.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 3;
            tc.edgeGroup = edgeCanvas.gameObject.AddComponent<CanvasGroup>();
            var et = edgeCanvas.transform;
            const float arrowW = 480f, arrowH = arrowW * 1176f / 1337f; // GlassArrow.png aspect
            var arrowRt = (RectTransform)new GameObject("Arrow", typeof(RectTransform)) { layer = 5 }.transform;
            arrowRt.SetParent(et, false);
            arrowRt.anchorMin = arrowRt.anchorMax = new Vector2(0.5f, 0.5f);
            arrowRt.pivot = new Vector2(0.5f, 0.491f); // centre of the arrow shape in GlassArrow.png
            arrowRt.sizeDelta = new Vector2(arrowW, arrowH);
            arrowRt.anchoredPosition = Vector2.zero;
            var arrowImg = Shape("Image", arrowRt, 0, 0, arrowW, arrowH, Color.white, 0, m.popupShape);
            arrowImg.texture = AssetDatabase.LoadAssetAtPath<Texture2D>(ArrowPath);
            tc.edgeArrow = arrowRt;
            tc.coneAngleOffset = 0f; // the arrow in the image already points right (0°)

            var labelRt = (RectTransform)new GameObject("Label", typeof(RectTransform)) { layer = 5 }.transform;
            labelRt.SetParent(et, false);
            labelRt.anchorMin = labelRt.anchorMax = labelRt.pivot = new Vector2(0.5f, 0.5f);
            labelRt.sizeDelta = new Vector2(440, 80);
            Shape("Pill", labelRt, 0, 0, 440, 80, white, 40, m.popupGlass);
            tc.edgeLabel = MakeText("Text", labelRt, font, new Rect(0, 0, 440, 80), 38, white, FontStyle.Bold, TextAnchor.MiddleCenter, m.popupText);
            tc.edgeLabelRoot = labelRt;
            tc.labelFollowsDirection = false;
            tc.labelFixed = new Vector2(0, -260);
            tc.edgeRadius = 0f;      // centred in the view
            tc.edgeDistance = 1.0f;
            tc.edgeDrop = 0.06f;     // a little below the gaze line, so it doesn't sit on what you look at
            tc.edgeGuide = edgeRoot;

            // Distance tag hanging under the tracked point.
            var tagRoot = new GameObject("DistanceTag").transform;
            tagRoot.SetParent(go.transform, false);
            var tagCanvas = CreateCanvas(tagRoot, eye, "Canvas_Tag", new Vector2(200, 64));
            tagCanvas.transform.localScale = Vector3.one * 0.0015f;
            ((RectTransform)tagCanvas.transform).pivot = new Vector2(0.5f, 1f);
            tagCanvas.gameObject.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 3;
            tc.tagGroup = tagCanvas.gameObject.AddComponent<CanvasGroup>();
            Shape("Pill", tagCanvas.transform, 0, 0, 200, 64, white, 32, m.popupGlass);
            tc.tagLabel = MakeText("Label", tagCanvas.transform, font, new Rect(0, 0, 200, 64), 36, white, FontStyle.Bold, TextAnchor.MiddleCenter, m.popupText);
            tc.distanceTag = tagRoot;
            log.AppendLine("Point tracking: top-card title, back button, edge guide and distance tag");
        }

        // ------------------------------------------------------------------ desktop simulation

        // PC testing without a headset: DesktopSimulator (mouse/keyboard for head + right controller) and a simple
        // room standing in for passthrough. Both switch off by themselves when a headset is connected.
        static void CreateDesktopSim(Camera eye, System.Text.StringBuilder log)
        {
            var go = new GameObject("DesktopSim");
            var sim = go.AddComponent<DesktopSimulator>();
            sim.rig = eye ? eye.transform.root : null;
            sim.font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);

            var room = new GameObject("SimRoom");
            room.transform.SetParent(go.transform, false);
            EnsureFolder(MatDir + "/Sim");
            Material Lit(string name, Color c, float smooth)
            {
                var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                mat.SetColor("_BaseColor", c);
                mat.SetFloat("_Smoothness", smooth);
                return SaveMat("Sim/" + name, mat);
            }
            var wall = Lit("M_SimWall", new Color(0.80f, 0.78f, 0.74f), 0.15f);
            var wallSide = Lit("M_SimWallSide", new Color(0.72f, 0.70f, 0.66f), 0.15f);
            var floor = Lit("M_SimFloor", new Color(0.42f, 0.35f, 0.29f), 0.3f);
            var ceiling = Lit("M_SimCeiling", new Color(0.92f, 0.92f, 0.90f), 0.05f);
            var column = Lit("M_SimColumn", new Color(0.86f, 0.80f, 0.70f), 0.2f);

            // 7 m x 6.7 m x 3.2 m room around the start position (eyes at the origin's XZ, UI window 1.8 m ahead).
            const float x0 = -3.5f, x1 = 3.5f, z0 = -2.5f, z1 = 4.2f, h = 3.2f, t = 0.1f;
            void Box(string name, Vector3 center, Vector3 size, Material mat)
            {
                var b = GameObject.CreatePrimitive(PrimitiveType.Cube);
                b.name = name;
                b.transform.SetParent(room.transform, false);
                b.transform.localPosition = center;
                b.transform.localScale = size;
                var r = b.GetComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            Box("Floor", new Vector3(0, -t / 2, (z0 + z1) / 2), new Vector3(x1 - x0, t, z1 - z0), floor);
            Box("Ceiling", new Vector3(0, h + t / 2, (z0 + z1) / 2), new Vector3(x1 - x0, t, z1 - z0), ceiling);
            Box("Wall_Front", new Vector3(0, h / 2, z1 + t / 2), new Vector3(x1 - x0, h, t), wall);
            Box("Wall_Back", new Vector3(0, h / 2, z0 - t / 2), new Vector3(x1 - x0, h, t), wallSide);
            Box("Wall_Left", new Vector3(x0 - t / 2, h / 2, (z0 + z1) / 2), new Vector3(t, h, z1 - z0), wallSide);
            Box("Wall_Right", new Vector3(x1 + t / 2, h / 2, (z0 + z1) / 2), new Vector3(t, h, z1 - z0), wallSide);
            foreach (var x in new[] { -2.4f, 2.4f })
            {
                var c = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                c.name = "Column";
                c.transform.SetParent(room.transform, false);
                c.transform.localPosition = new Vector3(x, h / 2, 3.0f);
                c.transform.localScale = new Vector3(0.5f, h / 2, 0.5f);
                var r = c.GetComponent<MeshRenderer>();
                r.sharedMaterial = column;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            room.SetActive(false); // DesktopSimulator turns it on only when there is no headset
            sim.simRoom = room;
            log.AppendLine("Desktop simulator + stand-in room created");
        }

        // ------------------------------------------------------------------ wall points

        // Noto Sans SC (SIL OFL), static Medium (wght 500) cut from the variable font, which Unity would only read
        // at its default Thin weight. Titles add Unity's bold style to look Semibold like Figma.
        const string FontPath = Root + "/Fonts/NotoSansSC-Medium.ttf";

        // Wall points: manager (A adds, B deletes), Depth-API raycaster, marker template and the point dialog.
        static WallPointManager CreateWallPoints(Camera eye, Mats m, System.Text.StringBuilder log)
        {
            var font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);
            if (font == null) log.AppendLine("Font missing: " + FontPath);

            var root = new GameObject("WallPoints");
            var mgr = root.AddComponent<WallPointManager>();
            mgr.pointer = eye ? eye.transform.root.GetComponentsInChildren<ControllerRayPointer>(true)
                .FirstOrDefault(p => p.hand == ControllerRayPointer.Hand.Right) : null;

            // Depth API raycasting against the real room (Quest 3/3S). Disabled here; the manager turns it on at
            // runtime only when the headset supports it (the components log errors otherwise, e.g. in the Editor).
            var envGo = new GameObject("EnvironmentRaycast");
            envGo.transform.SetParent(root.transform, false);
            var depth = envGo.AddComponent<Meta.XR.EnvironmentDepth.EnvironmentDepthManager>();
            depth.enabled = false;
            var ray = envGo.AddComponent<Meta.XR.EnvironmentRaycastManager>();
            ray.enabled = false;
            mgr.environment = ray;
            mgr.depthManager = depth;

            mgr.markerTemplate = CreateMarkerTemplate(root.transform, eye, m, font);
            mgr.popup = CreatePointPopup(root.transform, eye, m, font);
            log.AppendLine("Wall points: manager, Depth-API raycaster, marker template and point dialog created");
            return mgr;
        }

        // Point marker: the "button_interactive" look (glow rings, white disc, inner shadow) with the name's first
        // character, ~94 mm across, lying flat on the wall (front = -Z).
        static GameObject CreateMarkerTemplate(Transform parent, Camera eye, Mats m, Font font)
        {
            var go = new GameObject("WallPointTemplate");
            go.transform.SetParent(parent, false);
            var wp = go.AddComponent<WallPoint>();
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(0.11f, 0.11f, 0.03f);

            var visual = new GameObject("Visual").transform;
            visual.SetParent(go.transform, false);
            var canvas = CreateCanvas(visual, eye, "Canvas_Point", new Vector2(72, 72));
            canvas.transform.localScale = Vector3.one * 0.0013f;
            var scaler = canvas.gameObject.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 4;
            var group = canvas.gameObject.AddComponent<CanvasGroup>();

            Color white = Color.white;
            var t = canvas.transform;
            var glowOuter = Shape("Glow_Outer", t, 0, 0, 72, 72, white, 36, m.shape);
            glowOuter.mode = FigmaRect.ShapeMode.OuterStroke; glowOuter.strokeWidth = 6; glowOuter.blur = 15;
            var glowInner = Shape("Glow_Inner", t, 0, 0, 72, 72, white, 36, m.shape);
            glowInner.mode = FigmaRect.ShapeMode.OuterStroke; glowInner.strokeWidth = 3; glowInner.blur = 6;
            DropShadow("Shadow", t, 0, 0, 72, 72, 36, 0.25f, new Vector2(6, 6), 6, m);
            Shape("Fill", t, 0, 0, 72, 72, new Color(1, 1, 1, 0.8f), 36, m.shape);
            var inner = Shape("InnerShadow", t, 0, 0, 72, 72, new Color(0, 0, 0, 0.25f), 36, m.shape);
            inner.mode = FigmaRect.ShapeMode.InnerShadow; inner.offset = new Vector2(6, 6); inner.blur = 12; inner.gammaAlphaFix = true;
            var label = MakeText("Initial", t, font, new Rect(0, 2, 72, 68), 38, Color.black, FontStyle.Bold, TextAnchor.MiddleCenter, null);
            // Tracking ripple (WallPoint.SetTracked): a thin ring scaled out from the disc; invisible until tracked.
            var halo = Shape("Halo", t, 0, 0, 72, 72, new Color(1, 1, 1, 0f), 36, m.shape);
            halo.mode = FigmaRect.ShapeMode.OuterStroke; halo.strokeWidth = 3; halo.blur = 1;
            halo.transform.SetAsFirstSibling();
            wp.halo = halo;

            wp.visual = visual;
            wp.group = group;
            wp.initialLabel = label;
            go.SetActive(false);
            return go;
        }

        // Dialog after Figma "Frame 21" (795 x 560 at 1 px = 1 mm on the 1.8 m UI plane), shown 1.2 m away and
        // scaled so it looks the same size as in the design.
        static PointPopup CreatePointPopup(Transform parent, Camera eye, Mats m, Font font)
        {
            const float W = 795f, H = 560f, dist = 1.2f;
            var go = new GameObject("PointPopup");
            go.transform.SetParent(parent, false);
            var popup = go.AddComponent<PointPopup>();
            popup.distance = dist;

            var canvas = CreateCanvas(go.transform, eye, "Canvas_Popup", new Vector2(W, H));
            canvas.transform.localScale = Vector3.one * (PxToMeters * dist / ViewDistance);
            canvas.gameObject.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 3;
            popup.group = canvas.gameObject.AddComponent<CanvasGroup>();

            var content = Group("Content", canvas.transform); // spring-scaled about the dialog centre
            popup.scaleRoot = content;
            Color white = Color.white;

            // Frame 21 offsets are relative to the dialog rect (1102, 579).
            Shape("Glass", content, 0, 0, W, H, white, 55, m.popupGlass);

            // Thumbnail: the point marker look with the (live) initial.
            Shape("Thumb_Fill", content, 30, 40, 146, 146, new Color(1, 1, 1, 0.85f), 73, m.popupShape);
            var ti = Shape("Thumb_InnerShadow", content, 30, 40, 146, 146, new Color(0, 0, 0, 0.22f), 73, m.popupShape);
            ti.mode = FigmaRect.ShapeMode.InnerShadow; ti.offset = new Vector2(8, 8); ti.blur = 20; ti.gammaAlphaFix = true;
            popup.thumbInitial = MakeText("Thumb_Initial", content, font, new Rect(30, 42, 146, 142), 72, Color.black, FontStyle.Bold, TextAnchor.MiddleCenter, m.popupText);

            popup.title = MakeText("Title", content, font, new Rect(205, 51, 560, 84), 60, white, FontStyle.Bold, TextAnchor.MiddleLeft, m.popupText);
            popup.subtitle = MakeText("Subtitle", content, font, new Rect(205, 129, 560, 44), 30, Hex("#E9E9E9"), FontStyle.Bold, TextAnchor.MiddleLeft, m.popupText);
            popup.body = MakeText("Body", content, font, new Rect(33, 240, 721, 120), 46, white, FontStyle.Normal, TextAnchor.UpperLeft, m.popupText);
            popup.body.horizontalOverflow = HorizontalWrapMode.Wrap;

            // Name field (Add mode): tap it to bring the keyboard back.
            var fieldRect = new Rect(34, 236, 727, 110);
            var fieldIn = ButtonRoot("NameField", content, fieldRect, out var fieldBtn);
            fieldBtn.hoverScale = 1.02f; fieldBtn.pressScale = 0.98f;
            Shape("Box", fieldIn, fieldRect.x, fieldRect.y, fieldRect.width, fieldRect.height, new Color(1, 1, 1, 0.2f), 30, m.popupShape);
            var stroke = Shape("Stroke", fieldIn, fieldRect.x, fieldRect.y, fieldRect.width, fieldRect.height, new Color(1, 1, 1, 0.45f), 30, m.popupShape);
            stroke.mode = FigmaRect.ShapeMode.OuterStroke; stroke.strokeWidth = 2;
            popup.nameText = MakeText("Name", fieldIn, font, new Rect(fieldRect.x + 32, fieldRect.y, fieldRect.width - 64, fieldRect.height), 46, white, FontStyle.Normal, TextAnchor.MiddleLeft, m.popupText);
            popup.nameField = fieldBtn.gameObject;
            popup.nameButton = fieldBtn;

            // Buttons (Figma: Cancel red, action black on #D9D9D9 pills).
            var cancelRect = new Rect(34, 440, 357, 85);
            var cIn = ButtonRoot("CancelButton", content, cancelRect, out var cBtn);
            Shape("Pill", cIn, cancelRect.x, cancelRect.y, cancelRect.width, cancelRect.height, Hex("#D9D9D9"), 42.5f, m.popupShape);
            cBtn.highlight = PopupHighlight(cIn, cancelRect, m);
            MakeText("Label", cIn, font, cancelRect, 44, Hex("#FF4141"), FontStyle.Normal, TextAnchor.MiddleCenter, m.popupText).text = "Cancel";
            popup.cancelButton = cBtn;

            var okRect = new Rect(416, 440, 346, 85);
            var oIn = ButtonRoot("ConfirmButton", content, okRect, out var oBtn);
            Shape("Pill", oIn, okRect.x, okRect.y, okRect.width, okRect.height, Hex("#D9D9D9"), 42.5f, m.popupShape);
            oBtn.highlight = PopupHighlight(oIn, okRect, m);
            popup.confirmLabel = MakeText("Label", oIn, font, okRect, 44, Color.black, FontStyle.Normal, TextAnchor.MiddleCenter, m.popupText);
            popup.confirmLabel.text = "Add";
            popup.confirmButton = oBtn;

            go.SetActive(false);
            return popup;
        }

        static CanvasGroup PopupHighlight(Transform parent, Rect r, Mats m)
        {
            var h = Shape("HoverHighlight", parent, r.x, r.y, r.width, r.height, new Color(1, 1, 1, 0.35f), r.height * 0.5f, m.popupShape);
            var g = h.gameObject.AddComponent<CanvasGroup>();
            g.alpha = 0f;
            return g;
        }

        static Text MakeText(string name, Transform parent, Font font, Rect r, int size, Color color, FontStyle style, TextAnchor anchor, Material mat)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = 5 };
            go.transform.SetParent(parent, false);
            Place((RectTransform)go.transform, r.x, r.y, r.width, r.height);
            var t = go.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = anchor;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            t.supportRichText = false;
            if (mat) t.material = mat;
            return t;
        }

        static void CreatePointers(Camera eye, System.Text.StringBuilder log)
        {
            if (eye == null) return;
            var rig = eye.transform.root;
            var rayMat = SaveMat("M_PointerRay", new Material(Shader.Find("Sprites/Default")));
            var dotMat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            dotMat.SetColor("_BaseColor", Color.white);
            dotMat = SaveMat("M_PointerReticle", dotMat);

            foreach (var (anchorName, hand) in new[] { ("RightControllerAnchor", ControllerRayPointer.Hand.Right), ("LeftControllerAnchor", ControllerRayPointer.Hand.Left) })
            {
                var anchor = rig.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == anchorName);
                if (anchor == null) { log.AppendLine(anchorName + " not found"); continue; }
                var go = new GameObject("RayPointer");
                go.transform.SetParent(anchor, false);

                var line = go.AddComponent<LineRenderer>();
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.widthCurve = new AnimationCurve(new Keyframe(0, 0.004f), new Keyframe(1, 0.0015f));
                line.sharedMaterial = rayMat;
                line.shadowCastingMode = ShadowCastingMode.Off;
                line.receiveShadows = false;
                line.numCapVertices = 2;

                var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                dot.name = "Reticle";
                UnityEngine.Object.DestroyImmediate(dot.GetComponent<Collider>());
                dot.transform.SetParent(go.transform, false);
                dot.transform.localScale = Vector3.one * 0.012f;
                var mr = dot.GetComponent<MeshRenderer>();
                mr.sharedMaterial = dotMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                dot.SetActive(false);

                var p = go.AddComponent<ControllerRayPointer>();
                p.hand = hand;
                p.line = line;
                p.reticle = dot.transform;
            }
        }

        // ------------------------------------------------------------------ scene objects

        static Canvas CreateCanvas(Transform parent, Camera eye, string name, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            go.transform.SetParent(parent, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = eye;
            canvas.vertexColorAlwaysGammaSpace = true;
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 |
                                              AdditionalCanvasShaderChannels.TexCoord2 |
                                              AdditionalCanvasShaderChannels.TexCoord3;
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = size;
            rt.localScale = Vector3.one * PxToMeters;
            rt.localPosition = Vector3.zero;
            return canvas;
        }

        static RectTransform Group(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = 5 };
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        // Figma frame rect (top-left origin, y down) -> RectTransform anchored to the parent's top-left.
        static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x + w * 0.5f, -(y + h * 0.5f));
        }

        static FigmaRect Shape(string name, Transform parent, float x, float y, float w, float h, Color c, float radius, Material mat)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = 5 };
            go.transform.SetParent(parent, false);
            Place((RectTransform)go.transform, x, y, w, h);
            var fr = go.AddComponent<FigmaRect>();
            fr.material = mat;
            fr.color = c;
            fr.radius = radius;
            fr.raycastTarget = false;
            return fr;
        }

        static FigmaRect DropShadow(string name, Transform parent, float x, float y, float w, float h, float radius, float alpha, Vector2 offset, float blur, Mats m)
        {
            var s = Shape(name, parent, x, y, w, h, new Color(0, 0, 0, alpha), radius, m.shape);
            s.offset = offset;
            s.blur = blur;
            s.knockoutShape = true;
            s.gammaAlphaFix = true;
            return s;
        }

        static FigmaRect GlyphImg(string name, Transform parent, Dictionary<string, Glyph> glyphs, string key, Color c, Mats m, bool plusDarker = false)
        {
            var g = glyphs[key];
            var fr = Shape(name, parent, g.rect.x, g.rect.y, g.rect.width, g.rect.height, c, 0, plusDarker ? m.plusDarker : m.shape);
            fr.texture = g.tex;
            return fr;
        }

        static Color Hex(string hex, float a = 1f)
        {
            ColorUtility.TryParseHtmlString(hex, out var c);
            c.a = a;
            return c;
        }

        static void BuildUI(Transform canvas, Dictionary<string, Glyph> gl, Mats m, System.Text.StringBuilder log, BackTraceUIController ctl)
        {
            Color white = Color.white;

            // --- Top bar (Group 1)
            var top = Group("TopBar", canvas);
            // Back button (also stops point tracking).
            var backRect = new Rect(1077, 226, 84, 84);
            var backIn = ButtonRoot("BackButton", top, backRect, out var backBtn);
            Shape("BackButton_Glass", backIn, 1077, 226, 84, 84, white, 42, m.glassBack);
            backBtn.highlight = Highlight(backIn, backRect, m);
            GlyphImg("BackButton_Chevron", backIn, gl, "ChevronLeft", white, m);

            Shape("LocationCard_Glass", top, 1246, 227, 500, 84, white, 42, m.glassCard);
            // Normal card content (place + who is live) / tracking title (Figma Frame 23), cross-faded.
            var cardNormal = Group("CardNormal", top);
            cardNormal.gameObject.AddComponent<CanvasGroup>();
            MakeText("LocationCard_Title", cardNormal, AssetDatabase.LoadAssetAtPath<Font>(FontPath),
                new Rect(1274, 239, 380, 33), 24, white, FontStyle.Normal, TextAnchor.MiddleLeft, null).text = "Minhou Hall, Fuzhou ›";
            GlyphImg("LocationCard_LiveWith", cardNormal, gl, "LiveWith", Hex("#C7C7CC"), m);
            Shape("LocationCard_UserPill", cardNormal, 1367, 276, 103, 25, Hex("#E8E8E8"), 12.5f, m.shape);
            Shape("LocationCard_UserAvatar", cardNormal, 1369, 278, 21, 21, Hex("#89DFFF"), 10.5f, m.shape);
            MakeText("LocationCard_UserInitials", cardNormal, AssetDatabase.LoadAssetAtPath<Font>(FontPath),
                new Rect(1369, 278, 21, 21), 10, white, FontStyle.Normal, TextAnchor.MiddleCenter, null).text = "RG";
            MakeText("LocationCard_UserName", cardNormal, AssetDatabase.LoadAssetAtPath<Font>(FontPath),
                new Rect(1395, 276, 74, 25), 15, Hex("#565656"), FontStyle.Normal, TextAnchor.MiddleLeft, null).text = "Renan";
            var cardTracking = (RectTransform)new GameObject("CardTracking", typeof(RectTransform)) { layer = 5 }.transform;
            cardTracking.SetParent(top, false);
            Place(cardTracking, 1262, 227, 406, 84); // between the card's left edge and the split button
            var ctg = cardTracking.gameObject.AddComponent<CanvasGroup>();
            ctg.alpha = 0f;
            var trackFont = AssetDatabase.LoadAssetAtPath<Font>(FontPath);
            var trackText = MakeText("Title", cardTracking, trackFont, new Rect(0, 0, 406, 84), 30, white, FontStyle.Normal, TextAnchor.MiddleCenter, null);
            trackText.text = "Tracking the Spot";
            Shape("LocationCard_SplitButton", top, 1676, 241, 56, 56, new Color(1, 1, 1, 0.3f), 28, m.shape);
            GlyphImg("LocationCard_SplitIcon", top, gl, "RectSplit", white, m);

            Shape("MoreButton_Glass", top, 1831, 227, 84, 84, white, 42, m.glassMore);
            GlyphImg("MoreButton_Ellipsis", top, gl, "Ellipsis", white, m);

            // --- Remote participants (Group 8)
            var remote = Group("RemoteParticipants", canvas);
            Shape("Panel_Glass", remote, 2587, 39, 360, 445, white, 40, m.glassPanel);
            Shape("Cell1_Glass", remote, 2602, 54, 330, 200, white, 25, m.glassCell);
            Shape("Cell2_Glass", remote, 2602, 269, 330, 200, white, 25, m.glassCell);
            Shape("Cell1_RemoteAvatar", remote, 2714, 101, 105, 105, Hex("#89DFFF"), 52.5f, m.shape);
            MakeText("Cell1_RemoteAvatarLabel", remote, AssetDatabase.LoadAssetAtPath<Font>(FontPath),
                new Rect(2714, 101, 105, 105), 50, white, FontStyle.Normal, TextAnchor.MiddleCenter, null).text = "RG";
            Shape("Cell1_NamePill", remote, 2818, 217, 103, 25, Hex("#E8E8E8"), 12.5f, m.shape);
            Shape("Cell1_NameAvatar", remote, 2820, 219, 21, 21, Hex("#89DFFF"), 10.5f, m.shape);
            MakeText("Cell1_NameInitials", remote, AssetDatabase.LoadAssetAtPath<Font>(FontPath),
                new Rect(2820, 219, 21, 21), 10, white, FontStyle.Normal, TextAnchor.MiddleCenter, null).text = "RG";
            MakeText("Cell1_Name", remote, AssetDatabase.LoadAssetAtPath<Font>(FontPath),
                new Rect(2846, 217, 74, 25), 15, Hex("#565656"), FontStyle.Normal, TextAnchor.MiddleLeft, null).text = "Renan";

            var ai = Shape("Cell2_AIAvatar", remote, 2714, 316, 105, 105, Hex("#89DFFF"), 52.5f, m.shape);
            ai.gradient = true;
            ai.gradientBottom = Hex("#AE41DD");
            GlyphImg("Cell2_AIAvatarLabel", remote, gl, "AI_Large", white, m);
            Shape("Cell2_NamePill", remote, 2818, 432, 103, 25, Hex("#E8E8E8"), 12.5f, m.shape);
            var aiSmall = Shape("Cell2_NameAvatar", remote, 2820, 434, 21, 21, Hex("#89DFFF"), 10.5f, m.shape);
            aiSmall.gradient = true;
            aiSmall.gradientBottom = Hex("#AE41DD");
            GlyphImg("Cell2_NameInitials", remote, gl, "AI_Small", white, m);
            GlyphImg("Cell2_Name", remote, gl, "AILona", Hex("#565656"), m);

            ctl.topBar = top.gameObject.AddComponent<CanvasGroup>();

            // --- Miniature panel (bottom-left). Mini = Figma "Frame 7", expanded = Figma "Frame 10".
            var mini = Group("MiniaturePanel", canvas);
            ctl.panelGlass = Shape("Panel_Glass", mini, 42, 1005, 714, 637, white, 60, m.glassPanel).rectTransform;
            ctl.panelMini = new Rect(42, 1005, 714, 637);
            ctl.panelBig = new Rect(41, 92, 2497, 1562);
            ctl.panelClosed = new Rect(42, 1406, 266, 236); // Frame 9 "Overview" card
            ctl.panelGlassRect = ctl.panelGlass.GetComponent<FigmaRect>();
            CreateInn(mini, m, log, ctl);

            // Expanded-only details (Frame 10): direction marker, "Current Position" tag, XYZ gizmo.
            var extra = Group("ExpandedOverlay", mini);
            ctl.expandedOverlay = extra.gameObject.AddComponent<CanvasGroup>();
            // The static Figma direction marker (DirectionMarker.png) is replaced by the live 3D user marker inside the
            // miniature (MiniatureUserTracker); the "Current Position" pill follows it.
            var pill = Shape("CurrentPosition_Pill", extra, 307, 1200, 233, 40, new Color(1, 1, 1, 0.61f), 20, m.shapeOverlay);
            var pillLabel = GlyphImg("CurrentPosition_Label", extra, gl, "CurrentPosition", Color.black, m);
            pillLabel.material = m.shapeOverlay;
            CreateUserTracker(mini, pill.rectTransform, pillLabel.rectTransform, log);
            var axes = Shape("AxesXYZ", extra, 43, 1222, 422, 422, white, 0, m.shapeOverlay);
            axes.texture = AssetDatabase.LoadAssetAtPath<Texture2D>(AxesPath);

            // Closed-only details (Frame 9): the "Overview" title of the small card.
            var closedExtra = Group("ClosedOverlay", mini);
            ctl.closedOverlay = closedExtra.gameObject.AddComponent<CanvasGroup>();
            GlyphImg("Overview_Label", closedExtra, gl, "OverviewLabel", Color.white, m).material = m.shapeOverlay;

            // Close button (collapses the expanded panel).
            var closeRect = new Rect(62, 1026, 96, 96);
            var closeIn = ButtonRoot("CloseButton", mini, closeRect, out var closeBtn);
            DropShadow("Shadow", closeIn, 62, 1026, 96, 96, 48, 0.12f, new Vector2(0, 16), 80, m);
            Shape("Glass", closeIn, 62, 1026, 96, 96, white, 48, m.glassIOSOnPanel);
            closeBtn.highlight = Highlight(closeIn, closeRect, m);
            GlyphImg("Icon", closeIn, gl, "XmarkMini", Hex("#1A1A1A"), m, true);
            ctl.panelCloseButton = closeBtn;
            ctl.closeRoot = (RectTransform)closeBtn.transform;
            ctl.closeMini = closeRect.center;
            ctl.closeBig = new Vector2(64 + 48, 103 + 48);
            ctl.closeGroup = closeIn.gameObject.AddComponent<CanvasGroup>();

            ctl.resizeButton = CreateResizeHandle(mini, gl, m);
            ctl.resizeRoot = (RectTransform)ctl.resizeButton.transform;
            ctl.resizeMini = new Vector2(722.39f + 53.335f * 0.5f, 983.39f + 53.335f * 0.5f);
            ctl.resizeBig = new Vector2(2503f + 53.335f * 0.5f, 53f + 53.335f * 0.5f);
            ctl.resizeClosed = new Vector2(281f + 53.335f * 0.5f, 1373f + 53.335f * 0.5f);

            // --- Message toolbar (bottom-right). Open = search field + close; collapsed = Frame 10 "button_chat".
            var bar = Group("MessageToolbar", canvas);
            var capsule = new Rect(2157, 1473, 572, 96);
            var circle = new Rect(2753, 1473, 96, 96);
            ctl.capsuleOpen = capsule;
            ctl.circle = circle;
            ctl.searchShadow = DropShadow("SearchField_Shadow", bar, 2157, 1473, 572, 96, 48, 0.12f, new Vector2(0, 16), 80, m);
            ctl.circleShadow = DropShadow("CircleButton_Shadow", bar, 2753, 1473, 96, 96, 48, 0.12f, new Vector2(0, 16), 80, m);

            // Search capsule + round button are one piece of glass so they can melt into each other.
            var blobRt = Group("ToolbarGlass", bar);
            var blob = blobRt.gameObject.AddComponent<GlassBlob>();
            blob.frameSize = new Vector2(FrameW, FrameH);
            blob.material = m.glassBlob;
            blob.raycastTarget = false;
            ctl.openTint = new Color(0.96f, 0.96f, 0.96f, 0.8f);   // = M_Glass_iOS MR tint
            ctl.closedTint = new Color(0.42f, 0.42f, 0.42f, 0.45f); // clear glass, like the top-bar round buttons
            blob.color = ctl.openTint;
            blob.SetShapes(capsule, 48, circle, 48, 0);
            ctl.toolbarGlass = blob;

            var content = Group("SearchContent", bar);
            ctl.searchContent = content.gameObject.AddComponent<CanvasGroup>();
            ctl.searchContentCenter = capsule.center;
            // Composer (Figma Frame 15): field + keyboard, "+" attach tray for wall points, send, message cards.
            var font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);
            var comp = bar.gameObject.AddComponent<MessageComposer>();
            comp.controller = ctl;
            comp.layer = bar;
            comp.font = font;
            comp.shapeMat = m.shape;
            comp.glassMat = m.glassBubble;
            comp.barRect = capsule;

            Rect ph = gl["MessageAll"].rect, mic = gl["Mic"].rect, plus = gl["Plus"].rect;
            var fieldRect = new Rect(ph.x - 6f, capsule.y, mic.x - 10f - (ph.x - 6f), capsule.height);
            var fIn = ButtonRoot("MessageField", content, fieldRect, out var fBtn);
            fBtn.hoverScale = 1f; fBtn.pressScale = 0.99f;
            fBtn.gameObject.AddComponent<RectMask2D>(); // long messages scroll inside the field
            var phImg = GlyphImg("Placeholder", fIn, gl, "MessageAll", Hex("#BFBFBF"), m, true);
            comp.placeholder = phImg.gameObject.AddComponent<CanvasGroup>();
            comp.fieldText = MakeText("Typed", fIn, font, new Rect(ph.x, capsule.y, fieldRect.xMax - ph.x - 4f, capsule.height), 34, Hex("#1A1A1A"), FontStyle.Normal, TextAnchor.MiddleLeft, null);
            comp.fieldButton = fBtn;
            GlyphImg("SearchField_Mic", content, gl, "Mic", Hex("#727272"), m, true);

            var plusRect = new Rect(plus.center.x - 32f, capsule.y + 16f, 64f, 64f);
            var pIn = ButtonRoot("AddButton", content, plusRect, out var pBtn);
            pBtn.hoverScale = 1.12f;
            pBtn.highlight = Highlight(pIn, plusRect, m);
            comp.plusIcon = GlyphImg("Icon", pIn, gl, "Plus", Hex("#383430"), m).transform;
            // Count of attached points (iOS-style badge on the "+").
            var badgeRt = (RectTransform)new GameObject("Badge", typeof(RectTransform)) { layer = 5 }.transform;
            badgeRt.SetParent(pIn, false);
            Place(badgeRt, plusRect.xMax - 20f, plusRect.y - 4f, 28f, 28f);
            comp.badgeGroup = badgeRt.gameObject.AddComponent<CanvasGroup>();
            comp.badgeGroup.alpha = 0f;
            Shape("Fill", badgeRt, 0, 0, 28, 28, Hex("#0088FF"), 14, m.shape);
            comp.badgeText = MakeText("Count", badgeRt, font, new Rect(0, 0, 28, 28), 18, white, FontStyle.Bold, TextAnchor.MiddleCenter, null);
            comp.plusButton = pBtn;

            var vRect = new Rect(2643, 1485, 72, 72);
            var vIn = ButtonRoot("SendButton", content, vRect, out var vBtn);
            Shape("VoiceButton_Fill", vIn, vRect.x, vRect.y, vRect.width, vRect.height, Hex("#0088FF"), 36, m.shape);
            comp.voiceIcon = GlyphImg("VoiceButton_Icon", vIn, gl, "Waveform", white, m).gameObject.AddComponent<CanvasGroup>();
            var arrow = MakeText("SendArrow", vIn, font, new Rect(vRect.x, vRect.y - 2f, vRect.width, vRect.height), 44, white, FontStyle.Bold, TextAnchor.MiddleCenter, null);
            arrow.text = "↑";
            comp.sendIcon = arrow.gameObject.AddComponent<CanvasGroup>();
            comp.sendIcon.alpha = 0f;
            comp.sendButton = vBtn;

            var btnIn = ButtonRoot("CircleButton", bar, circle, out var barBtn);
            barBtn.highlight = Highlight(btnIn, circle, m);
            var xIcon = GlyphImg("CloseIcon", btnIn, gl, "XmarkToolbar", Hex("#1A1A1A"), m, true);
            ctl.closeIcon = xIcon.gameObject.AddComponent<CanvasGroup>();
            var chat = GlyphImg("ChatIcon", btnIn, gl, "ChatBubble", Color.black, m);
            ctl.chatIcon = chat.gameObject.AddComponent<CanvasGroup>();
            ctl.chatIcon.alpha = 0f;
            ctl.toolbarButton = barBtn;
        }

        // Button root at a Figma rect (pivot centre, collider, RayButton) with an inner child spanning the
        // Figma frame so children keep using frame coordinates.
        // visionOS-style window bar: a pill centred under the window; grab it with the ray to move the window.
        static void CreateWindowBar(Transform canvas, Transform window, Mats m)
        {
            var size = new Vector2(220f, 20f);
            var hit = new Rect(FrameW * 0.5f - 230f, FrameH + 10f, 460f, 84f); // generous grab area
            var go = new GameObject("WindowBar", typeof(RectTransform)) { layer = 5 };
            var rt = (RectTransform)go.transform;
            rt.SetParent(canvas, false);
            Place(rt, hit.x, hit.y, hit.width, hit.height);
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(hit.width, hit.height, 30f);

            var pill = new GameObject("Pill", typeof(RectTransform)) { layer = 5 };
            var prt = (RectTransform)pill.transform;
            prt.SetParent(rt, false);
            prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(0.5f, 0.5f);
            prt.sizeDelta = size;
            var fr = pill.AddComponent<FigmaRect>();
            fr.material = m.shape;
            fr.color = new Color(1f, 1f, 1f, 0.45f);
            fr.radius = size.y * 0.5f;
            fr.raycastTarget = false;

            var bar = go.AddComponent<WindowGrabBar>();
            bar.window = window;
            bar.pill = fr;
            bar.pillSize = size;
        }

        static RectTransform ButtonRoot(string name, Transform parent, Rect r, out RayButton button)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = 5 };
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            Place(rt, r.x, r.y, r.width, r.height);
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(r.width + 16, r.height + 16, 30);
            button = go.AddComponent<RayButton>();

            var inner = (RectTransform)new GameObject("Figma", typeof(RectTransform)) { layer = 5 }.transform;
            inner.SetParent(rt, false);
            inner.anchorMin = inner.anchorMax = inner.pivot = new Vector2(0, 1);
            inner.sizeDelta = new Vector2(FrameW, FrameH);
            inner.anchoredPosition = new Vector2(-r.x, r.y);
            return inner;
        }

        // Soft white lift shown while the ray hovers a round button (visionOS-style hover highlight).
        static CanvasGroup Highlight(Transform parent, Rect r, Mats m)
        {
            var h = Shape("HoverHighlight", parent, r.x, r.y, r.width, r.height, new Color(1, 1, 1, 0.22f), r.height * 0.5f, m.shape);
            var g = h.gameObject.AddComponent<CanvasGroup>();
            g.alpha = 0f;
            return g;
        }

        static RayButton CreateResizeHandle(Transform parent, Dictionary<string, Glyph> gl, Mats m)
        {
            // Figma: 53.335 box at (722.39, 983.39); inner 52px vector rotated -91.49deg (CSS) with a 5px stroke pad.
            const float size = 62.0025f;
            var go = new GameObject("ResizeHandle", typeof(RectTransform)) { layer = 5 };
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            float cx = 722.39f + 53.335f * 0.5f, cy = 983.39f + 53.335f * 0.5f;
            Place(rt, cx - size * 0.5f, cy - size * 0.5f, size, size);
            rt.localRotation = Quaternion.Euler(0, 0, 91.49f);

            var g = gl["ResizeHandle"];
            var arc = Shape("Arc", rt, g.rect.x, g.rect.y, g.rect.width, g.rect.height, new Color(1, 1, 1, 0.7f), 0, m.shape);
            arc.texture = g.tex;

            // Generous hit area: the arc itself is a thin 5 px stroke.
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(110, 110, 30);
            var btn = go.AddComponent<RayButton>();
            btn.hoverScale = 1.15f;
            btn.pressScale = 0.9f;
            return btn;
        }

        static void CreateInn(Transform parent, Mats m, System.Text.StringBuilder log, BackTraceUIController ctl)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(InnPath);
            if (model == null) { log.AppendLine("Miniature model not found at " + InnPath); return; }

            // Holder on Figma "Overview 1": mini (122, 1052, 530) in Frame 7, expanded (523, 61, 1539) in Frame 10.
            var miniRect = new Rect(122, 1052, 530, 530);
            var bigRect = new Rect(523, 61, 1539, 1539);
            var holderGo = new GameObject("InnMiniature", typeof(RectTransform)) { layer = 0 };
            var holder = (RectTransform)holderGo.transform;
            holder.SetParent(parent, false);
            Place(holder, miniRect.x, miniRect.y, miniRect.width, miniRect.height);

            // Rotation rig: InnPivot (faces along the eye ray, at the model centre) / Tilt (X) / Spin (turntable Y) / Inn.
            // Tilt -35 (top towards the viewer) and yaw 35 match the Figma overview render; the eye-ray frame keeps the
            // off-axis model from looking skewed by perspective.
            var pivot = new GameObject("InnPivot").transform;
            pivot.SetParent(holder, false);
            var tiltT = new GameObject("Tilt").transform;
            tiltT.SetParent(pivot, false);
            var spinT = new GameObject("Spin").transform;
            spinT.SetParent(tiltT, false);
            var rot = holderGo.AddComponent<MiniatureRotator>();
            rot.tilt = tiltT;
            rot.spin = spinT;
            rot.pitch = 0f;   // no tilt: the hall stands upright, seen straight on
            rot.yaw = 0f;     // facade (-Z) square to the user, long axis level
            tiltT.localRotation = Quaternion.AngleAxis(rot.pitch, Vector3.right);
            spinT.localRotation = Quaternion.AngleAxis(rot.yaw, Vector3.up);

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
            inst.name = "MinhouHall";
            inst.transform.SetParent(spinT, false);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = model.transform.localRotation; // importer axis correction
            inst.transform.localScale = Vector3.one;

            // Materials: URP Lit copies drawn just before the UI (queue 2900) so they are not part of the glass backdrop.
            EnsureFolder(MatDir + "/Miniature");
            var cache = new Dictionary<Material, Material>();
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var src = mats[i];
                    if (src == null) continue;
                    if (!cache.TryGetValue(src, out var dst))
                    {
                        dst = UrpCopy(src);
                        cache[src] = dst;
                    }
                    mats[i] = dst;
                }
                r.sharedMaterials = mats;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
            }

            // Centre the model on the rig origin so scaling / spinning happen about its middle.
            Bounds b0 = WorldBounds(inst);
            inst.transform.position += spinT.position - b0.center;

            Vector3 eye = parent.GetComponentInParent<Canvas>().transform.parent.TransformPoint(0, 0, -ViewDistance);
            FitPivot(holder, pivot, inst, bigRect, eye, true, out ctl.pivotBigPos, out ctl.pivotBigScale);
            var closedRect = new Rect(87, 1454, 176, 176); // Frame 9 "Overview 1"
            FitPivot(holder, pivot, inst, closedRect, eye, true, out ctl.pivotClosedPos, out ctl.pivotClosedScale);
            ctl.innClosed = closedRect;
            FitPivot(holder, pivot, inst, miniRect, eye, true, out ctl.pivotMiniPos, out ctl.pivotMiniScale);
            Bounds big = default;
            {
                // Report how far the expanded model reaches towards the viewer.
                Place(holder, bigRect.x, bigRect.y, bigRect.width, bigRect.height);
                pivot.localPosition = ctl.pivotBigPos;
                pivot.localScale = Vector3.one * ctl.pivotBigScale;
                pivot.localRotation = Quaternion.identity; // panel-aligned: long axis stays level on screen
                big = WorldBounds(inst);
                Place(holder, miniRect.x, miniRect.y, miniRect.width, miniRect.height);
                pivot.localPosition = ctl.pivotMiniPos;
                pivot.localScale = Vector3.one * ctl.pivotMiniScale;
                pivot.localRotation = Quaternion.identity; // panel-aligned: long axis stays level on screen
            }

            // MiniatureRotator attaches mesh hit surfaces at runtime, including in older scenes.

            ctl.innHolder = holder;
            ctl.innMini = miniRect;
            ctl.innBig = bigRect;
            ctl.innPivot = pivot;
            log.AppendLine($"Inn pivot scale mini {ctl.pivotMiniScale:F3} / expanded {ctl.pivotBigScale:F3}; expanded model nearest point {big.min.z - eye.z:F2} m from the eye, {cache.Count} URP material copies");
        }

        // Scales the model to 92% of the Figma box and centres it exactly on the box, with its depth centre on the
        // panel plane (no eye-point perspective tricks: the window is world-locked and seen in stereo from anywhere,
        // so this is the only placement that looks centred from every angle). Returns the holder-local pose.
        static void FitPivot(RectTransform holder, Transform pivot, GameObject inst, Rect box, Vector3 eye, bool centerOnPlane, out Vector3 pos, out float scale)
        {
            Place(holder, box.x, box.y, box.width, box.height);
            pivot.localPosition = Vector3.zero;
            pivot.localScale = Vector3.one;
            pivot.localRotation = Quaternion.identity; // panel-aligned: long axis stays level on screen
            float canvasScale = holder.lossyScale.x;
            float want = box.width * 0.92f;

            Bounds b = WorldBounds(inst);
            float sizePx = Mathf.Max(b.size.x, b.size.y) / canvasScale;
            pivot.localScale = Vector3.one * (sizePx > 0 ? want / sizePx : 1f);
            Vector3 target = holder.position;
            b = WorldBounds(inst);
            pivot.position += new Vector3(target.x - b.center.x, target.y - b.center.y,
                centerOnPlane ? target.z - b.center.z : (target.z - 0.01f) - b.max.z);
            pos = pivot.localPosition;
            scale = pivot.localScale.x;
        }

        static Bounds WorldBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        // Live user marker in the miniature: starts in front of the -Z long side (entrance hall), looking at it; real walking maps 1:1 onto the hall (real 32 x 18 m vs the model footprint).
        static void CreateUserTracker(Transform mini, RectTransform pill, RectTransform label, System.Text.StringBuilder log)
        {
            var hall = mini.Find("InnMiniature/InnPivot/Tilt/Spin/MinhouHall");
            if (hall == null) { log.AppendLine("User tracker: MinhouHall not found"); return; }
            var tr = mini.gameObject.AddComponent<MiniatureUserTracker>();
            tr.model = hall;

            // Model footprint from its meshes, in the model's own frame.
            var mf = hall.GetComponentInChildren<MeshFilter>();
            if (mf && mf.sharedMesh)
            {
                var b = mf.sharedMesh.bounds;
                tr.modelSize = new Vector2(b.size.x, b.size.z);
            }
            tr.realSize = new Vector2(32f, 18f);
            // Long side facing the user at the default yaw (-Z, open entrance hall): platform edge z ~-6.1, eaves
            // ~-7.3 -> stand at z = -8.5 on the centre line, looking at the entrance (+Z).
            tr.startPoint = new Vector3(0f, 0f, -8.5f);
            tr.startYaw = 0f;

            var shader = Shader.Find("CoForma/MiniMarker");
            var head = new Material(shader);
            head.SetColor("_Color", new Color(0.96f, 0.97f, 1f, 1f));
            head.SetColor("_RimColor", new Color(0.62f, 0.82f, 1f, 0.8f));
            head.SetFloat("_Shade", 0.45f);
            head.SetFloat("_HiddenAlpha", 0.4f);
            head.renderQueue = 3004; // after the cone, so the pearl sits on top of it
            tr.headMaterial = SaveMat("Miniature/M_Mini_UserHead", head);
            var cone = new Material(shader);
            cone.SetColor("_Color", new Color(0.45f, 0.72f, 0.98f, 0.5f));
            cone.SetColor("_RimColor", new Color(0.85f, 0.94f, 1f, 0.85f));
            cone.SetFloat("_Shade", 0.3f);
            cone.SetFloat("_HiddenAlpha", 0.25f);
            cone.renderQueue = 3003; // after the model (3001, writes depth) so the hidden pass can fade behind walls
            tr.coneMaterial = SaveMat("Miniature/M_Mini_UserCone", cone);

            tr.labelPill = pill;
            tr.labelText = label;
            log.AppendLine($"User tracker: model footprint {tr.modelSize.x:F2} x {tr.modelSize.y:F2}, real 32 x 18 m, start {tr.startPoint} yaw {tr.startYaw}");
        }

        // ------------------------------------------------------------------ developer menu / roles

        // Developer tools menu: point-dialog glass (queue 3100, over the miniature), title, close button and a row
        // template that DevMenu clones for every registered entry (DevMenu.AddButton / AddToggle / AddChoice).
        static DevMenu CreateDevMenu(Camera eye, Mats m, System.Text.StringBuilder log)
        {
            var font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);
            const float W = 760f, H = 900f, dist = 1.0f;
            var go = new GameObject("DevMenu");
            var menu = go.AddComponent<DevMenu>();
            menu.distance = dist;

            var canvas = CreateCanvas(go.transform, eye, "Canvas_DevMenu", new Vector2(W, H));
            canvas.transform.localScale = Vector3.one * (PxToMeters * dist / ViewDistance);
            canvas.gameObject.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 3;
            menu.canvas = canvas;
            menu.group = canvas.gameObject.AddComponent<CanvasGroup>();
            var content = Group("Content", canvas.transform);
            menu.scaleRoot = content;
            Color white = Color.white;

            menu.glass = Shape("Glass", content, 0, 0, W, 636, white, 55, m.popupGlass).rectTransform;
            MakeText("Title", content, font, new Rect(44, 38, 540, 72), 52, white, FontStyle.Bold, TextAnchor.MiddleLeft, m.popupText).text = "开发者工具";
            MakeText("Subtitle", content, font, new Rect(44, 104, 600, 40), 28, Hex("#E9E9E9"), FontStyle.Bold, TextAnchor.MiddleLeft, m.popupText).text = "Developer Tools  ·  左手柄 ≡ 开 / 关";

            // Close: round #D9D9D9 button with a black x.
            var closeRect = new Rect(W - 44 - 84, 40, 84, 84);
            var cIn = ButtonRoot("CloseButton", content, closeRect, out var cBtn);
            Shape("Disc", cIn, closeRect.x, closeRect.y, closeRect.width, closeRect.height, Hex("#D9D9D9"), 42, m.popupShape);
            cBtn.highlight = PopupHighlight(cIn, closeRect, m);
            MakeText("Icon", cIn, font, new Rect(closeRect.x, closeRect.y - 2, closeRect.width, closeRect.height), 52, Color.black, FontStyle.Normal, TextAnchor.MiddleCenter, m.popupText).text = "×";
            menu.closeButton = cBtn;

            // Row template (label left, value right), stacked by DevMenu every rowPitch px from firstRowY.
            var rowRect = new Rect(34, 170, W - 68, 96);
            var rIn = ButtonRoot("RowTemplate", content, rowRect, out var rBtn);
            rBtn.hoverScale = 1.02f; rBtn.pressScale = 0.97f;
            Shape("Box", rIn, rowRect.x, rowRect.y, rowRect.width, rowRect.height, new Color(1, 1, 1, 0.2f), 30, m.popupShape);
            var stroke = Shape("Stroke", rIn, rowRect.x, rowRect.y, rowRect.width, rowRect.height, new Color(1, 1, 1, 0.4f), 30, m.popupShape);
            stroke.mode = FigmaRect.ShapeMode.OuterStroke; stroke.strokeWidth = 2;
            var hl = Shape("HoverHighlight", rIn, rowRect.x, rowRect.y, rowRect.width, rowRect.height, new Color(1, 1, 1, 0.3f), 30, m.popupShape);
            rBtn.highlight = hl.gameObject.AddComponent<CanvasGroup>();
            rBtn.highlight.alpha = 0f;
            MakeText("Label", rIn, font, new Rect(rowRect.x + 36, rowRect.y, rowRect.width * 0.62f, rowRect.height), 38, white, FontStyle.Normal, TextAnchor.MiddleLeft, m.popupText);
            MakeText("Value", rIn, font, new Rect(rowRect.x + rowRect.width * 0.5f, rowRect.y, rowRect.width * 0.5f - 36, rowRect.height), 34, Hex("#E2E2E2"), FontStyle.Bold, TextAnchor.MiddleRight, m.popupText);
            menu.rowTemplate = rBtn;
            menu.firstRowY = 170f;
            menu.rowPitch = 112f;

            var empty = MakeText("Empty", content, font, new Rect(44, 170, W - 88, 96), 34, Hex("#E9E9E9"), FontStyle.Normal, TextAnchor.MiddleLeft, m.popupText);
            empty.text = "暂无调试项（DevMenu.AddButton 添加）";
            menu.emptyLabel = empty;

            canvas.gameObject.SetActive(false); // DevMenu shows it on the menu button
            log.AppendLine("Dev menu created (left menu button / M)");
            return menu;
        }

        // Session roles: on-site (passthrough) vs remote (1:1 hall, stick locomotion), switched from the dev menu.
        static void CreateSession(Camera eye, Transform uiRoot, System.Text.StringBuilder log)
        {
            var go = new GameObject("Session");
            var mgr = go.AddComponent<SessionRoleManager>();
            var room = go.AddComponent<CollaborationRoom>();
            const string avatarPrefabs = "Assets/CoForma/Avatar/Prefabs/";
            room.headPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(avatarPrefabs + "Quest3S.prefab");
            room.leftHandPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(avatarPrefabs + "ControllerHand_L.prefab");
            room.rightHandPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(avatarPrefabs + "ControllerHand_R.prefab");
            mgr.eye = eye;
            mgr.rig = eye ? eye.transform.root : null;
            if (mgr.rig)
            {
                mgr.passthrough = mgr.rig.GetComponentInChildren<OVRPassthroughLayer>(true);
                var loco = mgr.rig.gameObject.AddComponent<RemoteLocomotion>();
                loco.rig = mgr.rig;
                loco.head = eye.transform;
                loco.turnMode = RemoteLocomotion.TurnMode.Smooth; // continuous, eased game-style turning
                loco.enabled = false;
                mgr.locomotion = loco;
            }
            mgr.tracker = UnityEngine.Object.FindAnyObjectByType<MiniatureUserTracker>(FindObjectsInactive.Include);
            mgr.uiRoots = new[] { uiRoot };
            mgr.wallPoints = UnityEngine.Object.FindAnyObjectByType<WallPointManager>(FindObjectsInactive.Include);

            // Remote world: the hall at 1:1 (normal opaque queue, unlike the miniature copies at 3001) on a ground disc.
            var world = new GameObject("RemoteWorld");
            world.transform.SetParent(go.transform, false);
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(InnPath);
            if (model)
            {
                EnsureFolder(MatDir + "/World");
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
                inst.name = "MinhouHall_1to1";
                inst.transform.SetParent(world.transform, false);
                inst.transform.localRotation = model.transform.localRotation;
                var cache = new Dictionary<Material, Material>();
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] == null) continue;
                        if (!cache.TryGetValue(mats[i], out var dst))
                        {
                            dst = UrpCopy(mats[i], 2000, "World/M_World_");
                            cache[mats[i]] = dst;
                        }
                        mats[i] = dst;
                    }
                    r.sharedMaterials = mats;
                    // Remote wall points stick to the model's surfaces (WallPointManager raycasts these).
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf && mf.sharedMesh && !r.GetComponent<Collider>())
                        r.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                }
                mgr.worldModel = inst.transform;
            }
            else log.AppendLine("Remote world: model missing at " + InnPath);

            EnsureFolder(MatDir + "/World");
            var ground = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ground.name = "Ground";
            UnityEngine.Object.DestroyImmediate(ground.GetComponent<Collider>());
            ground.transform.SetParent(world.transform, false);
            ground.transform.localScale = new Vector3(240f, 0.01f, 240f);
            ground.transform.localPosition = new Vector3(0f, -0.02f, 0f);
            var gm = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            gm.SetColor("_BaseColor", new Color(0.56f, 0.58f, 0.52f));
            gm.SetFloat("_Smoothness", 0.05f);
            ground.GetComponent<MeshRenderer>().sharedMaterial = SaveMat("World/M_World_Ground", gm);
            mgr.remoteWorld = world;
            world.SetActive(false);
            log.AppendLine("Session roles: on-site / remote (1:1 hall, left stick move, right stick look)");
        }

        static Material UrpCopy(Material src) => UrpCopy(src, 3001, "Miniature/M_Mini_");

        static Material UrpCopy(Material src, int queue, string prefix)
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            Texture tex = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : src.HasProperty("_MainTex") ? src.GetTexture("_MainTex") : null;
            Color col = src.HasProperty("_BaseColor") ? src.GetColor("_BaseColor") : src.HasProperty("_Color") ? src.GetColor("_Color") : Color.white;
            if (tex) mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", col);
            mat.SetFloat("_Smoothness", 0.2f);
            // Drawn after the (transparent, depth-less) UI so the glass panel never tints the model, even where the
            // expanded model passes through the panel plane; annotations above it use queue 3002 (M_FigmaShape_Overlay).
            // Note: URP 17 Lit re-validates opaque materials to 2000 + _QueueOffset, so at runtime this queue does
            // not hold for Lit copies (the miniature draws at 2000).
            mat.renderQueue = queue;
            return SaveMat(prefix + Sanitize(src.name), mat);
        }

        static void CreatePreviewCamera(Transform root)
        {
            var go = new GameObject("FigmaPreviewCamera (EditorOnly)") { tag = "EditorOnly" };
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(0, 0, -ViewDistance);
            var cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.fieldOfView = 2f * Mathf.Atan(FrameH * PxToMeters * 0.5f / ViewDistance) * Mathf.Rad2Deg;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 50f;
            // Transparent clear like the MR eye camera, so captures carry the alpha the compositor blends with passthrough.
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0, 0, 0, 0);
            cam.allowHDR = false;
            cam.allowMSAA = false;
        }

        // ------------------------------------------------------------------ utils

        /// <summary>
        /// Puts the scene first (= the one the player starts with) and enabled in the build list.
        /// Other scenes stay in the list but are disabled, so Build And Run launches this UI on the headset.
        /// </summary>
        [MenuItem("CoForma/MR UI/Use BackTrace Scene For Build")]
        static void EnsureFirstBuildSceneMenu()
        {
            var log = new System.Text.StringBuilder();
            EnsureFirstBuildScene(ScenePath, log);
            Debug.Log("[BackTraceUIBuilder] " + log);
        }

        static void EnsureFirstBuildScene(string path, System.Text.StringBuilder log)
        {
            var list = EditorBuildSettings.scenes.Where(s => s.path != path)
                .Select(s => new EditorBuildSettingsScene(s.path, false)).ToList();
            list.Insert(0, new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = list.ToArray();
            log.AppendLine("Build scene list: " + path + " first and enabled (" + (list.Count - 1) + " other scene(s) disabled)");
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static string Sanitize(string s) => string.Concat(s.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_'));

        static float[] ParseFloats(string s) =>
            s.Split(new[] { ' ', ',', '(', ')' }, StringSplitOptions.RemoveEmptyEntries)
             .Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();

        static string F(float v) => v.ToString(CultureInfo.InvariantCulture);
    }
}
