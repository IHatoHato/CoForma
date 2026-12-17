using System;
using System.Collections.Generic;
using System.IO;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace CoForma.MRUI.Editor
{
    internal sealed partial class OfficeBuilder
    {
        const int Size=2048;
        const string Folder="Assets/CoForma/MRUI/Resources/";
        readonly struct Patch
        {
            public readonly int index,x,y,w,h;
            public Patch(int i,int x,int y,int w,int h)
            {
                index=i; this.x=x; this.y=y; this.w=w; this.h=h;
            }
        }

        // Each quad gets its own rectangle. UVs stop at texel centres so
        // bilinear samples don't bleed across unrelated surfaces.
        List<Patch> Pack(Vector2[] uv)
        {
            var patches=new List<Patch>();
            for(int density=78;density>=40;density-=4)
            {
                patches.Clear();
                for(int i=0;i<vertices.Count;i+=4)
                {
                    if(colors[i].a==Sky || colors[i].a==City) continue;
                    int Length(int a,int b,int c,int d) => 1+Mathf.CeilToInt(density*Mathf.Max(
                        Vector3.Distance(vertices[i+a],vertices[i+b]),Vector3.Distance(vertices[i+c],vertices[i+d])));
                    patches.Add(new Patch(i,0,0,Length(0,1,2,3),Length(1,2,0,3)));
                }
                patches.Sort((a,b)=>b.h.CompareTo(a.h));
                int x=0,y=0,row=0;
                for(int k=0;k<patches.Count;k++)
                {
                    var p=patches[k];
                    if(x+p.w>Size) { x=0; y+=row; row=0; }
                    patches[k]=new Patch(p.index,x,y,p.w,p.h);
                    for(int j=0;j<4;j++)
                        uv[p.index+j]=new Vector2(x+.5f+(j==1||j==2?p.w-1:0),y+.5f+(j>=2?p.h-1:0))/Size;
                    x+=p.w;
                    row=Mathf.Max(row,p.h);
                }
                if(y+row<=Size)
                {
                    Debug.Log($"Office lighting: {density} pixels/metre, {y+row} rows");
                    return patches;
                }
            }
            throw new InvalidOperationException("Office atlas full");
        }

        void Bake()
        {
            var uv=new Vector2[vertices.Count];
            var patches=Pack(uv);
            var mesh=new Mesh { name="OfficeInterior", indexFormat=IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.uv=uv;
            mesh.SetTriangles(indices,0);
            mesh.RecalculateNormals();
            var normals=mesh.normals;
            var occluders=new List<int>();
            foreach(var p in patches)
                for(int j=0;j<6;j++) occluders.Add(indices[p.index/4*6+j]);
            var shadowMesh=new Mesh {indexFormat=IndexFormat.UInt32,vertices=mesh.vertices,triangles=occluders.ToArray()};
            var temp=new GameObject("Office light bake") {layer=31,hideFlags=HideFlags.HideAndDontSave};
            var offset=new Vector3(320,240,320);
            temp.transform.position=offset;
            try
            {
                temp.AddComponent<MeshCollider>().sharedMesh=shadowMesh;
                Physics.SyncTransforms();
                var texels=Trace(patches,normals,offset);
                SaveTexture("OfficeLight",Size,texels,false);
                SaveTexture("OfficeGrain",512,Grain(),true);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temp);
                UnityEngine.Object.DestroyImmediate(shadowMesh);
            }
            foreach(var pair in smoothNormals) normals[pair.Key]=pair.Value;
            mesh.normals=normals;
            string path=Folder+"OfficeInterior.asset";
            var asset=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(asset)
            {
                EditorUtility.CopySerialized(mesh,asset);
                EditorUtility.SetDirty(asset);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
            else AssetDatabase.CreateAsset(mesh,path);
            AssetDatabase.SaveAssets();
            Debug.Log($"Office built: {vertices.Count} vertices, {indices.Count/3} triangles");
        }

        // First channel stores soft sun visibility. The other two store
        // hemispherical occlusion and a broad area light from the windows.
        Color32[] Trace(List<Patch> patches,Vector3[] normals,Vector3 offset)
        {
            const int rays=48,batch=8192;
            var pixels=new Color32[Size*Size];
            var ids=new int[batch];
            var directions=new Vector3[rays];
            for(int j=0;j<rays;j++)
            {
                float t=j*2.399963f;
                float y=(j-10.5f)/37;
                float r=Mathf.Sqrt(1-y*y);
                var d=new Vector3(Mathf.Cos(t)*r,y,Mathf.Sin(t)*r);
                directions[j]=j<12 ? (new Vector3(-.39f,.648f,1)+d*.015f).normalized : d;
            }
            using var storage=new NativeArray<RaycastCommand>(batch*rays,Allocator.Persistent);
            var cmds=storage;
            using var hits=new NativeArray<RaycastHit>(batch*rays,Allocator.Persistent);
            var query=new QueryParameters(1<<31,false,QueryTriggerInteraction.Ignore,true);
            int count=0;
            void Flush(int n)
            {
                RaycastCommand.ScheduleBatch(cmds.GetSubArray(0,n*rays),hits.GetSubArray(0,n*rays),128,1).Complete();
                for(int k=0;k<n;k++)
                {
                    float sun=0,ao=0,window=0;
                    for(int j=0;j<rays;j++)
                    {
                        var hit=hits[k*rays+j];
                        bool clear=hit.colliderEntityId==default;
                        if(j<12) { if(clear) sun++; continue; }
                        ao+=clear?1:Mathf.Clamp01(hit.distance*1.48f);
                        if(clear) window+=Mathf.Max(0,cmds[k*rays+j].direction.z);
                    }
                    pixels[ids[k]]=new Color32((byte)(sun*255/12),(byte)(ao*255/36),
                        (byte)(Mathf.Min(1,window/12)*255),255);
                }
            }
            var random=new System.Random(23);
            foreach(var p in patches)
            {
                int i=p.index;
                var normal=normals[i];
                if(normal.sqrMagnitude<.1f) normal=normals[i+2];
                for(int y=0;y<p.h;y++)
                for(int x=0;x<p.w;x++)
                {
                    float u=(x+.18f)/(p.w-.64f),v=(y+.18f)/(p.h-.64f);
                    var point=vertices[i]*(1-Mathf.Max(u,v))+vertices[i+2]*Mathf.Min(u,v)
                        +vertices[i+1]*Mathf.Max(u-v,0)+vertices[i+3]*Mathf.Max(v-u,0)+normal*.0011f+offset;
                    float phase=(float)random.NextDouble()*6.283185f;
                    float sn=Mathf.Sin(phase),cs=Mathf.Cos(phase);
                    ids[count]=p.x+x+(p.y+y)*Size;
                    for(int j=0;j<rays;j++)
                    {
                        Vector3 d=directions[j];
                        if(j>=12)
                        {
                            d=new Vector3(cs*d.x-sn*d.z,d.y,sn*d.x+cs*d.z);
                            if(Vector3.Dot(d,normal)<0) d=-d;
                        }
                        cmds[count*rays+j]=new RaycastCommand(point,d,query,15);
                    }
                    if(++count==batch) { Flush(count); count=0; }
                }
            }
            if(count>0) Flush(count);
            // Filter diffuse samples within each surface, retaining direct shadow edges.
            var temp=new Color32[pixels.Length];
            foreach(var patch in patches)
            {
                void Blur(Color32[] src,Color32[] dst,int stride,int count,int start)
                {
                    for(int k=0;k<count;k++)
                    {
                        int index=start+k*stride;
                        int occlusion=0,sky=0;
                        for(int d=-5;d<=5;d++)
                        {
                            var sample=src[start+Mathf.Clamp(k+d,0,count-1)*stride];
                            sky+=sample.b;
                            if(d>=-1 && d<=1) occlusion+=sample.g;
                        }
                        dst[index]=new Color32(src[index].r,(byte)(occlusion/3),(byte)(sky/11),255);
                    }
                }
                int origin=patch.x+patch.y*Size;
                for(int j=0;j<patch.h;j++) Blur(pixels,temp,1,patch.w,origin+j*Size);
                for(int i=0;i<patch.w;i++) Blur(temp,pixels,Size,patch.h,origin+i);
            }
            return pixels;
        }

        // Periodic value noise. R = timber, G = fine weave, B = cloud/stone.
        static Color32[] Grain()
        {
            const int n=512;
            var pixels=new Color32[n*n];
            var rng=new System.Random(582);
            var values=new float[n*n];
            for(int i=0;i<values.Length;i++) values[i]=(float)rng.NextDouble();
            float Noise(float u,float v,int w,int h)
            {
                float a=u*w,b=v*h;
                int x=Mathf.FloorToInt(a),y=Mathf.FloorToInt(b);
                float tx=Mathf.SmoothStep(0,1,a-x),ty=Mathf.SmoothStep(0,1,b-y);
                float At(int i,int j)=>values[(i&(w-1))+n*(j&(h-1))];
                return Mathf.Lerp(Mathf.Lerp(At(x,y),At(x+1,y),tx),Mathf.Lerp(At(x,y+1),At(x+1,y+1),tx),ty);
            }
            for(int j=0;j<n;j++)
            for(int i=0;i<n;i++)
            {
                float u=i/(float)n,v=j/(float)n;
                float cloud=Noise(u,v,4,4)*.49f+Noise(u,v,8,8)*.27f+Noise(u,v,16,16)*.15f+Noise(u,v,32,32)*.09f;
                float t=v+.062f*cloud+.006f*Noise(u,v,8,32);
                float wood=.31f*Noise(u,t,4,32)+.34f*Noise(u,t,8,128)+.21f*Noise(u,t,16,256)+
                    .14f*Mathf.Abs(Mathf.Sin(t*Mathf.PI*64+6*Noise(u,t,4,16)));
                float weave=values[i+n*j]*.45f+.3f*Noise(u,v,128,512)+.25f*Noise(u,v,512,128);
                pixels[i+n*j]=new Color(wood,weave,cloud,1);
            }
            return pixels;
        }

        static void SaveTexture(string name,int size,Color32[] pixels,bool tile)
        {
            string path=Folder+name+".png";
            var texture=new Texture2D(size,size,TextureFormat.RGB24,false,true);
            texture.SetPixels32(pixels);
            texture.Apply();
            File.WriteAllBytes(path,texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            var importer=(TextureImporter)AssetImporter.GetAtPath(path);
            importer.sRGBTexture=false;
            importer.mipmapEnabled=tile;
            importer.wrapMode=tile?TextureWrapMode.Repeat:TextureWrapMode.Clamp;
            importer.textureCompression=TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }
    }
}


