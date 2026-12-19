using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Retained uGUI and native SDF type, as in the Monarch and Courier instruments.
// One private camera composes all three permanent windows. No CPU font rasterizer
// or per-frame GPU readback belongs to the aircraft runtime.
internal sealed class Fs20EPilotCanvas : IDisposable
{
    internal const int W=1448,H=1086;
    internal static Color32 Black=new Color32(2,7,4,255),Rail=new Color32(8,22,12,255),
        Rule=new Color32(38,76,32,255),Dim=new Color32(104,172,75,255),
        Green=new Color32(140,255,89,255),White=new Color32(221,238,217,255),
        Amber=new Color32(255,183,48,255),Red=new Color32(255,75,40,255),
        Magenta=new Color32(213,98,217,255);
    internal readonly RenderTexture Texture;
    internal readonly string FontName;
    readonly TMP_FontAsset font;
    readonly int displayLayer;
    readonly GameObject rig;
    readonly Camera camera;
    readonly RectTransform root;
    RectTransform tacticalOverlay;
    internal Camera RenderCamera => camera;
    readonly Dictionary<RectInt,Group> groups=new Dictionary<RectInt,Group>();
    Group group;
    static int slot;
    bool disposed;
    sealed class Group
    {
        internal RectInt bounds;
        internal RectTransform root;
        internal readonly List<TMP_Text> text=new List<TMP_Text>();
        internal readonly List<Image> boxes=new List<Image>();
        internal readonly List<Fs20EPilotStroke> strokes=new List<Fs20EPilotStroke>();
        internal readonly List<RawImage> images=new List<RawImage>();
        internal int nt,nb,ns,ni;
        internal void Begin(){nt=nb=ns=ni=0;}
        internal void End()
        {
            for(int i=nt;i<text.Count;i++)text[i].gameObject.SetActive(false);
            for(int i=nb;i<boxes.Count;i++)boxes[i].gameObject.SetActive(false);
            for(int i=ns;i<strokes.Count;i++)strokes[i].gameObject.SetActive(false);
            for(int i=ni;i<images.Count;i++)images[i].gameObject.SetActive(false);
        }
    }
    internal Fs20EPilotCanvas(TMP_FontAsset source, int layer)
    {
        // Cold Front's URP renderer filters the old unused layer (30), even
        // with the camera mask set. Follow this cockpit's native UI canvas.
        displayLayer=layer;
        font=source;FontName=font.name;
        var theme=global::NuclearOption.UIStyleSystem.ThemeManager.Active?.ColorTheme;
        if(theme!=null)
        {
            Green=Opaque(theme.AllClear,Green);Amber=Opaque(theme.Warning,Amber);Red=Opaque(theme.Alert,Red);
            Dim=Color32.Lerp(Black,Green,.62f);Rule=Color32.Lerp(Black,Green,.27f);
        }
        rig=new GameObject("FS-20E fixed instrument compositor");
        var sheet=new GameObject("Three permanent windows",typeof(RectTransform),typeof(Canvas));
        sheet.layer=displayLayer;sheet.transform.SetParent(rig.transform,false);
        root=(RectTransform)sheet.transform;root.pivot=new Vector2(0,1);root.sizeDelta=new Vector2(W,H);
        root.position=new Vector3(20000,-20000,40000+20*(slot++%2048));
        var canvas=sheet.GetComponent<Canvas>();canvas.renderMode=RenderMode.WorldSpace;
        int units=TargetUnits();
        Texture=new RenderTexture(units*4,units*3,24,RenderTextureFormat.ARGB32)
        {name="FS-20E fixed MFDs / native SDF",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp,
            useMipMap=true,autoGenerateMips=true,antiAliasing=1};
        Texture.Create();
        var eye=new GameObject("FS-20E private instrument camera");eye.transform.SetParent(rig.transform,false);
        camera=eye.AddComponent<Camera>();eye.transform.position=root.position+new Vector3(W/2f,-H/2f,-5);
        camera.orthographic=true;camera.orthographicSize=H/2f;camera.nearClipPlane=.1f;camera.farClipPlane=10;
        camera.cullingMask=1<<displayLayer;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Black;
        camera.targetTexture=Texture;camera.aspect=(float)Texture.width/Texture.height;
        camera.ResetProjectionMatrix();camera.allowHDR=false;camera.allowMSAA=false;camera.enabled=false;
        canvas.worldCamera=camera;
        Clip();
    }
    static Color32 Opaque(Color color,Color32 fallback)=>color.r+color.g+color.b<.05f?fallback:(Color32)new Color(color.r,color.g,color.b,1);
    RectTransform Rect(string name,Transform parent)
    {
        var go=new GameObject(name,typeof(RectTransform));go.layer=displayLayer;go.transform.SetParent(parent,false);
        var r=(RectTransform)go.transform;r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1);return r;
    }
    void Place(RectTransform r,float x,float y,float w,float h)
    {
        r.anchoredPosition=new Vector2(x-group.bounds.x,-y+group.bounds.y);r.sizeDelta=new Vector2(w,h);
        if(!r.gameObject.activeSelf)r.gameObject.SetActive(true);
    }
    internal void Begin(){foreach(var g in groups.Values)g.Begin();Clip();}
    internal void Idle(){camera.enabled=false;}
    internal void Clip(int x=0,int y=0,int w=W,int h=H)
    {
        var bounds=new RectInt(x,y,w,h);
        if(!groups.TryGetValue(bounds,out group))
        {
            var r=Rect("Aperture "+bounds,root);r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(w,h);
            r.gameObject.AddComponent<RectMask2D>();group=new Group{bounds=bounds,root=r};groups.Add(bounds,group);
        }
    }
    // Temporary startup graphics use one fixed aperture. Drop their retained
    // objects on handover so regular flight never traverses the scan strokes.
    internal Fs20EStartupWire MountWire(int x, int y, int w, int h)
    {
        var rect = Rect("Strike Vortex self-test", group.root);
        rect.gameObject.AddComponent<CanvasRenderer>();
        Place(rect, x, y, w, h);
        var model = rect.gameObject.AddComponent<Fs20EStartupWire>();
        model.raycastTarget = false;
        return model;
    }

    internal void ReleaseClip(RectInt bounds)
    {
        if (!groups.TryGetValue(bounds, out var layer)) return;
        layer.root.gameObject.SetActive(false);
        UnityEngine.Object.Destroy(layer.root.gameObject);
        groups.Remove(bounds);
    }

    internal enum TextSide { Left, Center, Right }

    internal void Text(float x, float y, float width, float height, string value, int size, Color32 color,
        TextSide side = TextSide.Left)
    {
        int index = group.nt++;
        TMP_Text text;
        if (index < group.text.Count)
            text = group.text[index];
        else
        {
            var rect = Rect("Native instrument label", group.root);
            rect.gameObject.AddComponent<CanvasRenderer>();
            text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.enableWordWrapping = false;
            text.enableAutoSizing = true;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;
            text.enableKerning = false;
            group.text.Add(text);
        }

        Place(text.rectTransform, x, y, width, height);
        text.alignment = side == TextSide.Center ? TextAlignmentOptions.Midline :
            side == TextSide.Right ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
        text.fontSizeMin = size * .65f;
        text.fontSizeMax = size;
        text.color = color;
        if (text.text != value) text.text = value;
    }

    internal void Fill(int x,int y,int w,int h,Color32 color)
    {
        int index=group.nb++;Image image;
        if(index<group.boxes.Count)image=group.boxes[index];
        else {var r=Rect("Instrument fill",group.root);r.gameObject.AddComponent<CanvasRenderer>();image=r.gameObject.AddComponent<Image>();image.raycastTarget=false;group.boxes.Add(image);}
        Place(image.rectTransform,x,y,Mathf.Max(0,w),Mathf.Max(0,h));image.color=color;
    }
    internal void Picture(Texture texture,Rect uv,int x,int y,int w,int h,Color tint)
    {
        int index=group.ni++;RawImage image;
        if(index<group.images.Count)image=group.images[index];
        else {var r=Rect("Native map image",group.root);r.gameObject.AddComponent<CanvasRenderer>();image=r.gameObject.AddComponent<RawImage>();image.raycastTarget=false;group.images.Add(image);}
        Place(image.rectTransform,x,y,w,h);image.texture=texture;image.uvRect=uv;image.color=tint;
        image.transform.SetAsFirstSibling();
    }
    Fs20EPilotStroke Stroke(Color32 color,float thickness)
    {
        int index=group.ns++;Fs20EPilotStroke stroke;
        if(index<group.strokes.Count)stroke=group.strokes[index];
        else {var r=Rect("Instrument vector",group.root);r.gameObject.AddComponent<CanvasRenderer>();stroke=r.gameObject.AddComponent<Fs20EPilotStroke>();stroke.raycastTarget=false;group.strokes.Add(stroke);}
        Place(stroke.rectTransform,group.bounds.x,group.bounds.y,group.bounds.width,group.bounds.height);
        stroke.color=color;stroke.Origin=new Vector2(group.bounds.x,group.bounds.y);stroke.Thickness=thickness;return stroke;
    }
    internal void Line(float x,float y,float u,float v,Color32 color,float thickness=1.25f)=>
        Stroke(color,thickness).Line(new Vector2(x,y),new Vector2(u,v));
    internal void Arc(float x,float y,float radius,float from,float to,Color32 color,float thickness=1.25f)=>
        Stroke(color,thickness).Arc(new Vector2(x,y),radius,from,to);
    internal static Vector2 Polar(float x,float y,float r,float angle)
    {float a=angle*Mathf.Deg2Rad;return new Vector2(x+Mathf.Sin(a)*r,y-Mathf.Cos(a)*r);}
    internal void Box(int x,int y,int w,int h,Color32 color)
    {Fill(x,y,w,1,color);Fill(x,y+h-1,w,1,color);Fill(x,y,1,h,color);Fill(x+w-1,y,1,h,color);}
    internal RectTransform AddTacticalOverlay(int layer)
    {
        tacticalOverlay = Rect("Native tactical graphics", root);
        tacticalOverlay.sizeDelta = root.sizeDelta;
        camera.cullingMask |= 1 << layer;
        return tacticalOverlay;
    }

    internal void RemoveTacticalOverlay()
    {
        if (tacticalOverlay)
        {
            tacticalOverlay.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(tacticalOverlay.gameObject);
            tacticalOverlay = null;
        }
        if (camera) camera.cullingMask = 1 << displayLayer;
    }

    // The physical glass and vector layout stay 1448 x 1086. A larger
    // offscreen camera can grow URP's shared reference size past the game
    // viewport, breaking the quarter-size cloud pass even after ejection.
    // Preserve the 4:3 projection and the old 1.5x ceiling on large screens.
    static int TargetUnits() => Math.Max(1,Math.Min(W*3/8,Math.Min(Screen.width/4,Screen.height/3)));

    void FitViewport()
    {
        int units=TargetUnits();
        if(Texture.width==units*4 && Texture.height==units*3)return;
        // Reuse the texture object referenced by the glass and tactical view.
        // The panel is redrawn immediately, including after a window resize.
        camera.targetTexture=null;
        Texture.Release();
        Texture.width=units*4;
        Texture.height=units*3;
        Texture.Create();
        camera.targetTexture=Texture;
    }

    internal void Commit()
    {
        foreach(var g in groups.Values)g.End();
        if (tacticalOverlay) tacticalOverlay.SetAsLastSibling();
        // The Monarch renders each instrument target explicitly. The offscreen
        // camera must also draw when a hidden/minimized game skips its normal
        // presentation pass. This remains GPU-only and runs at the panel's 10 Hz.
        FitViewport();
        Canvas.ForceUpdateCanvases();camera.Render();
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        if(camera){camera.enabled=false;camera.targetTexture=null;}
        if(Texture){Texture.Release();UnityEngine.Object.Destroy(Texture);}
        if(rig)UnityEngine.Object.Destroy(rig);
    }
}

