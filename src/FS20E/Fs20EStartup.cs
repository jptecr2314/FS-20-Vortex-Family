using System.Collections.Generic;
using HarmonyLib;
using Japensou.NuclearOption.VortexConventional;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static Fs20EPilotCanvas;

// Front-seat presentation only. The native player's boot coroutine is the
// clock for ignition, visor alignment, screen release and cancellation.
internal sealed class Fs20EStartup
{
    static readonly RectInt Aperture = new RectInt(166, 157, 1118, 781);
    static readonly AccessTools.FieldRef<BootHandler,bool> HudStarted =
        AccessTools.FieldRefAccess<BootHandler,bool>("hudStarted");

    readonly BootHandler handler;
    readonly TMP_Text title, console;
    readonly RawImage video;
    readonly string model;
    internal readonly CanvasGroup Reveal;
    readonly Texture2D face;
    Fs20EStartupWire wire;
    float start = -1, aligned = -1;
    string last = "", terminal = "";
    float lastPaint = -1;

    internal Fs20EStartup(BootHandler boot, TMP_Text heading, TMP_Text lines, RawImage video,
        List<GameObject> groups, Aircraft owner)
    {
        handler = boot;
        foreach (var page in groups)
            if (page && page.TryGetComponent<CanvasGroup>(out var cg)) { Reveal = cg; break; }
        title = heading;
        console = lines;
        this.video = video;
        model = owner.definition.jsonKey == Fs20EPlugin.Key ? "FS-20E" :
            owner.definition.jsonKey == Fs20EPlugin.ExKey ? "FS-20EX" : "E/F-20G";
        face = Fs20StoresMfd.TwinProfile;
    }

    internal bool Active => handler && handler.enabled && title && title.gameObject.activeSelf && console && video;
    internal float VisorTime => aligned < 0 ? -1 : Time.time - aligned;
    internal bool Waiting => Active && start < 0;
    // Record the native edges even in chase view, when no panel is rendered.
    internal bool Advance()
    {
        if (!Active) return false;
        bool first = start < 0 && video.gameObject.activeSelf;
        bool visor = aligned < 0 && HudStarted(handler);
        if (first) start = Time.time;
        if (visor) aligned = Time.time;
        return first || visor;
    }
    internal void Release(Fs20EPilotCanvas c) => c.ReleaseClip(Aperture);

    static float Ease(float value) => Mathf.SmoothStep(0, 1, Mathf.Clamp01(value));
    static void Center(Fs20EPilotCanvas c, int x, int y, int w, int h, string value, int size, Color32 color)
        => c.Text(x, y, w, h, value, size, color, TextSide.Center);

    internal float Draw(Fs20EPilotCanvas c, Aircraft craft, Turbojet[] jets)
    {
        float now = Time.time;
        if (lastPaint == now) return 0;
        float elapsed = start < 0 ? -1 : now - start;
        float progress = Mathf.Clamp01(elapsed / Mathf.Max(.1f, handler.bootSequenceTime));
        bool visor = aligned >= 0;
        lastPaint = now;
        c.Begin();
        c.Clip(Aperture.x, Aperture.y, Aperture.width, Aperture.height);
        // Keep the native OS build, local faction and actual equipment results.
        c.Box(228,166,992,36,White);
        c.Text(242,166,963,36,title.text,24,White);
        c.Line(722,215,722,458,Rule,2);
        DrawTerminal(c, elapsed, now);
        Inspect(c, elapsed, visor, progress);
        c.Line(227,466,1221,466,Dim);
        if (visor && Fs20EStrikeHud.Supports(craft.definition.jsonKey))
        {
            // The same two sweeps run on the helmet during visor acquisition.
            for (int i=0; i<2; ++i)
            {
                int x=881+i*222;
                int half=Mathf.RoundToInt(93*Fs20EStrikeHud.Sweep(VisorTime,i));
                c.Line(x-93,550,x+93,550,Rule,2);
                if (half>0) c.Line(x-half,550,x+half,550,Green,4);
            }
        }
        c.Text(238,472,238,31,elapsed < 0 ? "STANDBY" : "SYSTEM TEST",22,Green);
        if (elapsed >= 0)
        {
            c.Fill(462,483,Mathf.RoundToInt(530*progress),8,Green);
            c.Text(1003,472,205,31,visor ? "HUD / HMD" : "POWER",22,Green,TextSide.Right);
            if (elapsed > .12f) Engines(c, jets, elapsed - .12f);
            if (visor) Navigation(c, craft, now - aligned);
        }
        c.Commit();
        return elapsed < 0 ? .10f : .033f;
    }

