using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEngine;

namespace Vortex.Buddy
{
    internal static class BuddyFinish
    {
        static readonly Dictionary<string,Material> surfaces=new Dictionary<string,Material>();
        internal static Material Get(string key)=>surfaces[key];
        internal static Material[] Walls, Cover;
        static Texture2D Map(BinaryReader r,int n,string label,bool linear){
            var tex=new Texture2D(n,n,TextureFormat.RGBA32,true,linear){
                name="Buddy "+label,filterMode=FilterMode.Trilinear,anisoLevel=4,
                wrapMode=TextureWrapMode.Repeat,hideFlags=HideFlags.DontUnloadUnusedAsset};
            // Only mip 0 is baked. Unity generates the smaller levels on Apply.
            var pixels=r.ReadBytes(4*n*n);
            if(pixels.Length!=4*n*n)throw new EndOfStreamException(label);
            tex.SetPixelData(pixels,0);
            tex.Apply(true,true);
            return tex;
        }
        static Material Panel(Material source,string name,Color tint,float gloss){
            var m=new Material(source){name="Buddy "+name};
            m.SetColor("_BaseColor",tint);
            m.SetFloat("_Smoothness",gloss);
            m.SetFloat("_BumpScale",.7f);
            m.SetFloat("_OcclusionStrength",.77f);
            m.SetFloat("_AlphaClip",0);
            m.DisableKeyword("_ALPHATEST_ON");
            m.DisableKeyword("_EMISSION");
            m.SetTextureScale("_BaseMap",Vector2.one);
            m.SetTextureOffset("_BaseMap",Vector2.zero);
            return m;
        }
        internal static void Prepare(Transform root){
            if(Walls!=null && Walls[0])return;
            var native=root.GetComponentsInChildren<MeshRenderer>(true).SelectMany(r=>r.sharedMaterials)
                .FirstOrDefault(m=>m && m.name.StartsWith("jet_mechanical",StringComparison.Ordinal) && m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap"));
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            using(var stream=typeof(BuddyFinish).Assembly.GetManifestResourceStream("BuddyFinish.bin"))
            using(var data=new DeflateStream(stream,CompressionMode.Decompress))
            using(var reader=new BinaryReader(data)){
                int count=reader.ReadInt32();
                for(int i=0;i<count;i++){
                    string key=reader.ReadString();
                    int n=reader.ReadInt32();
                    var mat=new Material(shader){name="Buddy "+key};
                    mat.SetTexture("_BaseMap",Map(reader,n,key+" albedo",false));
                    mat.SetTexture("_BumpMap",Map(reader,n,key+" normal",true));
                    var packed=Map(reader,n,key+" M/AO/S",true);
                    mat.SetTexture("_MetallicGlossMap",packed);
                    mat.SetTexture("_OcclusionMap",packed);
                    mat.SetFloat("_Smoothness",1);
                    mat.SetFloat("_Metallic",1);
                    mat.SetFloat("_BumpScale",.76f);
                    mat.EnableKeyword("_NORMALMAP");
                    mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                    mat.EnableKeyword("_OCCLUSIONMAP");
                    surfaces[key]=mat;
                }
            }
            if(!native || native.GetTexture("_BaseMap").width!=2048 || native.GetTexture("_BaseMap").height!=2048){
                Debug.LogWarning("[Buddy] Unknown mechanical atlas. Using local finishes.");
                Cover=Walls=new[]{Get("Shell"),Get("Seal"),Get("Seal"),Get("Steel")};return;
            }
            var lip=Panel(native,"sealed rim",new Color(.54f,.59f,.62f),.36f);
            var wall=Panel(native,"formed sides",new Color(.37f,.415f,.45f),.32f);
            var bed=Panel(native,"service tray",new Color(.315f,.36f,.40f),.28f);
            var web=Panel(native,"door web",new Color(.31f,.355f,.39f),.3f);
            Walls=new[]{lip,wall,bed,Get("Steel")};
            Cover=new[]{lip,wall,web,Get("Steel")};
            Debug.Log("[Buddy] Port uses "+native.name+" / "+native.GetTexture("_BaseMap").name);
        }
    }
}