internal sealed class Fs20EPilotStroke : MaskableGraphic
{
    internal Vector2 Origin;internal float Thickness;
    Vector2 a,b;float radius,from,to;bool curved;
    internal void Line(Vector2 p,Vector2 q){a=p;b=q;curved=false;SetVerticesDirty();}
    internal void Arc(Vector2 p,float r,float start,float end){a=p;radius=r;from=start;to=end;curved=true;SetVerticesDirty();}
    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();int count=curved?Mathf.Max(1,Mathf.CeilToInt(Mathf.Abs(to-from)/3f)):1;
        Vector2 previous=curved?Fs20EPilotCanvas.Polar(a.x,a.y,radius,from):a;
        for(int n=1;n<=count;n++)
        {
            Vector2 p=curved?Fs20EPilotCanvas.Polar(a.x,a.y,radius,Mathf.Lerp(from,to,(float)n/count)):b;
            var d=(p-previous).normalized;var normal=new Vector2(-d.y,d.x);float half=Thickness*.5f;
            Strip(vh,previous,p,normal,-half,half,color,color);
            var clear=(Color32)color;clear.a=0;
            Strip(vh,previous,p,normal,half,half+.75f,color,clear);
            Strip(vh,previous,p,normal,-half-.75f,-half,clear,color);previous=p;
        }
    }
    Vector2 Point(Vector2 p)=>new Vector2(p.x-Origin.x,Origin.y-p.y);
    void Strip(VertexHelper vh,Vector2 a,Vector2 b,Vector2 n,float inner,float outer,Color32 c1,Color32 c2)
    {
        int i=vh.currentVertCount;
        vh.AddVert(Point(a+n*inner),c1,Vector2.zero);vh.AddVert(Point(b+n*inner),c1,Vector2.zero);
        vh.AddVert(Point(b+n*outer),c2,Vector2.zero);vh.AddVert(Point(a+n*outer),c2,Vector2.zero);
        vh.AddTriangle(i,i+1,i+2);vh.AddTriangle(i+2,i+3,i);
    }
}
