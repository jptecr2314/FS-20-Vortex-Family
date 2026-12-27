using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace JpT.NuclearOption.VortexConventional
{
    // The selector mixes legacy Text and TMP. Keep the definition plain for
    // clients without the glyph, and lay out one shared mark in local UI units.
    internal sealed class AnBadge : BaseMeshEffect
    {
        internal const string Name = "FQ-20AN";
        static Texture2D trefoil;
        RawImage mark;
        RectTransform tile;

        static Texture2D Symbol()
        {
            if (trefoil) return trefoil;
            const int n=128;
            var pixels = new Color32[n*n];
            for (int y=0;y<n;y++)
            for (int x=0;x<n;x++)
            {
                float u=(2*x+1-n)/(float)n, v=(2*y+1-n)/(float)n;
                float r=u*u+v*v;
                // Three 60 degree sectors with an open gap around the hub.
                bool ink = r<=.036f || (r>=.114f && r<=1 && Mathf.Sin(3*Mathf.Atan2(v,u))>=0);
                pixels[x+y*n]=new Color32(255,255,255,ink?(byte)255:(byte)0);
            }
            trefoil = new Texture2D(n,n,TextureFormat.RGBA32,true) {
                name="AN trefoil", wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Trilinear,
                hideFlags=HideFlags.HideAndDontSave
            };
            trefoil.SetPixels32(pixels);
            trefoil.Apply(true,true);
            return trefoil;
        }

        static RawImage Make(Graphic label)
        {
            var go=new GameObject("AN badge",typeof(RectTransform),typeof(CanvasRenderer),typeof(RawImage));
            var icon=go.GetComponent<RawImage>();
            icon.raycastTarget=false;
            icon.texture=Symbol();
            var rect=icon.rectTransform;
            rect.SetParent(label.rectTransform,false);
            rect.sizeDelta=Vector2.one*32;
            rect.localScale=Vector3.zero;
            return icon;
        }

        static void Place(RawImage image, float left, float centerY, float diameter, Color tint)
        {
            // Transform only. Do not schedule another graphic rebuild during text generation.
            var rect=image.rectTransform;
            rect.localPosition=new Vector3(left+diameter*.5f,centerY+diameter*.0335f,0);
            rect.localScale=new Vector3(diameter/32,diameter/32,1);
            image.canvasRenderer.SetColor(tint);
        }

        internal static void BindTile(Text label, RectTransform button)
        {
            if (!label || label.GetComponent<AnBadge>()) return;
            var badge=label.gameObject.AddComponent<AnBadge>();
            badge.tile=button;
            badge.mark=Make(label);
            label.SetVerticesDirty();
        }

        public override void ModifyMesh(VertexHelper mesh)
        {
            if(!IsActive() || !tile || !mark)return;
            int count=mesh.currentVertCount;
            mark.rectTransform.localScale=Vector3.zero;
            if(count==0 || ((Text)graphic).text!=Name)return;
            UIVertex v=default;
            Vector2 min=Vector2.positiveInfinity,max=Vector2.negativeInfinity;
            for(int i=0;i<count;i++){
                mesh.PopulateUIVertex(ref v,i);
                min=Vector2.Min(min,v.position);
                max=Vector2.Max(max,v.position);
            }
            float h=max.y-min.y, w=max.x-min.x;
            if(h<=0 || w<=0)return;
            var label=graphic.rectTransform;
            var box=tile.rect;
            var mid=label.InverseTransformPoint(tile.TransformPoint(box.center));
            var edge=label.InverseTransformPoint(tile.TransformPoint(new Vector3(box.xMax,box.center.y)));
            float diameter=h*1.09f, gap=h*.26f;
            float total=w+gap+diameter;
            float fit=Mathf.Min(1f,Mathf.Abs(edge.x-mid.x)*1.76f/total);
            float start=mid.x-total*fit*.5f, centerY=(min.y+max.y)*.5f;
            for(int i=0;i<count;i++){
                mesh.PopulateUIVertex(ref v,i);
                v.position.x=start+(v.position.x-min.x)*fit;
                v.position.y=centerY+(v.position.y-centerY)*fit;
                mesh.SetUIVertex(v,i);
            }
            Place(mark,start+(w+gap)*fit,centerY,diameter*fit,graphic.color);
        }

        internal static void BindTitle(TMP_Text title)
        {
            if(!title || title.transform.Find("AN badge"))return;
            var icon=Make(title);
            title.OnPreRenderText+=info=>{
                if (!icon)return;
                icon.rectTransform.localScale=Vector3.zero;
                if(title.text!=Name || info.characterCount!=Name.Length)return;
                var last=info.characterInfo[info.characterCount-1];
                if(!last.isVisible)return;
                float h=last.ascender-last.descender;
                if(h<=0)return;
                float size=h*.83f, gap=h*.22f;
                float shift=(size+gap)*.5f;
                for(int i=0;i<info.characterCount;i++){
                    var ch=info.characterInfo[i];
                    if(!ch.isVisible)continue;
                    var verts=info.meshInfo[ch.materialReferenceIndex].vertices;
                    for(int j=0;j<4;j++)verts[ch.vertexIndex+j].x-=shift;
                }
                Place(icon,last.xAdvance-shift+gap,(last.ascender+last.descender)*.5f,size,title.color);
            };
            title.SetVerticesDirty();
        }
    }
}
