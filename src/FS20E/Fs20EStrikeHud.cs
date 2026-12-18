using System;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine;

// Extra marks live under their native gauges so that the helmet's stencil,
// visor docking, independent gauge toggles and screen fallback all still apply.
internal sealed class Fs20EStrikeHud : MonoBehaviour
{
    enum Kind { Power, Alpha, Load }
    static readonly Color Amber = new Color(1f,.68f,.19f);
    static readonly AccessTools.FieldRef<Turbojet,JetNozzle[]> Outlets =
        AccessTools.FieldRefAccess<Turbojet,JetNozzle[]>("nozzles");
    Aircraft aircraft;
    Fs20EPilotPanel panel;
    Fs20EDifferentialThrust motors;
    TMP_Text reference, alert;
    Kind kind;
    Strip first, second;
    float threshold, splitTime;
    bool physical;

    internal static void Install(Harmony harmony)
    {
        void After(Type type, string method) => harmony.Patch(AccessTools.Method(type,"Initialize"),
            postfix:new HarmonyMethod(typeof(Fs20EStrikeHud),method));
        After(typeof(PhysicalThrottleGauge),nameof(Throttle3));
        After(typeof(ThrottleGauge),nameof(Throttle2));
        After(typeof(PhysicalAoADisplay),nameof(Alpha3));
        After(typeof(AoADisplay),nameof(Alpha2));
        After(typeof(PhysicalGIndicator),nameof(Load3));
        After(typeof(GIndicators),nameof(Load2));
    }
    static void Throttle3(PhysicalThrottleGauge __instance, Aircraft __0, TextMeshPro ___throttleLabel) =>
        Attach(__instance,__0,___throttleLabel,Kind.Power);
    static void Throttle2(ThrottleGauge __instance, Aircraft __0, TextMeshProUGUI ___throttleLabel) =>
        Attach(__instance,__0,___throttleLabel,Kind.Power);
    static void Alpha3(PhysicalAoADisplay __instance, Aircraft __0, TextMeshPro ___aoaText, float ___hornThreshold) =>
        Attach(__instance,__0,___aoaText,Kind.Alpha,___hornThreshold);
    static void Alpha2(AoADisplay __instance, Aircraft __0, TextMeshProUGUI ___AoAText, float ___hornThreshold) =>
        Attach(__instance,__0,___AoAText,Kind.Alpha,___hornThreshold);
    static void Load3(PhysicalGIndicator __instance, Aircraft __0, TextMeshPro ___gForceLabel) =>
        Attach(__instance,__0,___gForceLabel,Kind.Load);
    static void Load2(GIndicators __instance, Aircraft __0, TextMeshProUGUI ___gForceLabel) =>
        Attach(__instance,__0,___gForceLabel,Kind.Load);

    internal static bool Supports(string key) => key == Fs20EPlugin.Key || key == Fs20EPlugin.ExKey;

    static void Attach(Component app, Aircraft owner, TMP_Text source, Kind type, float limit=1)
    {
        var cue=app.GetComponent<Fs20EStrikeHud>();
        if (!owner || !owner.definition || !Supports(owner.definition.jsonKey) || !source)
        {
            if(cue) cue.enabled=false;
            return;
        }
        if(!cue) cue=app.gameObject.AddComponent<Fs20EStrikeHud>();
        cue.aircraft=owner;
        cue.panel=owner.GetComponent<Fs20EPilotPanel>();
        cue.motors=owner.GetComponent<Fs20EDifferentialThrust>();
        cue.kind=type;
        cue.threshold=Mathf.Max(1,limit);
        cue.physical=source is TextMeshPro;
        cue.reference=source;
        cue.enabled=true;
        cue.splitTime=0;
        if(cue.first==null) cue.Build();
    }