    void DrawTerminal(Fs20EPilotCanvas c, float elapsed, float now)
    {
        if (elapsed < 0)
        {
            c.Text(241,221,460,39,console.text,25,White);
            if (now % 1 < .54f) c.Fill(242,269,14,4,Green);
            return;
        }
        // The native coroutine calls TMP.SetText(StringBuilder). Its backing
        // string can still be the idle prompt after a rebuild. Take the parsed
        // lines instead, including native loadout failures, in native order.
        if (console.havePropertiesChanged) console.ForceMeshUpdate();
        string raw = console.GetParsedText();
        if (!string.IsNullOrEmpty(raw) && raw != last && !raw.Contains("WAITING FOR THROTTLE"))
        {
            last = raw;
            var lines = raw.Replace("\r", "").Split('\n');
            int kept = 0;
            terminal = "";
            for (int i = lines.Length - 1; i >= 0 && kept < 8; --i)
            {
                if (string.IsNullOrWhiteSpace(lines[i]) || lines[i].Contains("——")) continue;
                string row = lines[i].TrimEnd().Replace("<","(");
                if (row.EndsWith(" NOK")) row = row.Substring(0,row.Length-3)+"<color=#"+ColorUtility.ToHtmlStringRGB(Amber)+">NOK</color>";
                else if (row.EndsWith(" OK")) row = row.Substring(0,row.Length-2)+"<color=#"+ColorUtility.ToHtmlStringRGB(Green)+">OK</color>";
                terminal = row + (kept > 0 ? "\n" + terminal : "");
                kept++;
            }
        }
        c.Text(241,215,466,239,terminal,23,White);
    }

    void Inspect(Fs20EPilotCanvas c, float elapsed, bool visor, float progress)
    {
        const int left=746, top=246, width=456, height=171;
        Center(c, left, 206, width, 36, model, 28, Green);
        if (elapsed < 0)
            c.Picture(face,new Rect(0,0,1,1),left,top,width,height,Dim);
        else
        {
            if (!wire) wire = c.MountWire(left,top,width,height);
            wire.Pose(progress);
        }
        for (int i=0;i<4;i++)
        {
            int x=i%2==0 ? left : left+width, y=i<2 ? top : top+height;
            c.Line(x,y,x+(i%2==0 ? 18 : -18),y,Dim,2);
            c.Line(x,y,x,y+(i<2 ? 14 : -14),Dim,2);
        }
        if (elapsed < 0) return;
        Center(c, left, 424, width, 31, !visor ? "AIRFRAME" : elapsed < 1.7f ? "VISOR ALIGN" : "DISPLAY BUS", 21, Green);
    }

    static void Engines(Fs20EPilotCanvas c, Turbojet[] jets, float t)
    {
        Center(c,751,572,482,42,"ENGINE START",28,Green);
        c.Line(770,620,1210,620,Dim);
        for (int i=0;i<2;i++)
        {
            var jet=jets[i];
            int x=881+222*i;
            float rpm=jet ? jet.GetRPMRatio() : 0;
            var color=!jet||jet.engineFire ? Red : Green;
            c.Arc(x,756,85,-135,135,Rule,5);
            float test=Ease((t-i*.12f)/.52f);
            float angle=-135+270*Mathf.Lerp(test,Mathf.Clamp01(rpm),Ease((t-.76f)/.45f));
            if (angle > -135) c.Arc(x,756,85,-135,angle,color,5);
            for(int n=0;n<=6;n++)
            {
                var a=Polar(x,756,90,-135+n*45);
                var b=Polar(x,756,99,-135+n*45);
                c.Line(a.x,a.y,b.x,b.y,Dim,2);
            }
            Center(c,x-67,711,134,30,i==0 ? "L" : "R",23,Dim);
            Center(c,x-73,745,146,49,jet ? (rpm*100).ToString("0") : "--",42,color);
        }
        Center(c,751,859,482,47,"RPM   %",25,Green);
    }

    static void Navigation(Fs20EPilotCanvas c, Aircraft craft, float t)
    {
        Center(c,215,572,482,42,"NAV ALIGN",28,Green);
        c.Line(236,620,676,620,Dim);
        float hdg=craft.transform.eulerAngles.y, sweep=Ease(t/1.4f);
        const int x=456, y=762;
        c.Arc(x,y,105,0,360,Rule,2);
        c.Arc(x,y,105,0,360*sweep,Green,3);
        for (int n=0;n<24;n++)
        {
            float a=n*15-hdg*sweep;
            var p=Polar(x,y,n%6==0?84:96,a);
            var q=Polar(x,y,105,a);
            c.Line(p.x,p.y,q.x,q.y,Dim,2);
            if (n%6==0)
            {
                var label=Polar(x,y,69,a);
                Center(c,(int)label.x-18,(int)label.y-16,36,32,"NESW"[n/6].ToString(),23,Green);
            }
        }
        c.Line(x-20,y+12,x,y-17,Green,3);
        c.Line(x,y-17,x+20,y+12,Green,3);
        c.Line(x,y-12,x,y+27,Green,3);
        Center(c,215,882,482,38,"HDG   "+(Mathf.RoundToInt(hdg)%360).ToString("000"),27,Green);
    }
}

