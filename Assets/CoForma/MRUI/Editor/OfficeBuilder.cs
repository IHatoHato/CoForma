using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace CoForma.MRUI.Editor
{
    // Model coordinates in metres, +Z looks out through the windows.
    internal sealed partial class OfficeBuilder
    {
        readonly List<Vector3> vertices = new();
        readonly List<Color32> colors = new();
        readonly List<int> indices = new();
        const int Oak = 0xBC8860, Edge = 0x744631, Ink = 0x233037, Paper = 0xF5EBDD,
            Teal = 0x266565, Clay = 0xB65635, Brass = 0xD7A960;
        static readonly Vector3 X = Vector3.right, Y = Vector3.up, Z = Vector3.forward;
        const byte Plain=0, Wood=1, Fabric=2, Metal=3, Light=4, Foliage=5, Glass=6, City=7, Sky=8, Floor=9;
        byte surface;

        [MenuItem("CoForma/Build office")]
        public static void Build()
        {
            var model = new OfficeBuilder();
            model.Shell();
            model.Desk();
            model.Library();
            model.Lounge();
            model.Plant(-4.23f,3.92f);
            model.Plant(4.21f,-2.91f);
            model.Details();
            model.Bake();
        }
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int rgb)
        {
            int i = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            var color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, surface);
            for (int j=0; j<4; j++) colors.Add(color);
            indices.Add(i); indices.Add(i+1); indices.Add(i+2);
            indices.Add(i); indices.Add(i+2); indices.Add(i+3);
        }

        void Face(Vector3 p, Vector3 u, Vector3 v, int rgb) =>
            Quad(p-u-v,p+u-v,p+u+v,p-u+v,rgb);

        void Box(float x,float y,float z,float w,float h,float depth,int rgb, float angle=0)
        {
            var p = new Vector3(x,y,z);
            var r = Quaternion.Euler(0,angle,0);
            var a = r*X*w/2;
            var b = Y*h/2;
            var c = r*Z*depth/2;
            Face(p+a,b,c,rgb); Face(p-a,c,b,rgb);
            Face(p+b,c,a,rgb); Face(p-b,a,c,rgb);
            Face(p+c,a,b,rgb); Face(p-c,b,a,rgb);
        }

        // Lathed profiles and tubular parts, including sloping legs and curved handles.
        void Rod(Vector3 start,Vector3 end,float r,int rgb,float tip=-1,int sides=12)
        {
            var axis=(end-start).normalized;
            var u=Vector3.Cross(axis,Mathf.Abs(axis.z)<.95f?Z:X).normalized;
            var v=Vector3.Cross(axis,u);
            if(tip<0) tip=r;
            Vector3 Dir(int k) => u*Mathf.Cos(k*2*Mathf.PI/sides)+v*Mathf.Sin(k*2*Mathf.PI/sides);
            for(int i=0;i<sides;i++)
            {
                var a=Dir(i); var b=Dir(i+1);
                Quad(start+a*r,start+b*r,end+b*tip,end+a*tip,rgb);
                Quad(end,end+a*tip,end+b*tip,end,rgb);
                Quad(start,start+b*r,start+a*r,start,rgb);
            }
        }

        void Round(float x,float y,float z,float bottom,float top,float height,int rgb) =>
            Rod(new Vector3(x,y,z),new Vector3(x,y+height,z),bottom,rgb,top,32);

        // A rounded cuboid is the Minkowski sum of a smaller box and a sphere.
        readonly Dictionary<int,Vector3> smoothNormals=new();
        void Soft(Vector3 center,Vector3 size,float radius,int rgb,Quaternion rotation=default)
        {
            int first=vertices.Count;
            if(rotation==default) rotation=Quaternion.identity;
            Vector3 half=size*.5f, core=half-Vector3.one*radius;
            for(int axis=0;axis<3;axis++)
            for(int side=-1;side<=1;side+=2)
            {
                int u=(axis+1)%3, v=(axis+2)%3;
                Vector3 Point(int i,int j)
                {
                    Vector3 p=Vector3.zero;
                    p[axis]=half[axis]*side;
                    p[u]=(i<2?-1:1)*(i==0||i==3?half[u]:core[u])*side;
                    p[v]=(j<2?-1:1)*(j==0||j==3?half[v]:core[v]);
                    var inner=Vector3.Min(core,Vector3.Max(-core,p));
                    return center+rotation*(inner+(p-inner).normalized*radius);
                }
                for(int i=0;i<3;i++)
                for(int j=0;j<3;j++)
                    Quad(Point(i,j),Point(i+1,j),Point(i+1,j+1),Point(i,j+1),rgb);
            }
            var inverse=Quaternion.Inverse(rotation);
            for(int i=first;i<vertices.Count;i++)
            {
                var p=inverse*(vertices[i]-center);
                var inner=Vector3.Min(core,Vector3.Max(-core,p));
                smoothNormals[i]=rotation*(p-inner).normalized;
            }
        }

        void Shell()
        {
            surface=Floor;
            Face(new Vector3(0,0,.5f),Z*4.1f,X*4.8f,0xB58969);
            surface=Plain;
            Face(new Vector3(0,3.4f,.5f),X*4.8f,Z*4.1f,Paper);
            Face(new Vector3(0,1.7f,-3.6f),X*4.8f,Y*1.7f,0xE6DED1);
            Face(new Vector3(-4.8f,1.7f,.5f),Y*1.7f,Z*4.1f,0x3C5655);
            Face(new Vector3(4.8f,1.7f,.5f),Z*4.1f,Y*1.7f,0xEADAC2);
            Box(0,.21f,4.65f,9.6f,.42f,.1f,Ink);
            surface=Wood;
            Box(0,.43f,4.53f,9.6f,.06f,.29f,Oak);
            surface=Plain;
            Box(0,3.22f,4.63f,9.6f,.36f,.15f,Paper);
            surface=Metal;
            for(int i=-3;i<=3;i++)
            {
                Box(i*1.37f,1.75f,4.57f,.065f,2.62f,.12f,Ink);
                Box(i*1.37f,1.75f,4.502f,.031f,2.62f,.018f,0x535958);
            }
            Box(0,2.67f,4.56f,9.6f,.044f,.12f,Ink);
            Box(0,.064f,-3.57f,9.6f,.128f,.06f,Ink);
            for(int s=-1;s<=1;s+=2)
            {
                Box(s*4.77f,.064f,.5f,.06f,.128f,8.2f,Ink);
                Box(s*4.65f,3.34f,.5f,.3f,.12f,8.2f,0x413A32);
                surface=Light;
                Box(s*4.53f,3.275f,.5f,.04f,.02f,8.2f,Paper);
                surface=Metal;
                for(int j=-1;j<=1;j++)
                {
                    float x=s*2,z=.5f+j*2.6f;
                    for(int k=-1;k<=1;k+=2) Round(x+k,3.14f,z,.004f,.004f,.26f,Ink);
                    Box(x,3.12f,z,2.7f,.075f,.12f,Ink);
                    surface=Light;
                    Box(x,3.076f,z,2.65f,.018f,.108f,Paper);
                    surface=Metal;
                }
            }
            for(int s=-1;s<=1;s+=2)
            for(int j=0;j<48;j++)
            {
                Vector3 Fold(int k)=>new(s*(4.798f-k*.0136f),.036f,4.28f+.064f*Mathf.Sin(k*.7854f));
                var a=Fold(j);
                var b=Fold(j+1);
                if(s<0) (a,b)=(b,a);
                surface=Fabric;
                Quad(a,b,b+Y*3.12f,a+Y*3.12f,0xDFD5C3);
            }
            surface=Sky;
            Box(0,0,10,54,52,42,0xA4D6F5);
            surface=City;
            var rng=new System.Random(714);
            for(int row=0;row<3;row++)
            for(int i=-8;i<=8;i++)
            {
                float x=i*3.24f+row,z=11+row*7+rng.Next(4);
                float roof=-4+row*1.75f+(float)rng.NextDouble()*5.2f;
                float w=1.52f+(float)rng.NextDouble()*1.43f;
                int tone = new[]{0x6A818E,0x9DADA8,0xB29F90,0x637784,0x94A7B4}[rng.Next(5)];
                Box(x,roof-9,z,w,18,2.4f,tone);
                Box(x,roof+.18f,z,w*.64f,.36f,1.55f,tone);
                Box(x,roof+.43f,z,.51f,.16f,.8f,Ink);
                if(i%3==0) Box(x+.18f,roof+.92f,z,.024f,1.2f,.024f,Ink);
            }
            surface=Plain;
        }

        void Desk()
        {
            surface=Wood;
            Soft(new(0,.714f,.95f),new(2.3f,.072f,1),.012f,Oak);
            Box(0,.679f,.95f,2.23f,.025f,.94f,Edge);
            surface=Metal;
            Box(0,.598f,1.09f,2.04f,.089f,.08f,Ink);
            for(int s=-1;s<=1;s+=2)
            {
                float x=s*1.01f;
                Soft(new(x,.042f,.95f),new(.091f,.056f,.86f),.014f,Ink);
                Box(x,.24f,.95f,.089f,.36f,.139f,Ink);
                Box(x,.52f,.95f,.075f,.29f,.12f,0x526068);
                Box(x,.64f,.95f,.09f,.055f,.75f,Ink);
                for(int k=-1;k<=1;k+=2) Round(x,0,.95f+.33f*k,.036f,.036f,.02f,Ink);
            }
            surface=Fabric;
            Soft(new(0,.754f,.88f),new(1.19f,.008f,.68f),.003f,0x304747);
            for(int s=-1;s<=1;s+=2)
            {
                Box(0,.7583f,.88f+s*.329f,1.17f,.0005f,.0014f,0x958E74);
                Box(s*.584f,.7583f,.88f,.0014f,.0005f,.658f,0x958E74);
            }
            surface=Metal;
            Soft(new(-.07f,.769f,.78f),new(.49f,.021f,.161f),.006f,0x354047);
            surface=Plain;
            string[] rows={"               "," ZXCVBNM       "," ASDFGHJKL     "," QWERTYUIOP    "," 1234567890    "};
            for(int j=0;j<5;j++)
            for(int i=0;i<15;i++)
            {
                bool space=j==0 && i==4;
                if(j==0 && i>4 && i<=9) continue;
                float x=-.286f+i*.031f+(space?.0775f:0),z=.723f+j*.029f;
                float width=space?.182f:.027f;
                int cap=i==0 && j==4 ? Clay : i>11 || i==0 || j==0&&!space ? 0x829492 : Paper;
                Box(x,.782f,z,width,.009f,.025f,cap);
                Box(x,.787f,z,width-.003f,.002f,.022f,cap);
                if(!space) Legend(rows[j][i],x-.005f,z+.003f);
            }
            Soft(new(.36f,.778f,.78f),new(.084f,.042f,.127f),.020f,Paper);
            Box(.36f,.799f,.81f,.0015f,.001f,.044f,Ink);
            Soft(new(.36f,.8f,.803f),new(.01f,.009f,.021f),.004f,Ink);
            var book=Quaternion.Euler(0,-12,0);
            Box(.83f,.755f,.88f,.28f,.01f,.35f,Teal,-12);
            Box(.83f,.777f,.88f,.269f,.034f,.336f,Paper,-12);
            surface=Fabric;
            Soft(new(.83f,.798f,.88f),new(.28f,.009f,.35f),.004f,Teal,book);
            Box(.694f,.778f,.851f,.011f,.044f,.35f,Teal,-12);
            Box(.935f,.803f,.902f,.011f,.003f,.35f,Ink,-12);
            surface=Metal;
            var pen=new Vector3(.81f,.811f,.88f);
            var axis=new Vector3(.29f,0,.957f);
            Rod(pen-axis*.08f,pen+axis*.065f,.007f,Brass);
            Rod(pen-axis*.098f,pen-axis*.08f,.0008f,Ink,.007f);
            Rod(pen+axis*.05f,pen+axis*.094f,.0075f,Ink);
            Rod(pen+Y*.008f+axis*.031f,pen+Y*.008f+axis*.089f,.002f,Brass);
            surface=Wood;
            Round(-.78f,.75f,.8f,.085f,.082f,.008f,Edge);
            surface=Glass;
            Round(-.78f,.758f,.8f,.048f,.06f,.118f,Clay);
            Round(-.78f,.876f,.8f,.056f,.056f,.0005f,Paper);
            Round(-.78f,.8766f,.8f,.053f,.053f,.0004f,0x351D12);
            Vector3 Handle(float t)=>new(-.827f-.051f*Mathf.Sin(t),.815f+.038f*Mathf.Cos(t),.8f);
            for(int i=0;i<12;i++) Rod(Handle(i*Mathf.PI/12),Handle((i+1)*Mathf.PI/12),.008f,Clay);
            surface=Metal;
            Round(-.93f,.75f,1.25f,.12f,.11f,.021f,Ink);
            Round(-.93f,.771f,1.25f,.109f,.105f,.004f,Brass);
            Round(-.93f,.775f,1.25f,.105f,.083f,.008f,Ink);
            Round(-.93f,.78f,1.25f,.012f,.012f,.52f,Brass);
            Rod(new(-.93f,1.292f,1.25f),new(-.72f,1.292f,1.25f),.011f,Brass);
            Round(-.72f,1.242f,1.25f,.027f,.027f,.064f,Ink);
            Round(-.72f,1.11f,1.25f,.135f,.066f,.132f,Ink);
            Round(-.72f,1.105f,1.25f,.136f,.136f,.006f,Brass);
            surface=Light;
            Round(-.72f,1.1f,1.25f,.128f,.128f,.005f,Paper);
            Stationery();
        }

        void Stationery()
        {
            // Pencil cup and a small rosette on the far side of the desk.
            surface=Metal;
            Round(.669f,.75f,1.26f,.055f,.055f,.102f,Ink);
            Round(.669f,.852f,1.26f,.055f,.055f,.004f,Brass);
            Round(.669f,.856f,1.26f,.051f,.051f,.0005f,0x141B20);
            for(int j=0;j<7;j++)
            {
                var dir=Quaternion.AngleAxis(j*137.5f,Y)*X;
                var foot=new Vector3(.669f,.857f,1.26f)+dir*(.014f+.005f*j);
                var top=foot+dir*(.012f+j*.003f)+Y*(.066f+.013f*(j%4));
                Rod(foot,top,.0056f,j%3==0?Clay:j%3==1?Brass:Teal,-1,6);
                var axis=(top-foot).normalized;
                Rod(top,top+axis*.015f,.0056f,0xE3BD93,.0016f,6);
                Rod(top+axis*.015f,top+axis*.019f,.0016f,Ink,.0001f,6);
            }
            surface=Glass;
            Round(.957f,.75f,1.236f,.078f,.105f,.137f,0xD7CCB7);
            Round(.957f,.878f,1.236f,.108f,.108f,.016f,Paper);
            Round(.957f,.894f,1.236f,.099f,.099f,.002f,0x372F25);
            surface=Foliage;
            var center=new Vector3(.957f,.898f,1.236f);
            for(int i=0;i<34;i++)
            {
                var d=Quaternion.AngleAxis(i*137.51f,Y)*X;
                var tangent=Vector3.Cross(d,Y);
                var mid=center+d*(.076f-i*.0021f)+Y*(.038f+i*.0016f);
                var tip=center+d*(.131f-i*.0037f)+Y*(.034f+i*.0031f);
                var side=tangent*(.034f-i*.00058f);
                int green=i<12?0x417355:i<23?0x709B64:0xA8BD79;
                Quad(center,mid-side,tip,mid+Y*.014f,green);
                Quad(center,mid+Y*.014f,tip,mid+side,green);
            }
            surface=Plain;
        }

        // 3x5 key legends, packed as five rows of three bits.
        static readonly int[] Letters={
            0x2BED,0x6BAE,0x3923,0x6B6E,0x79A7,0x79A4,0x39EB,0x5BED,0x7497,
            0x126A,0x5BAD,0x4927,0x5FED,0x5F6D,0x2B6A,0x6BA4,0x2B7B,0x6BAD,
            0x788F,0x7492,0x5B6F,0x5B6A,0x5BFD,0x5AAD,0x5A92,0x72A7,0x7B6F,
            0x2C97,0x72A7,0x72CF,0x5BC9,0x798F,0x39EF,0x7292,0x7BEF,0x7BCE
        };
        void Legend(char letter,float x,float z)
        {
            if(letter==' ') { Face(new(x,.7883f,z),Z*.0006f,X*.0025f,Ink); return; }
            int glyph=Letters[letter>='A'?letter-'A':26+letter-'0'];
            for(int j=0;j<5;j++)
            for(int k=0;k<3;k++)
                if((glyph&(1<<(14-3*j-k)))!=0)
                    Face(new(x+.00125f*k,.7883f,z-.00125f*j),Z*.00063f,X*.00063f,Ink);
        }

        void Library()
        {

            surface=Wood;
            for(int i=0;i<=5;i++)
            {
                Box(-4.53f,.1f+i*.432f,.4f,.54f,.045f,5.6f,Oak);
                Box(-4.53f,1.18f,-2.38f+i*1.11f,.546f,2.32f,.045f,Edge);
            }
            int[] tones = { Teal, Clay, Paper, Ink, Brass, 0x8BA7A4 };
            for(int i=0;i<5;i++)
            {
                surface=Wood;
                float z=-1.83f+i*1.11f;
                Box(-4.25f,.53f,z,.04f,.81f,1.065f,Oak);
                Box(-4.22f,.84f,z,.025f,.024f,.28f,Ink);
                surface=Plain;
                for(int j=0;j<3;j++)
                {
                    float y=.986f+j*.432f;
                    if(i==j+1)
                    {
                        for(int k=0;k<4;k++)
                        {
                            float h=y+.032f+.064f*k;
                            Box(-4.51f,h,z,.31f,.064f,.47f,tones[k],k*4);
                            Box(-4.51f,h,z,.313f,.052f,.471f,Paper,k*4);
                        }
                        continue;
                    }
                    if((i+j)%4==0)
                    {
                        Round(-4.52f,y,z,.09f,.15f,.19f,Paper);
                        Round(-4.52f,y+.19f,z,.15f,.059f,.139f,Teal);
                        continue;
                    }
                    for(int k=0;k<6+(i+j)%5;k++)
                    {
                        float h=.219f+.024f*((k*7+i)%6);
                        float pos=z-.44f+k*.086f;
                        Box(-4.45f,y+h/2,pos,.286f,h,.079f,tones[(k*5+j+i)%6]);
                        Face(new(-4.305f,y+h-.044f,pos),Y*.007f,Z*.025f,Brass);
                        Box(-4.304f,y+.06f,pos,.009f,.019f,.066f,Paper);
                    }
                }
            }
            Box(-3.1f,1.16f,-3.54f,1.34f,2.32f,.13f,Ink);
            surface=Wood;
            Box(-3.1f,1.13f,-3.45f,1.21f,2.26f,.06f,Edge);
            Box(-2.71f,1.05f,-3.396f,.22f,.042f,.07f,Brass);
            for(int i=0;i<23;i++)
                Box(4.74f,1.7f,-1.83f+.137f*i,.12f,3.4f,.082f,Oak);
            surface=Plain;
            for(int i=0;i<3;i++)
            {
                float x=-1.13f+1.13f*i;
                Box(x,1.84f,-3.52f,.97f,1.38f,.065f,Ink);
                Box(x,1.84f,-3.48f,.913f,1.32f,.02f,Paper);
                // Layered landscape prints, clipped to the mat.
                int[] hills={0xADBBB1,0x77928C,0x496E6B,0x234A4E};
                Rod(new(x+.13f,2.11f,-3.469f),new(x+.13f,2.11f,-3.466f),.145f,Clay,-1,40);
                for(int j=0;j<4;j++)
                {
                    Vector3 Hill(int k) => new(x-.376f+k*.0235f,2.02f-j*.152f+.099f*Mathf.Sin(i+j*3+k*.119f)+.022f*Mathf.Cos(k*.55f+j),-3.464f+j*.002f);
                    for(int k=0;k<32;k++)
                    {
                        var a=Hill(k);var b=Hill(k+1);
                        Quad(new(a.x,1.31f,a.z),new(b.x,1.31f,b.z),b,a,hills[j]);
                    }
                }
            }
        }

        void Lounge()
        {
            surface=Fabric;
            Box(3.09f,.008f,-.38f,2.98f,.016f,3.93f,0xA85E48);
            for(int s=-1;s<=1;s+=2)
            for(int j=0;j<3;j++)
            {
                Box(3.09f,.018f,-.38f+s*(1.69f+j*.071f),2.98f,.004f,.026f,Paper);
                Box(3.09f+s*(1.21f+j*.071f),.017f,-.38f,.026f,.001f,3.38f,Paper);
            }
            surface=Wood;
            for(int s=-1;s<=1;s+=2)
            for(int j=-1;j<=1;j+=2)
                Round(4+s*.36f,.016f,-.38f+j*1.19f,.032f,.05f,.181f,Edge);
            Soft(new(4,.216f,-.38f),new(.92f,.14f,2.68f),.031f,Edge);
            surface=Fabric;
            Soft(new(4.39f,.61f,-.38f),new(.22f,.71f,2.68f),.062f,Teal);
            for(int i=-1;i<=1;i++)
            {
                float z=-.38f+i*.78f;
                Soft(new(3.91f,.387f,z),new(.806f,.205f,.773f),.053f,0x427876);
                Soft(new(4.204f,.738f,z),new(.221f,.55f,.775f),.068f,0x3C7572,Quaternion.Euler(0,0,-10));
                Rod(new(3.508f,.405f,z-.337f),new(3.508f,.405f,z+.337f),.004f,Teal);
                if(i==0) continue;
                Soft(new(4,.44f,-.38f+i*1.252f),new(1,.48f,.168f),.052f,Teal);
                Soft(new(3.92f,.708f,z),new(.194f,.473f,.461f),.093f,i==1?0xD7A469:0xD9C6A9,Quaternion.Euler(13*i,19*i,-19));
            }
            surface=Metal;
            Round(2.54f,.016f,-.38f,.25f,.14f,.38f,Ink);
            Round(2.54f,.372f,-.38f,.21f,.46f,.027f,Brass);
            surface=Wood;
            Round(2.54f,.396f,-.38f,.51f,.53f,.02f,Edge);
            Round(2.54f,.416f,-.38f,.53f,.526f,.036f,Oak);
            surface=Plain;
            Box(2.48f,.48f,-.48f,.29f,.056f,.36f,Paper,25);
            Box(2.48f,.514f,-.48f,.29f,.012f,.36f,Clay,25);
            Box(2.47f,.54f,-.456f,.234f,.038f,.32f,Paper,9);
            Box(2.47f,.562f,-.456f,.24f,.007f,.33f,Ink,9);
            Box(2.47f,.566f,-.456f,.105f,.002f,.12f,Brass,9);
            Vase(2.72f,.452f,-.17f,.63f);
        }

        void Vase(float x,float y,float z,float scale)
        {
            surface=Glass;
            Round(x,y,z,.079f*scale,.139f*scale,.164f*scale,0xCBA785);
            Round(x,y+.164f*scale,z,.139f*scale,.061f*scale,.094f*scale,0xCBA785);
            Round(x,y+.258f*scale,z,.061f*scale,.061f*scale,.073f*scale,0xCBA785);
            Round(x,y+.331f*scale,z,.05f*scale,.05f*scale,.001f,Ink);
        }

        void Plant(float x,float z)
        {
            surface=Plain;
            Round(x,0,z,.205f,.285f,.48f,0xE0D8C4);
            Round(x,.456f,z,.292f,.292f,.032f,Paper);
            Round(x,.488f,z,.26f,.26f,.005f,0x473528);
            surface=Foliage;
            var root=new Vector3(x,.49f,z);
            for(int i=0;i<30;i++)
            {
                var dir=Quaternion.AngleAxis(i*137.5f,Y)*X;
                var side=Vector3.Cross(dir,Y);
                var stem=root+dir*(.28f-i*.007f)+Y*(.31f+i*.029f);
                Rod(root,stem,.007f,0x435A2B,.004f,5);
                Vector3 Leaf(int j,int s)
                {
                    float t=j/8f;
                    float w=Mathf.Sin(t*Mathf.PI)*.094f;
                    return stem+dir*t*.371f+side*(s*w)+Y*(t*(.31f+i*.009f)-t*t*.52f-w*.35f*Mathf.Abs(s));
                }
                for(int k=0;k<8;k++)
                for(int s=-1;s<=0;s++)
                    Quad(Leaf(k,s),Leaf(k+1,s),Leaf(k+1,s+1),Leaf(k,s+1),
                        s==0?0x618240:0x486D3A);
            }
        }

        void Details()
        {
            // Credenza and framed photographs.
            surface=Wood;
            Box(0,.398f,-3.31f,3.45f,.556f,.5f,Edge);
            Box(0,.694f,-3.31f,3.5f,.045f,.53f,Oak);
            for(int i=-2;i<=2;i++)
            {
                Box(.682f*i,.4f,-3.047f,.674f,.53f,.024f,Oak);
                Box(.682f*i,.553f,-3.02f,.165f,.016f,.033f,Brass);
                Box(.682f*i,.064f,-3.31f,.061f,.128f,.42f,Edge);
            }
            Vase(1.22f,.717f,-3.27f,1.31f);
            Vase(1.49f,.717f,-3.33f,.74f);
            surface=Plain;
            for(int j=0;j<4;j++)
            {
                float y=.741f+j*.048f;
                Box(-1.25f,y,-3.29f,.37f,.046f,.26f,j%2==0?Teal:Clay,7*j);
                Box(-1.25f,y,-3.29f,.372f,.038f,.261f,Paper,7*j);
            }
            // A pair of compact desktop monitors on the sideboard.
            for(int s=-1;s<=1;s+=2)
            {
                float x=s*.78f;
                Soft(new(x,.903f,-3.28f),new(.226f,.37f,.244f),.018f,Ink);
                foreach(float y in new[]{.839f,1.004f})
                {
                    float r=y<.9f?.085f:.045f;
                    Rod(new(x,y,-3.16f),new(x,y,-3.146f),r,0x101417);
                    Rod(new(x,y,-3.146f),new(x,y,-3.14f),r*.8f,0x495059,r*.76f);
                    Rod(new(x,y,-3.14f),new(x,y,-3.12f),r*.41f,Ink,r*.28f);
                }
            }
            Box(0,.761f,-3.27f,.52f,.087f,.33f,Ink);
            Round(0,.805f,-3.27f,.148f,.148f,.013f,0x17191D);
            Round(0,.818f,-3.27f,.043f,.043f,.002f,Clay);
            Rod(new(.19f,.82f,-3.39f),new(.106f,.828f,-3.23f),.006f,Brass);

            // Reading chair by the window.
            surface=Wood;
            var chair=new Vector3(-2.72f,0,2.88f);
            var rot=Quaternion.Euler(0,142,0);
            Vector3 Seat(float x,float y,float z)=>chair+rot*new Vector3(x,y,z);
            for(int s=-1;s<=1;s+=2)
            {
                for(int k=-1;k<=1;k+=2)
                    Rod(Seat(.35f*s,0,.31f*k),Seat(.29f*s,.37f,.25f*k),.025f,Edge,.042f);
                Soft(Seat(.376f*s,.59f,0),new(.066f,.06f,.688f),.021f,Edge,rot);
                Rod(Seat(.376f*s,.579f,.27f),Seat(.31f*s,.317f,.22f),.024f,Edge);
            }
            Soft(Seat(0,.329f,0),new(.74f,.082f,.715f),.032f,Edge,rot);
            surface=Fabric;
            Soft(Seat(0,.439f,0),new(.722f,.168f,.695f),.066f,0xB66A3F,rot);
            Soft(Seat(0,.723f,-.31f),new(.74f,.626f,.172f),.079f,0xAD6139,rot*Quaternion.Euler(-12,0,0));
            surface=Metal;
            Round(4.02f,0,1.49f,.238f,.22f,.036f,Ink);
            Round(4.02f,.036f,1.49f,.016f,.016f,1.68f,Brass);
            surface=Light;
            Round(4.02f,1.412f,1.49f,.292f,.218f,.354f,0xFFDE9D);
            // Analog clock on the timber slats.
            surface=Metal;
            Rod(new(4.69f,1.96f,-.38f),new(4.6f,1.96f,-.38f),.42f,Ink,-1,56);
            Rod(new(4.599f,1.96f,-.38f),new(4.59f,1.96f,-.38f),.391f,Paper,-1,56);
            for(int j=0;j<60;j++)
            {
                var dir=Quaternion.AngleAxis(6*j,X)*Y;
                var p=new Vector3(4.58f,1.96f,-.38f);
                Rod(p+dir*.361f,p+dir*(j%5==0?.31f:.34f),j%5==0?.008f:.003f,Ink,-1,4);
            }
            Rod(new(4.57f,1.96f,-.38f),new(4.57f,2.12f,-.61f),.009f,Ink);
            Rod(new(4.565f,1.96f,-.38f),new(4.565f,2.054f,-.226f),.014f,Ink);
        }
    }
}