    // Offsets are measured in physical HUD units. 0.35's legacy canvas uses
    // ten pixels per unit; the throttle and AoA app roots sit at canvas zero.
    TMP_Text Label(string name, float x, float y, float size)
    {
        float u=physical?1:10;
        var go=new GameObject("Strike "+name,typeof(RectTransform));
        go.layer=reference.gameObject.layer;
        go.transform.SetParent(transform,false);
        TMP_Text t=physical ? (TMP_Text)go.AddComponent<TextMeshPro>() : go.AddComponent<TextMeshProUGUI>();
        t.rectTransform.sizeDelta=new Vector2(16,3)*u;
        t.transform.localPosition=new Vector3(x*u,y*u,physical?-.02f:0);
        t.font=reference.font;
        t.fontSharedMaterial=reference.fontSharedMaterial;
        t.fontSize=physical?size:size*u*.117f;
        t.alignment=TextAlignmentOptions.Center;
        t.textWrappingMode=TextWrappingModes.NoWrap;
        t.overflowMode=TextOverflowModes.Overflow;
        t.raycastTarget=false;
        t.enabled=false;
        return t;
    }

    void Build()
    {
        if(kind==Kind.Power)
        {
            float x=physical?12.3f:42.8f;
            first=new Strip(Label("L",x,0,16),physical,"L");
            second=new Strip(Label("R",x+3.2f,0,16),physical,"R");
            alert=Label("Caution",x+1.6f,-8.8f,16);
            alert.color=Amber;
        }
        else
        {
            float x=!physical && kind==Kind.Alpha ? -27.05f : -7.05f;
            float y=physical?0:kind==Kind.Alpha?-.5f:1.025f;
            first=new Strip(Label(kind.ToString(),x,y,16),physical,null);
        }
    }

    internal static float Sweep(float elapsed,int side)
    {
        float t=elapsed-1.55f-.14f*side;
        return Mathf.SmoothStep(0,1,t/.56f)*(1-Mathf.SmoothStep(0,1,(t-.64f)/.48f));
    }
    void OnDisable() => Hide();
    void Hide()
    {
        first?.Hide();
        second?.Hide();
        if(alert) alert.enabled=false;
        splitTime=0;
    }
    void LateUpdate()
    {
        if(!aircraft || aircraft.disabled || !reference || !reference.isActiveAndEnabled ||
            !CombatHUD.i || CombatHUD.i.aircraft!=aircraft || !GameManager.IsLocalAircraft(aircraft))
        {
            Hide();
            return;
        }
        float visor=panel?panel.VisorTime:float.PositiveInfinity;
        if(visor<0 || (physical && transform.localScale.x<.95f))
        {
            Hide();
            return;
        }
        if(kind==Kind.Power)
        {
            if(!motors){Hide();return;}
            var l=motors.Left;
            var r=motors.Right;
            bool lf=Fs20EDifferentialThrust.Failed(l), rf=Fs20EDifferentialThrust.Failed(r);
            float left=Read(first,l,lf,visor,0),right=Read(second,r,rf,visor,1);
            bool split=(lf || rf) && Mathf.Abs(left-right)>.12f;
            splitTime=split?splitTime+Time.deltaTime:0;
            alert.enabled=lf||rf;
            if(alert.enabled)
            {
                bool asym=splitTime>=.35f;
                string fault;
                if(lf&&rf) fault="L+R FAIL";
                else if(lf && l && l.engineFire) fault=asym?"L FIRE  ASYM":"L FIRE";
                else if(lf) fault=asym?"L OUT  ASYM":"L OUT";
                else if(r && r.engineFire) fault=asym?"R FIRE  ASYM":"R FIRE";
                else fault=asym?"R OUT  ASYM":"R OUT";
                if(alert.text!=fault) alert.text=fault;
            }
            return;
        }
        if(kind==Kind.Alpha && aircraft.cockpit && aircraft.cockpit.rb)
        {
            var v=aircraft.cockpit.transform.InverseTransformDirection(aircraft.cockpit.rb.linearVelocity);
            first.Signed(-Mathf.Atan2(v.y,v.z)*Mathf.Rad2Deg/threshold,reference.color);
        }
        else if(kind==Kind.Load && aircraft.pilots.Length>0 && aircraft.pilots[0])
        {
            float g=Vector3.Dot(aircraft.pilots[0].GetAccel()+Vector3.up,aircraft.transform.up);
            // A visual scale of two G per mark. It does not command the FCS.
            first.Signed(g/8,reference.color);
        }
        else first.Hide();
    }

