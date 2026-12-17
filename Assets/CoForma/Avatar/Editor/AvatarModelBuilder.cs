// Builds the static avatar model prefabs used by CoForma:
//   Hand_L / Hand_R                     - Meta Quest system hand (OpenXR hand mesh + OculusHand outline shader)
//   ControllerHand_L / ControllerHand_R - the same hand posed around a Meta Quest Touch Plus (Quest 3 / 3S) controller
//   Head                                - featureless head silhouette rendered with the same hand shader
// Menu: CoForma/Avatar/Rebuild Avatar Models
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace CoForma.Avatar.EditorTools
{
    public static class AvatarModelBuilder
    {
        public const string Root = "Assets/CoForma/Avatar";
        const string HandMeshDir = "Packages/com.meta.xr.sdk.interaction/Runtime/Meshes/";
        const string ControllerDir = "Packages/com.meta.xr.sdk.core/Meshes/MetaQuestTouchPlus/";
        const string SourceHandMat = "Packages/com.meta.xr.sdk.interaction/Runtime/Materials/OculusHand.mat";

        // ---------- Controller grip pose ----------
        // Authored for the LEFT hand in the Touch Plus controller's local frame (+Z forward, +Y up).
        // Values were fitted numerically: middle/ring/little wrap the handle, palm on the back of the
        // handle, thumb pad on the thumbstick, index finger toward the trigger, no hand/controller overlap.
        // The right hand uses the mirror image across the controller's YZ plane.
        public static Vector3 GripHandPosition = new Vector3(0.02922f, -0.00657f, -0.09793f);
        public static Quaternion GripHandRotation = new Quaternion(-0.200651f, -0.294006f, 0.453593f, 0.817039f);

        // Per-bone euler offsets applied on top of the bind pose (local space, degrees).
        public static readonly Dictionary<string, Vector3> GripBoneOffsets = new Dictionary<string, Vector3>
        {
            { "MiddleProximal",     new Vector3(46.6f, 0f, 0f) },
            { "MiddleIntermediate", new Vector3(53.5f, 0f, 0f) },
            { "MiddleDistal",       new Vector3(34.8f, 0f, 0f) },
            { "RingProximal",       new Vector3(51.8f, 0f, 0f) },
            { "RingIntermediate",   new Vector3(51.5f, 0f, 0f) },
            { "RingDistal",         new Vector3(33.4f, 0f, 0f) },
            { "LittleProximal",     new Vector3(55.4f, 0f, 0f) },
            { "LittleIntermediate", new Vector3(44.1f, 0f, 0f) },
            { "LittleDistal",       new Vector3(28.7f, 0f, 0f) },
            { "IndexProximal",      new Vector3(34.0f, 14.3f, 0f) },
            { "IndexIntermediate",  new Vector3(54.0f, 0f, 0f) },
            { "IndexDistal",        new Vector3(37.8f, 0f, 0f) },
            { "ThumbMetacarpal",    new Vector3(10.2f, -10.6f, 0f) },
            { "ThumbProximal",      new Vector3(14.8f, -23.6f, 0f) },
            { "ThumbDistal",        new Vector3(51.1f, 0f, 0f) },
        };

        [MenuItem("CoForma/Avatar/Rebuild Avatar Models")]
        public static void RebuildAll()
        {
            EnsureFolders();
            var handMat = EnsureMaterial("M_AvatarHand", keepGlowMask: true);
            var headMat = EnsureMaterial("M_AvatarHead", keepGlowMask: false);
            BuildHand(true, handMat);
            BuildHand(false, handMat);
            BuildControllerHand(true, handMat);
            BuildControllerHand(false, handMat);
            BuildHead(headMat);
            QuestHeadsetBuilder.Build();
            AssetDatabase.SaveAssets();
            Debug.Log("[CoForma] Avatar models rebuilt under " + Root + "/Prefabs");
        }

        // ------------------------------------------------------------------ helpers
        static void EnsureFolders()
        {
            foreach (var f in new[] { "Assets/CoForma", Root, Root + "/Materials", Root + "/Meshes", Root + "/Prefabs" })
            {
                if (AssetDatabase.IsValidFolder(f)) continue;
                int i = f.LastIndexOf('/');
                AssetDatabase.CreateFolder(f.Substring(0, i), f.Substring(i + 1));
            }
        }

        public static Material EnsureMaterial(string name, bool keepGlowMask)
        {
            string path = Root + "/Materials/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            mat = new Material(AssetDatabase.LoadAssetAtPath<Material>(SourceHandMat)) { name = name };
            if (!keepGlowMask) mat.SetTexture("_FingerGlowMask", null); // no wrist fade on non-hand meshes
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        static GameObject InstantiateHand(bool left, Material mat)
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(HandMeshDir + (left ? "OpenXRLeftHand.fbx" : "OpenXRRightHand.fbx"));
            var go = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            // The FBX is authored in centimetres: its two children carry a x100 scale while bone offsets are in metres.
            foreach (Transform c in go.transform) c.localScale = Vector3.one;
            foreach (var r in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                r.sharedMaterial = mat;
                r.updateWhenOffscreen = true;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            return go;
        }

        static Transform Bone(GameObject hand, string name) =>
            hand.GetComponentsInChildren<Transform>(true).First(t => t.name == name);

        static void SavePrefab(GameObject go, string name)
        {
            go.name = name;
            PrefabUtility.SaveAsPrefabAsset(go, Root + "/Prefabs/" + name + ".prefab");
            Object.DestroyImmediate(go);
        }

        // ------------------------------------------------------------------ open hands
        public static void BuildHand(bool left, Material mat)
        {
            var go = InstantiateHand(left, mat);
            SavePrefab(go, left ? "Hand_L" : "Hand_R");
        }

        // ------------------------------------------------------------------ controller hands
        public static GameObject CreateControllerHand(bool left, Material mat)
        {
            var root = new GameObject(left ? "ControllerHand_L" : "ControllerHand_R");

            var ctrlFbx = AssetDatabase.LoadAssetAtPath<GameObject>(ControllerDir + (left ? "MetaQuestTouchPlus_Left.fbx" : "MetaQuestTouchPlus_Right.fbx"));
            var ctrl = (GameObject)PrefabUtility.InstantiatePrefab(ctrlFbx);
            PrefabUtility.UnpackPrefabInstance(ctrl, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            ctrl.name = "Controller";
            ctrl.transform.SetParent(root.transform, false);
            foreach (var r in ctrl.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name.Contains("batteryIndicator")) r.enabled = false;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            var hand = InstantiateHand(left, mat);
            hand.name = "Hand";
            hand.transform.SetParent(root.transform, false);
            PoseGrip(hand, left);
            PlaceHandOnHandle(hand, left);
            return root;
        }

        public static void BuildControllerHand(bool left, Material mat)
        {
            var go = CreateControllerHand(left, mat);
            SavePrefab(go, go.name);
        }

        static void PoseGrip(GameObject hand, bool left)
        {
            foreach (var kv in GripBoneOffsets)
                Rotate(Bone(hand, "XRHand_" + kv.Key), kv.Value, left);
        }

        // Offsets are authored for the left hand; the right hand is its mirror across X,
        // which keeps the X rotation and negates Y/Z rotations.
        static void Rotate(Transform t, Vector3 euler, bool left)
        {
            if (!left) euler = new Vector3(euler.x, -euler.y, -euler.z);
            t.localRotation = t.localRotation * Quaternion.Euler(euler);
        }

        static void PlaceHandOnHandle(GameObject hand, bool left)
        {
            Vector3 pos = GripHandPosition;
            Quaternion rot = GripHandRotation;
            if (!left)
            {
                // Mirror across the controller's YZ plane.
                pos = new Vector3(-pos.x, pos.y, pos.z);
                rot = new Quaternion(rot.x, -rot.y, -rot.z, rot.w);
            }
            hand.transform.localPosition = pos;
            hand.transform.localRotation = rot;
        }

        // ------------------------------------------------------------------ head
        public static void BuildHead(Material mat)
        {
            var mesh = HeadMeshGenerator.Generate();
            string meshPath = Root + "/Meshes/HeadSilhouette.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (existing != null)
            {
                // Overwrite in place (keeps the asset GUID so prefab references survive). CopySerialized is not
                // safe here: it can leave the old vertex count behind when the resolution changes.
                existing.Clear();
                existing.indexFormat = mesh.indexFormat;
                existing.vertices = mesh.vertices;
                existing.normals = mesh.normals;
                existing.uv = mesh.uv;
                existing.triangles = mesh.triangles;
                existing.boneWeights = mesh.boneWeights;
                existing.bindposes = mesh.bindposes;
                existing.RecalculateBounds();
                EditorUtility.SetDirty(existing);
                mesh = existing;
            }
            else AssetDatabase.CreateAsset(mesh, meshPath);

            var mask = HeadMeshGenerator.GenerateFadeMask();
            string maskPath = Root + "/Materials/T_HeadNeckFade.asset";
            var existingMask = AssetDatabase.LoadAssetAtPath<Texture2D>(maskPath);
            if (existingMask != null) { EditorUtility.CopySerialized(mask, existingMask); mask = existingMask; }
            else AssetDatabase.CreateAsset(mask, maskPath);
            mat.SetTexture("_FingerGlowMask", mask);
            mat.SetFloat("_WristFade", 0f);
            // Same palette as the hands, slightly wider fresnel range so the facial forms read from the front.
            mat.SetFloat("_FresnelPower", 0.9f);
            mat.SetColor("_ColorTop", new Color(0.27f, 0.28f, 0.29f, 1f));
            EditorUtility.SetDirty(mat);

            var go = new GameObject("Head");
            var model = new GameObject("HeadMesh");
            model.transform.SetParent(go.transform, false);
            // Rendered through a single-bone SkinnedMeshRenderer on purpose: with a plain MeshRenderer the
            // OculusHand shader's last pass (URP outline, Cull Front) ends up covering the fill in URP, so the
            // head turns flat outline-grey. The skinned path renders exactly like the system hands.
            var smr = model.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.bones = new[] { model.transform };
            smr.rootBone = model.transform;
            smr.sharedMaterial = mat;
            smr.updateWhenOffscreen = true;
            smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            smr.receiveShadows = false;
            SavePrefab(go, "Head");
        }
    }
}
