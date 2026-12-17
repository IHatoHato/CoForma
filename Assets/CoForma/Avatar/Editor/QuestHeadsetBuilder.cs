using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using static UnityEngine.Mathf;

namespace CoForma.Avatar.EditorTools
{
    // Original approximation in millimetres. Origin is the tracked center eye, forward is +Z.
    public sealed class QuestHeadsetBuilder
    {
        const string Root = AvatarModelBuilder.Root;
        readonly List<Vector3> points = new();
        readonly List<Color> colors = new();
        readonly List<int> indices = new();
        static readonly Color White = new Color32(244,245,248,255);
        static readonly Color Band = new Color32(197,202,211,255);
        static readonly Color Foam = new Color32(46,49,58,255);
        static readonly Color Black = new Color32(14,17,24,255);
        static readonly Color Glass = new Color32(42,60,88,255);

        [MenuItem("CoForma/Avatar/Rebuild Quest 3S")]
        public static void Build()
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(Root + "/Meshes/Quest3S.asset");
            if (!mesh) mesh = new Mesh { name = "Quest3S" };
            var builder = new QuestHeadsetBuilder();
            builder.Model();
            mesh.Clear();
            mesh.SetVertices(builder.points);
            mesh.SetColors(builder.colors);
            mesh.SetTriangles(builder.indices, 0);
            mesh.RecalculateNormals();
            if (!AssetDatabase.Contains(mesh)) AssetDatabase.CreateAsset(mesh, Root + "/Meshes/Quest3S.asset");
            EditorUtility.SetDirty(mesh);

            var mat = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Materials/Quest3S.mat");
            if (!mat)
            {
                mat = new Material(AssetDatabase.LoadAssetAtPath<Shader>(Root + "/Materials/Quest3S.shader"));
                AssetDatabase.CreateAsset(mat, Root + "/Materials/Quest3S.mat");
            }
            var go = new GameObject("Quest3S");
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            PrefabUtility.SaveAsPrefabAsset(go, Root + "/Prefabs/Quest3S.prefab");
            Object.DestroyImmediate(go);
            AssetDatabase.SaveAssets();
            Debug.Log($"Quest3S: {mesh.vertexCount} vertices, {builder.indices.Count / 3} triangles");
        }

        void Vertex(Vector3 p, Color color)
        {
            points.Add(p * .001f);
            colors.Add(QualitySettings.activeColorSpace == ColorSpace.Linear ? color.linear : color);
        }

        void Join(int start, int count)
        {
            for (int i = 0; i < count; i++)
            {
                int a = start + i, b = start + (i + 1) % count;
                indices.AddRange(new[] { a,b,b+count, a,b+count,a+count });
            }
        }

        static float Curve(float x, float power) => Sign(x) * Pow(Abs(x), power);

        // Bevelled superellipse sections from back to front, with separate flat end normals.
        void Solid(Vector3 center, float w, float h, float depth, float bevel, Color color,
                   float power = .5f, int count = 32, float yaw = 0)
        {
            var rotation = Quaternion.Euler(0,yaw,0);
            void Ring(float inset, float z)
            {
                for (int i = 0; i < count; i++)
                {
                    float t = 2 * PI * i / count;
                    Vertex(center + rotation * new Vector3((w-inset)*Curve(Cos(t),power),
                        (h-inset)*Curve(Sin(t),power),z),color);
                }
            }
            int start = points.Count;
            Ring(bevel,-depth);
            Ring(0,-depth+bevel);
            Ring(0,depth-bevel);
            Ring(bevel,depth);
            for (int i = 0; i < 3; i++) Join(start+i*count,count);
            foreach (int side in new[] {-1,1})
            {
                int c = points.Count;
                Vertex(center + rotation * Vector3.forward * (side*depth),color);
                Ring(bevel,side*depth);
                for (int i = 0; i < count; i++)
                    indices.AddRange(new[] { c,c+1+i,c+1+(i+side+count)%count });
            }
        }

        // Sweep a fabric band along a planar path. Width axis is perpendicular to the path.
        void Strap(Vector3 width, params Vector3[] path)
        {
            for (int i = 0; i < path.Length; i++)
            {
                Vector3 tangent = path[Min(i+1,path.Length-1)] - path[Max(i-1,0)];
                Vector3 edge = Vector3.Cross(tangent,width).normalized * 2;
                int start = points.Count;
                Vertex(path[i]-width-edge,Band);
                Vertex(path[i]+width-edge,Band);
                Vertex(path[i]+width+edge,Band);
                Vertex(path[i]-width+edge,Band);
                if (i > 0) Join(start-4,4);
            }
        }

        void Model()
        {
            Solid(new(0,0,4),88,45,15,7,Foam);
            Solid(new(0,0,18),91,47,6,3,Black);
            Solid(new(0,0,45),94,49,25,7,White);
            Solid(new(0,0,67),91,46,3,2,Band);
            Solid(new(0,0,70),90,45,3,2,White);
            Solid(new(0,24,73),1.6f,1.6f,.6f,.3f,Black,1,12);
            foreach (int s in new[] {-1,1})
            {
                Solid(new(s*90,7,-8),50,15,5,4,White,.55f,24,90);
                Solid(new(s*95,7,19),11,11,1,.6f,Band,1,20,90);
                Solid(new(s*95.8f,7,19),10,10,.8f,.5f,White,1,20,90);
                Solid(new(s*96,7,-26),9,2,.6f,.3f,Foam,.6f,12,90);
                Solid(new(s*32,0,-11),26,26,4,2,Black,1);
                Solid(new(s*32,0,-15),22,22,2,1,Glass,1);
                Solid(new(s*32,0,-17),17,17,1,.5f,Black,1);
                Sensor(s*67,12,8);
                Sensor(s*67,-10,8);
                Sensor(s*48,1,7);
                Solid(new(s*93,-18,57),7,5,2,1,Black,1,16,s*82);
            }
            var belt = new List<Vector3> { new(-89,7,-41), new(-87,4,-85) };
            for (int i=0; i<=20; i++)
            {
                float t = PI*i/20;
                belt.Add(new(-85*Cos(t),0,-101-70*Sin(t)));
            }
            belt.Add(new(87,4,-85));
            belt.Add(new(89,7,-41));
            Strap(Vector3.up*14,belt.ToArray());
            Strap(Vector3.right*13,new(0,41,12),new(0,68,-1),new(0,86,-24),
                new(0,98,-53),new(0,102,-84),new(0,98,-115),new(0,85,-141),
                new(0,63,-159),new(0,35,-169),new(0,0,-171));
            Solid(new(0,0,-171),19,17,4,3,White,.35f,20);
        }

        void Sensor(float x, float y, float r)
        {
            Solid(new(x,y,73),r+1,r+1,1,.6f,Band,1,20);
            Solid(new(x,y,74),r,r,1,.6f,Black,1,20);
            Solid(new(x,y,75),r*.62f,r*.62f,.5f,.3f,Glass,1,16);
            Solid(new(x+1.7f,y+2,75.5f),1.2f,1.2f,.35f,.2f,Band,1,8);
        }
    }
}