    float Read(Strip strip,Turbojet jet,bool failed,float time,int side)
    {
        float thrust=0,max=0;
        if(jet)
        {
            var outlets=Outlets(jet);
            if(outlets!=null) foreach(var outlet in outlets)
                if(outlet){thrust+=outlet.GetTotalThrust();max+=outlet.GetMaxThrust();}
        }
        float dry=jet&&jet.maxThrust>0?jet.GetThrustRatio():0;
        float ab=max>0?thrust/max:0;
        float sweep=Sweep(time,side);
        strip.Power(dry,Fs20EDifferentialThrust.RunningHardware(jet)?ab:0,failed?0:sweep,failed?Amber:reference.color);
        return jet && jet.maxThrust>0 ? (dry*jet.maxThrust+thrust)/(jet.maxThrust+max) : 0;
    }

    // One native TMP mesh per scale. Reposition its own font's dashes at
    // render time, without installing a canvas, a camera or a custom shader.
    sealed class Strip
    {
        readonly TMP_Text text;
        readonly bool engine;
        readonly float unit;
        int count,boost,scan;
        Color color;
        internal Strip(TMP_Text t,bool physical,string side)
        {
            text=t;
            unit=physical?1:10;
            engine=side!=null;
            text.text=engine ? side+"AB-------------" : "---------";
            text.OnPreRenderText+=Arrange;
        }
        internal void Hide(){if(text)text.enabled=false;}
        internal void Signed(float value,Color tint)
        {
            // Keep direction apparent around 1 G and in shallow descents.
            // A small deadband avoids alternating marks near zero.
            int steps=Mathf.Abs(value)<.04f ? 0 : Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(value)*4),1,4);
            Update(value<0?-steps:steps,0,0,tint);
        }
        internal void Power(float dry,float ab,float sweep,Color tint) =>
            Update(Mathf.RoundToInt(Mathf.Clamp01(dry)*10),ab<.01f?0:Mathf.CeilToInt(Mathf.Clamp01(ab)*3),
                Mathf.RoundToInt(sweep*13),tint);
        void Update(int n,int b,int s,Color tint)
        {
            if(text.enabled && n==count && b==boost && s==scan && tint==color)return;
            count=n; boost=b; scan=s; color=tint;
            text.enabled=true;
            // The string is constant. SetVerticesDirty alone doesn't make
            // 3D TMP regenerate the glyphs or run OnPreRenderText again.
            text.havePropertiesChanged=true;
            text.ForceMeshUpdate();
        }

        void Arrange(TMP_TextInfo info)
        {
            for(int i=0;i<info.characterCount;i++)
            {
                var ch=info.characterInfo[i];
                if(!ch.isVisible) continue;
                var mesh=info.meshInfo[ch.materialReferenceIndex];
                var verts=mesh.vertices;
                int v=ch.vertexIndex;
                var center=(verts[v]+verts[v+2])*.5f;
                float x=0,y=0,width=1;
                Color ink=color;
                bool tick=true;
                if(!engine)
                {
                    int k=i-4;
                    x=k*.48f;
                    bool on=k==0 || (k*count>0 && Mathf.Abs(k)<=Mathf.Abs(count));
                    width=k==0?1.7f:on?1.30f:.7f;
                    if(!on) ink.a*=.37f;
                }
                else if(i<3)
                {
                    tick=false;
                    if(i==0) y=-6.4f;
                    else {x=i==1?-.43f:.43f;y=6.6f;ink=boost>0?Amber:Color.clear;}
                }
                else
                {
                    int k=i-2;
                    y=-5+(k-1)*.82f+(k>10?.4f:0);
                    bool hot=k>10;
                    bool lit=hot?k<=10+boost:k<=count;
                    width=k==10?3.1f:2.50f;
                    if(hot && lit) ink=Amber;
                    if(scan>0 && k==scan) {ink=Color.white;width=2.85f;}
                    else if(!lit) ink.a*=scan>=k?.68f:.31f;
                }
                for(int j=v;j<v+4;j++)
                {
                    Vector3 p=verts[j]-center;
                    if(tick) p=engine ? new Vector3(p.x*width,p.y*1.95f,0) : new Vector3(-p.y*1.5f,p.x*width,0);
                    verts[j]=p+new Vector3(x*unit,y*unit,0);
                    mesh.colors32[j]=ink;
                }
            }
        }
    }
}