// Lightweight rotating line model for the wide display. Stations in aircraft
// space follow the E's tandem canopy, canards, swept wing, twin ducts and fins.
// One UI mesh, independent of the aircraft's current LOD and damage colliders.
internal sealed class Fs20EStartupWire : MaskableGraphic
{
    // Half airframe: x outboard, y up, z towards the nose (metres).
    static readonly Vector3[] Stations = {
        new Vector3(0,-.3f,9.5f), new Vector3(.82f,.07f,7.34f), new Vector3(1.24f,.09f,5.59f),
        new Vector3(1.26f,.12f,3.64f), new Vector3(1.91f,0,1.0f), new Vector3(1.61f,.09f,-1.55f),
        new Vector3(1.15f,.15f,-4.04f), new Vector3(.95f,.08f,-5.24f), new Vector3(.05f,.08f,-5.24f),
        new Vector3(.46f,.77f,7.04f), new Vector3(.61f,1.03f,5.35f), new Vector3(.54f,.89f,3.54f),
        new Vector3(0,.84f,1.72f), new Vector3(0,.57f,-1.58f), new Vector3(0,.41f,-3.78f),
        new Vector3(2.61f,.04f,4.15f), new Vector3(2.61f,.04f,3.60f),
        new Vector3(3.21f,-.14f,-.37f), new Vector3(5.16f,-.15f,-1.93f), new Vector3(5.16f,-.20f,-3.83f),
        new Vector3(3.34f,-.20f,-4.45f), new Vector3(2.00f,-.19f,-5.03f), new Vector3(2.35f,-.06f,-3.47f),
        new Vector3(4.34f,-.16f,-3.42f), new Vector3(2.4f,1.76f,-5.02f), new Vector3(2.4f,1.68f,-5.69f),
        new Vector3(.99f,0,-6.03f), new Vector3(.87f,-.67f,-5.24f), new Vector3(.10f,-.67f,-5.24f),
        new Vector3(.60f,-1.19f,3.27f), new Vector3(.92f,-1.17f,-2.28f), new Vector3(0,-.88f,6.60f),
    };
    static readonly byte[] Edges = {
        0,1, 1,2, 2,3, 3,4, 4,5, 5,6, 6,7, 7,8,
        1,9, 9,10, 10,11, 11,12, 12,13, 13,14, 14,8,
        9,2, 2,10, 3,11, 4,12, 5,13, 6,14, 11,4, 12,5,
        2,15, 15,16, 16,3, 3,15,
        4,17, 17,18, 18,19, 19,20, 20,21, 21,6,
        17,5, 17,23, 18,23, 23,19, 23,20, 23,22, 22,21, 22,5, 22,6,
        6,24, 24,25, 25,26, 26,6, 6,25,
        7,27, 27,28, 28,8, 27,30, 30,29, 29,31, 0,31, 29,3, 29,4, 30,5
    };
    static readonly byte[] Bridges = {1,9,10,11,29,30,28};
    readonly Vector3[] points = new Vector3[Stations.Length*2];
    Quaternion view;
    float scan;

    internal void Pose(float fraction)
    {
        // Orbit a level model from above. Applying pitch in body space would
        // collapse both wings into one line twice per revolution.
        view = Quaternion.AngleAxis(27 + 8*Mathf.Sin(fraction*Mathf.PI), Vector3.right) *
               Quaternion.AngleAxis(-50 - 360*fraction, Vector3.up);
        scan = Mathf.Lerp(9.5f,-6,Mathf.Repeat(fraction*2,1));
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        int n = Stations.Length;
        for (int side=0; side<2; ++side)
        {
            int index=side*n;
            for (int i=0;i<n;i++)
            {
                var p=Stations[i];
                if (side==1) p.x=-p.x;
                p.z-=1.74f;
                var q=view*p;
                q.x=rectTransform.rect.width*.5f+q.x*16;
                q.y=-rectTransform.rect.height*.5f-7+q.y*16;
                points[index+i]=q;
            }
            for (int i=0;i<Edges.Length;i+=2)
            {
                int a=Edges[i], b=Edges[i+1];
                if (side==1 && Stations[a].x==0 && Stations[b].x==0) continue;
                Segment(vh,index+a,index+b);
            }
        }
        foreach (int id in Bridges) Segment(vh,id,id+n);
    }

    void Segment(VertexHelper vh,int a,int b)
    {
        Vector3 p=points[a],q=points[b];
        float depth=Mathf.InverseLerp(11,-11,p.z+q.z);
        float highlight=Mathf.Clamp01(1-Mathf.Abs((Stations[a%Stations.Length].z+Stations[b%Stations.Length].z)*.5f-scan)*.5f);
        var tint=Color32.Lerp(Dim,Green,depth);
        tint=Color32.Lerp(tint,White,highlight*.85f);
        tint.a=(byte)Mathf.Lerp(100,255,Mathf.Max(depth,highlight));
        var d=new Vector2(q.y-p.y,p.x-q.x).normalized;
        int first=vh.currentVertCount;
        for(int i=0;i<4;i++)
        {
            float sign=i<2?-1:1;
            var v=d*(sign*(i==0||i==3?1.57f:.63f));
            var ink=tint;
            if (i==0||i==3) ink.a=0;
            vh.AddVert((Vector2)p+v,ink,Vector2.zero);
            vh.AddVert((Vector2)q+v,ink,Vector2.zero);
            if(i==0)continue;
            int k=first+2*i;
            vh.AddTriangle(k-2,k-1,k);
            vh.AddTriangle(k,k-1,k+1);
        }
    }
}
