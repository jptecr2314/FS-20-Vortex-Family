using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using static Fs20EPilotCanvas;

// Fixed TSD / STORES, HSI / MAP and ENG / SYSTEMS. Layout follows the owner's
// reference; readings follow Nuclear Option, never the reference's example data.
internal sealed class Fs20EPilotPages : IDisposable
{
    readonly Fs20EPilotCanvas c;
    readonly Fs20EPilotMap map;
    readonly float[] rpm=new float[2],thrust=new float[2],flow=new float[2],condition=new float[2];
    readonly bool[] operable=new bool[2],fire=new bool[2];
    const float FeetPerMeter = 3.28084f;
    static readonly Color32 EngineValue = new Color32(244, 255, 240, 255);
    static readonly CultureInfo Format=CultureInfo.InvariantCulture;
    static readonly AccessTools.FieldRef<Turbojet,bool> Operable=AccessTools.FieldRefAccess<Turbojet,bool>("operable");
    static readonly AccessTools.FieldRef<Turbojet,float> Condition=AccessTools.FieldRefAccess<Turbojet,float>("condition"),
        FuelMin=AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMin"),
        FuelMax=AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMax"),
        MinDensity=AccessTools.FieldRefAccess<Turbojet,float>("minDensity");
    static readonly AccessTools.FieldRef<Turbojet,JetNozzle[]> Nozzles=AccessTools.FieldRefAccess<Turbojet,JetNozzle[]>("nozzles");
    static readonly AccessTools.FieldRef<Aircraft,TargetDetector> Radar=AccessTools.FieldRefAccess<Aircraft,TargetDetector>("defaultRadar");
    static readonly AccessTools.FieldRef<BayDoor,float> DoorTravel=AccessTools.FieldRefAccess<BayDoor,float>("openAmount");
    Aircraft owner;
    BayDoor[] doors;
    CountermeasureManager countermeasures;
    List<GameObject> warnings;
    float fuel,external,charge,load,groundSpeed,heading,bearing,distance,course,bay,cm;
    bool radarOn,radarFitted,fcs,assisted,damaged,safe;
    int caution,advisory;
    string gearState;
    internal string MapName=>map.Name;
    internal Fs20EPilotPages(Fs20EPilotCanvas canvas){c=canvas;map=new Fs20EPilotMap();}
    static string Num(float value,string format="0")=>float.IsFinite(value)?value.ToString(format,Format):"--";
    static string Deg(float value)=>((Mathf.RoundToInt(value)%360+360)%360).ToString("000");
    static string Cardinal(int d)=>d==0?"N":d==90?"E":d==180?"S":"W";
    internal object Evidence()=>new {map=MapName,rpm=rpm.ToArray(),thrustKN=thrust.ToArray(),fuelFlowKgH=flow.ToArray(),
        condition=condition.ToArray(),fuelKg=fuel,externalFuelKg=external,powerCharge=charge,powerLoad=load,
        heading,bearing,distanceM=distance,course,groundSpeedMPS=groundSpeed,radarOn,fcs,assisted,caution,advisory,
        bayOpen=bay,gear=gearState,alternatePages=false,renderer="uGUI / native TMP SDF"};

    void Sample(Aircraft craft,Turbojet[] jets,Airbase field,float[] folds,float brake)
    {
        if(owner!=craft)
        {
            owner=craft;
            var roots=craft.GetAllParts().Where(p=>p).Select(p=>p.transform).Concat(new[]{craft.transform}).ToArray();
            doors=roots.SelectMany(p=>p.GetComponentsInChildren<BayDoor>(true)).Distinct().ToArray();
            countermeasures=AccessTools.Field(typeof(Aircraft),"countermeasureManager").GetValue(craft) as CountermeasureManager;
            var status=AccessTools.Field(typeof(Aircraft),"statusDisplay").GetValue(craft) as StatusDisplay;
            warnings=status?AccessTools.Field(typeof(StatusDisplay),"failureIndicators").GetValue(status) as List<GameObject>:null;
        }
        fuel=craft.GetFuelQuantity();external=0;
        foreach(var tank in craft.GetFuelTanks())if(tank&&tank.GetComponentInParent<Weapon>())external+=tank.GetLevel();
        var power=craft.GetPowerSupply();charge=power?power.GetCharge():float.NaN;load=power?power.GetPowerSupplied():float.NaN;
        for(int i=0;i<2;i++)
        {
            var engine=jets[i];rpm[i]=engine?engine.GetRPMRatio():float.NaN;
            thrust[i]=engine?engine.GetThrust()/1000f:float.NaN;condition[i]=engine?Condition(engine):float.NaN;
            operable[i]=engine&&Operable(engine);fire[i]=engine&&engine.engineFire;
            // Same base-fuel interpolation and nozzle additions as Turbojet.FixedUpdate.
            bool running=engine&&craft.Ignition&&operable[i]&&fuel>0&&craft.GetAirDensity()>MinDensity(engine);
            float consumption=running?Mathf.Lerp(FuelMin(engine),FuelMax(engine),engine.GetThrustRatio()):0;
            if(engine)foreach(var nozzle in Nozzles(engine)??new JetNozzle[0])if(nozzle)consumption+=nozzle.GetFuelConsumption();
            flow[i]=engine?Mathf.Max(0,consumption)*3600*Japensou.NuclearOption.VortexConventional.VortexConventionalPlugin.EngineFuelScale(craft):float.NaN;
        }
        heading=craft.transform.eulerAngles.y;groundSpeed=Vector3.ProjectOnPlane(craft.rb.velocity,Vector3.up).magnitude;
        var runway=field&&!field.disabled?field.GetLandingRunway():null;bearing=distance=course=float.NaN;
        if(runway!=null&&runway.Start)
        {
            Vector3 delta=runway.Start.position-craft.transform.position;
            distance=new Vector2(delta.x,delta.z).magnitude;bearing=Mathf.Repeat(Mathf.Atan2(delta.x,delta.z)*Mathf.Rad2Deg,360);
            course=runway.Start.eulerAngles.y;
        }
        var radar=Radar(craft);radarFitted=radar;radarOn=radar&&radar.IsOperational()&&radar.activated;
        var filter=craft.GetControlsFilter();fcs=filter&&filter.isActiveAndEnabled;assisted=craft.flightAssist;
        damaged=craft.GetAllParts().Any(p=>p&&p.IsDetached());
        safe=craft.weaponManager?.currentWeaponStation?.SafetyIsOn(craft)??true;
        bay=doors.Where(d=>d&&d.isActiveAndEnabled).Select(d=>Mathf.Clamp01(DoorTravel(d))).DefaultIfEmpty(0).Max();
        cm=countermeasures!=null?countermeasures.GetFlareAmmoProportion():float.NaN;
        caution=warnings?.Count(w=>w&&w.activeSelf)??0;
        if(caution==0&&(fire.Any(f=>f)||operable.Any(ok=>!ok)||fuel<1))caution=1;
        advisory=(brake>.01f?1:0)+(radarFitted&&!radarOn?1:0)+(fuel>0&&craft.GetFuelLevel()<.15f?1:0);
        bool down=Array.TrueForAll(folds,f=>f<=.002f),up=Array.TrueForAll(folds,f=>f>=.998f);
        gearState=Array.Exists(folds,float.IsNaN)?"CHECK":down?"DOWN":up?"UP":"TRANS";
    }
    void Framed(int x, int y, int width, int height, string text, int size, Color32? color = null)
    {
        c.Box(x, y, width, height, color ?? Dim);
        c.Text(x + 4, y + 1, width - 8, height - 2, text, size, color ?? Green, TextSide.Center);
    }

    void Readout(int x, int y, int width, int height, int labelWidth, string label, string value,
        int size, Color32 labelColor, Color32 valueColor, int? valueSize = null)
    {
        const int inset = 7, gap = 3;
        c.Text(x + inset, y, labelWidth - inset - gap, height, label, size, labelColor);
        c.Text(x + labelWidth + gap, y, width - labelWidth - gap - inset, height, value, valueSize ?? size, valueColor, TextSide.Right);
    }

    void Tape(bool speed, float value, bool metric)
    {
        int left = speed ? 179 : 1218, right = speed ? 270 : 1281;
        int axis = speed ? 259 : 1220, direction = speed ? -1 : 1;
        int step = speed ? (metric ? 50 : 20) : (metric ? 200 : 500);
        const int top = 326, bottom = 476, mid = 393;
        const int valueHeight = 28, valueTop = mid - valueHeight / 2, tickLabelHeight = 24;
        int headerWidth = (speed ? 232 : right - 4) - (left + 4);
        c.Clip(left, 278, right - left + 1, 198);
        c.Text(left + 4, 278, headerWidth, 24, speed ? "SPD" : "ALT", 22, Green, TextSide.Center);
        c.Text(left + 4, 302, headerWidth, 21, speed ? (metric ? "KM/H" : "KT") : (metric ? "M MSL" : "FT MSL"),
            14, Dim, TextSide.Center);

        c.Clip(left, top, right - left + 1, bottom - top);
        c.Line(axis, top, axis, bottom - 2, Dim);
        int labelLeft = speed ? left + 2 : axis + 20;
        int labelRight = speed ? axis - 22 : right - 2;
        int first = Mathf.FloorToInt(value / step) - 3;
        for (int n = first; n <= first + 6; n++)
        {
            int tickValue = n * step;
            if (speed && tickValue < 0) continue;
            int y = mid - Mathf.RoundToInt((tickValue - value) * 27f / step);
            c.Line(axis, y, axis + direction * 16, y, Dim);
            c.Line(axis, y - 13.5f, axis + direction * 7, y - 13.5f, Rule);

            int labelTop = y - tickLabelHeight / 2, labelBottom = labelTop + tickLabelHeight;
            bool outside = labelTop < top || labelBottom > bottom;
            bool crossesValue = labelTop <= valueTop + valueHeight && labelBottom >= valueTop;
            if (outside || crossesValue) continue;
            c.Text(labelLeft, labelTop, labelRight - labelLeft, tickLabelHeight, tickValue.ToString(), 18, Dim,
                speed ? TextSide.Right : TextSide.Left);
        }
        // Give the live value a stable layer above the pooled tick labels.
        c.Clip(left, valueTop, right - left + 1, valueHeight);
        c.Fill(left, valueTop, right - left, valueHeight, Black);
        c.Box(left, valueTop, right - left, valueHeight, Green);
        c.Text(left + 3, valueTop, right - left - 6, valueHeight, Num(value), 27, White, TextSide.Center);
        c.Clip();
    }
    void Tactical(Aircraft craft, string clock, string targetMode, bool metric)
    {
        c.Clip(166,157,1118,319);
        bool aar=Vortex.Buddy.BuddyScope.Showing(craft);
        string[] labels={"TAC",aar?"AAR":"RADAR","STORES","SYS"};
        for(int i=0;i<4;i++)Framed(238,165+i*35,73,26,labels[i],17,i==1&&!aar&&!radarOn?Amber:Green);
        c.Box(321,157,329,319,Rule);
        c.Text(334, 157, 245, 21, "TSD / " + (aar?"AAR":targetMode ?? (radarOn ? "RADAR" : "STBY")), 16, Green);
        c.Text(589, 157, 51, 21, Deg(heading), 16, Dim, TextSide.Right);
        c.Clip(659,157,132,319);
        c.Text(660, 157, 129, 32, string.IsNullOrWhiteSpace(clock) ? "--:--:--" : clock.Trim(), 22, Green, TextSide.Center);
        Framed(660,189,129,32,safe?"SMS SAFE":"SMS ARMED",18,safe?Dim:Green);
        c.Box(660,233,129,53,Dim);
        float radarAltitude = craft.radarAlt * (metric ? 1f : FeetPerMeter);
        Readout(660, 234, 129, 25, 36, "RA", Num(radarAltitude) + (metric ? " M" : " FT"), 17, Green, Green);
        Readout(660, 260, 129, 25, 36, "M", Num(craft.speed / LevelInfo.GetSpeedOfSound(craft.GlobalPosition().y), "0.00"),
            17, Dim, Dim);
        var names=new[]{"ACFT","FCS","RDR","PWR","ENG"};
        var state=new[]{damaged?"CHECK":"OK",fcs?(assisted?"AUTO":"MAN"):"FAIL",radarOn?"ON":radarFitted?"OFF":"N/A",Num(charge*100)+"%",fire.Any(f=>f)?"FIRE":operable.All(v=>v)?"OK":"FAIL"};
        for(int i=0;i<5;i++)
        {
            int y = 296 + i * 31;
            c.Box(660, y, 129, 31, Rule);
            var color = state[i] == "FAIL" || state[i] == "FIRE" ? Red : state[i] == "CHECK" ? Amber : Green;
            Readout(660, y, 129, 31, 61, names[i], state[i], 18, Green, color);
        }
        c.Clip(800,158,411,318);
        c.Text(819, 158, 373, 19, "STORES", 20, Green);
        c.Box(819,177,373,178,Rule);
        c.Line(819,275,1192,275,Rule);
        c.Line(800,358,1210,358,Dim);c.Line(905,358,905,474,Rule);c.Line(1053,358,1053,474,Rule);c.Line(1112,358,1112,474,Rule);
        c.Text(804, 359, 97, 22, "FUEL KG", 17, Green, TextSide.Center);
        Readout(803, 389, 102, 24, 42, "INT", Num(Mathf.Max(0, fuel - external)), 15, Dim, White);
        Readout(803, 413, 102, 24, 42, "EXT", Num(external), 15, Dim, White);
        Readout(803, 437, 102, 24, 42, "TOT", Num(fuel), 15, Green, White);
        c.Text(908, 359, 142, 22, "ENG / RPM", 17, Green, TextSide.Center);
        for(int i=0;i<2;i++)Gauge(943+72*i,428,27,rpm[i],19,i==0?"L":"R");
        c.Text(1053, 359, 59, 22, "THR", 16, Green, TextSide.Center);
        for(int i=0;i<2;i++)
        {
            int x=1065+24*i;c.Box(x,390,12,63,Dim);c.Fill(x+2,451-Mathf.RoundToInt(Mathf.Clamp01(jetsRatio[i])*59),8,Mathf.RoundToInt(Mathf.Clamp01(jetsRatio[i])*59),Green);
            c.Text(x - 3, 454, 18, 19, i == 0 ? "L" : "R", 14, Dim, TextSide.Center);
        }
        Framed(1119,367,88,27,"CAUT "+caution,16,caution>0?Amber:Dim);
        Framed(1119,402,88,27,"ADV "+advisory,16,advisory>0?Amber:Dim);
        c.Text(1119, 441, 88, 28, "CM " + Num(cm * 100) + "%", 15, Green, TextSide.Center);
        c.Clip();
    }
    readonly float[] jetsRatio=new float[2];
    void Gauge(int x,int y,int radius,float ratio,int size,string title)
    {
        bool large = radius > 40;
        int labelHeight = large ? 24 : 16;
        c.Text(x - radius, y - radius - labelHeight - 3, 2 * radius, labelHeight, title,
            large ? 17 : 15, Green, TextSide.Center);
        c.Arc(x,y,radius,-130,130,Rule,5);
        if(float.IsFinite(ratio))c.Arc(x,y,radius,-130,-130+260*Mathf.Clamp01(ratio),Green,5);
        if (large)
            c.Text(x - radius + 5, y - 32, 2 * radius - 10, 22, "RPM", 16, Dim, TextSide.Center);
        c.Text(x - radius + 5, y - (large ? 10 : 13), 2 * radius - 10, large ? 34 : 26,
            Num(ratio * 100) + "%", size, White, TextSide.Center);
    }
    void Ownship(float x,float y,float heading,Color32 ink,float scale=1)
    {
        var front=Polar(x,y,12*scale,heading);var left=Polar(x,y,9*scale,heading-145);var right=Polar(x,y,9*scale,heading+145);
        c.Line(front.x,front.y,left.x,left.y,ink,2);c.Line(left.x,left.y,x,y+2*scale,ink,2);
        c.Line(x,y+2*scale,right.x,right.y,ink,2);c.Line(right.x,right.y,front.x,front.y,ink,2);
    }
    void Nav(Aircraft craft,Airbase field,Airbase[] fields,bool metric)
    {
        c.Clip(215,558,482,380);
        c.Text(232, 558, 193, 34, "NAV", 29, Green);
        c.Text(430, 558, 250, 34, "HSI / MAP", 19, Dim, TextSide.Right);
        c.Line(226,592,687,592,Dim);
        Framed(223,605,99,25,"HDG "+Deg(heading),17);Framed(394,605,89,25,"CRS "+(float.IsFinite(course)?Deg(course):"---"),16);
        const int cx=352,cy=748,r=104;c.Arc(cx,cy,r,0,360,Dim);
        for(int deg=0;deg<360;deg+=10)
        {
            var p=Polar(cx,cy,r,deg-heading);var q=Polar(cx,cy,r-(deg%30==0?10:5),deg-heading);
            c.Line(p.x,p.y,q.x,q.y,Dim);
            if(deg%30==0)
            {
                var label=Polar(cx,cy,r-22,deg-heading);
                c.Text(label.x - 16, label.y - 11, 32, 22, deg % 90 == 0 ? Cardinal(deg) : (deg / 10).ToString("00"),
                    19, deg % 90 == 0 ? White : Dim, TextSide.Center);
            }
        }
        c.Line(cx-7,cy-r-12,cx,cy-r,White,2);c.Line(cx,cy-r,cx+7,cy-r-12,White,2);
        if(float.IsFinite(bearing))
        {
            var tip=Polar(cx,cy,r-8,bearing-heading);c.Line(cx,cy,tip.x,tip.y,Magenta,1.5f);
            var tail=Polar(cx,cy,r-20,bearing-heading);var n=(tip-tail).normalized;var side=new Vector2(-n.y,n.x)*5;
            c.Line(tail.x+side.x,tail.y+side.y,tip.x,tip.y,Magenta,1.5f);c.Line(tail.x-side.x,tail.y-side.y,tip.x,tip.y,Magenta,1.5f);
        }
        Ownship(cx,cy,0,Green,1.2f);
        Framed(223,843,99,25,"GS "+Num(groundSpeed*(metric?3.6f:1.94384f)),17);
        Framed(399,843,83,25,"BRG "+(float.IsFinite(bearing)?Deg(bearing):"---"),16);
        c.Line(492,600,492,872,Rule);
        DrawMap(craft,field,fields,metric);
        c.Clip(215,558,482,380);c.Line(225,879,687,879,Dim);
        float range=distance/(metric?1000:1852),ete=distance/Mathf.Max(1,groundSpeed);
        string time=!float.IsFinite(ete)||groundSpeed<1?"--:--":ete>5999?">99M":((int)ete/60).ToString("00")+":"+((int)ete%60).ToString("00");
        c.Text(227, 880, 144, 28, "BRG " + (float.IsFinite(bearing) ? Deg(bearing) : "---"), 17, Green);
        c.Text(371, 880, 169, 28, Num(range, "0.0") + (metric ? " KM" : " NM"), 17, White, TextSide.Center);
        c.Text(540, 880, 144, 28, "ETE " + time, 17, Green, TextSide.Right);
        string name=(field?.SavedAirbase?.DisplayName??"NO FRIENDLY AIRFIELD").ToUpperInvariant();
        c.Text(227, 908, 455, 25, name, 17, Dim);
        c.Clip();
    }
    void DrawMap(Aircraft craft,Airbase field,Airbase[] fields,bool metric)
    {
        const int x=497,y=602,w=190,h=269;float range=metric?10000:9260;
        c.Clip(x,y,w,h);var position=craft.transform.GlobalPosition();
        if(map.Texture)
        {
            var uv=new Rect((position.x-range)/map.Size.x+.5f,(position.z-range*h/w)/map.Size.y+.5f,2*range/map.Size.x,2*range*h/w/map.Size.y);
            c.Picture(map.Texture, uv, x, y, w, h, Color32.Lerp(Black, Green, .54f));
        }
        else c.Text(x, y, w, h, "MAP N/A", 17, Dim, TextSide.Center);
        for(int n=1;n<4;n++){c.Line(x+n*w/4f,y,x+n*w/4f,y+h,Rule,.5f);c.Line(x,y+n*h/4f,x+w,y+n*h/4f,Rule,.5f);}
        Vector2 Project(Vector3 p){var d=p-craft.transform.position;return new Vector2(x+w/2f+d.x*w/(2*range),y+h/2f-d.z*w/(2*range));}
        var runway=field?field.GetLandingRunway():null;
        if(runway?.Start)
        {
            var target = Project(runway.Start.position);
            c.Line(x + w / 2f, y + h / 2f, target.x, target.y, Magenta, 2.25f);
            c.Line(target.x - 5, target.y, target.x, target.y - 6, White, 1.7f);
            c.Line(target.x, target.y - 6, target.x + 5, target.y, White, 1.7f);
            c.Line(target.x + 5, target.y, target.x, target.y + 6, White, 1.7f);
            c.Line(target.x, target.y + 6, target.x - 5, target.y, White, 1.7f);
        }
        foreach(var f in fields)
        {
            if(!f||f.disabled||f.CurrentHQ!=craft.NetworkHQ)continue;var rw=f.GetLandingRunway();if(rw?.Start==null)continue;
            var p=Project(rw.Start.position);c.Line(p.x-3,p.y+4,p.x,p.y-4,Dim);c.Line(p.x,p.y-4,p.x+3,p.y+4,Dim);c.Line(p.x-3,p.y+4,p.x+3,p.y+4,Dim);
        }
        Ownship(x + w / 2f, y + h / 2f, heading, White, .8f);
        c.Fill(x+w-58,y+5,54,22,Black);
        c.Text(x + w - 58, y + 5, 54, 22, metric ? "10 KM" : "5 NM", 16, White, TextSide.Center);
        c.Text(x + 4, y + 5, 22, 22, "N", 17, Dim, TextSide.Center);
    }
    void Engine(Aircraft craft)
    {
        c.Clip(747,558,490,380);
        c.Text(760, 558, 356, 34, "ENGINE / SYSTEMS", 27, Green);
        c.Text(1116, 558, 110, 34, "LIVE", 17, Dim, TextSide.Right);
        c.Line(758,592,1227,592,Dim);c.Line(1030,599,1030,819,Rule);c.Line(894,599,894,819,Rule);
        for(int i=0;i<2;i++)
        {
            int x=826+136*i;Gauge(x,675,46,rpm[i],28,i==0?"ENG L":"ENG R");
            var labels=new[]{"THR","FF","COND"};var values=new[]{Num(thrust[i],"0.0")+" KN",Num(flow[i])+" KG/H",Num(condition[i]*100,"0.0")+"%"};
            for(int row=0;row<3;row++)
            {
                int y = 728 + row * 24;
                c.Line(x - 60, y, x + 60, y, Rule);
                Readout(x - 65, y + 1, 130, 23, 45, labels[row], values[row], 15, Green, EngineValue, 17);
            }
            string state = fire[i] ? "FIRE" : !operable[i] ? "FAILED" : condition[i] < .99f ? "DEGRADED" : craft.Ignition ? "NOMINAL" : "OFF";
            c.Text(x - 61, 800, 122, 22, state, 16,
                fire[i] ? Red : !operable[i] || condition[i] < .99f ? Amber : Dim, TextSide.Center);
        }
        c.Text(1040, 599, 188, 35, "SYSTEM STATUS", 19, Green, TextSide.Center);
        string[] name={"CAP","LOAD","RADAR","FCS","GEAR","BAY","CM"};
        string[] value={Num(charge*100)+"%",Num(load*100)+"%",radarOn?"ON":radarFitted?"OFF":"N/A",fcs?(assisted?"ASSIST":"MAN"):"FAIL",gearState,bay>.01f?Num(bay*100)+"%":"SHUT",Num(cm*100)+"%"};
        for(int i=0;i<name.Length;i++)
        {
            int y = 635 + i * 24;
            c.Box(1040, y, 188, 24, Rule);
            Readout(1040, y, 188, 24, 96, name[i], value[i], 17, Green,
                value[i] == "FAIL" || value[i] == "CHECK" ? Amber : White);
        }
        c.Line(759,835,1227,835,Dim);
        c.Text(761, 837, 145, 30, "FUEL KG", 22, Green);
        Readout(754, 867, 152, 26, 56, "INT", Num(Mathf.Max(0, fuel - external)), 17, White, White);
        Readout(754, 893, 152, 26, 56, "EXT", Num(external), 17, Dim, Dim);
        c.Text(925, 837, 230, 30, "FF " + Num(flow.Sum()) + " KG/H", 18, Green);
        c.Text(1160, 837, 65, 30, Num(craft.GetFuelLevel() * 100) + "%", 18, White, TextSide.Right);
        Readout(918, 867, 314, 36, 80, "TOT", Num(fuel) + " KG", 21, White, White);
        c.Box(924,907,302,15,Dim);int fill=Mathf.RoundToInt(298*Mathf.Clamp01(craft.GetFuelLevel()));
        c.Fill(926,909,fill,11,Green);for(int n=1;n<12;n++)c.Line(925+n*25,909,925+n*25,919,Rule,.7f);c.Clip();
    }
    void Configuration(float[] fold,float brake)
    {
        c.Clip(166,476,1117,36);bool down=gearState=="DOWN",up=gearState=="UP";
        c.Text(327, 476, 74, 16, "GEAR", 15, Dim);
        c.Text(327, 492, 74, 18, gearState, 14, down ? Green : up ? White : Amber);
        for(int i=0;i<3;i++)
        {
            float f=fold[i];bool safe=f<=.002f,stowed=f>=.998f;Color32 ink=float.IsNaN(f)||(!safe&&!stowed)?Amber:safe?Green:Dim;
            int x=411+62*i;c.Box(x,479,46,24,ink);if(safe)c.Fill(x+2,481,42,20,Green);
            c.Text(x + 2, 480, 42, 22, float.IsNaN(f) ? "-" : i == 0 ? "L" : i == 1 ? "N" : "R",
                20, safe ? Black : ink, TextSide.Center);
            if(!safe&&!stowed&&!float.IsNaN(f))c.Line(x+2,501,x+43,481,Amber);
        }
        c.Text(830, 476, 125, 28, "AIR BRK", 21, Dim);
        Color32 color=brake>.005f?Amber:Green;
        for(int i=0;i<5;i++)if(i+.5f<=brake*5)c.Fill(969+15*i,486,8,8,color);else c.Box(969+15*i,486,8,8,Rule);
        c.Text(1064, 476, 88, 28, float.IsNaN(brake) ? "--" : brake < .005f ? "IN" : brake > .995f ? "OUT" : Num(brake * 100) + "%",
            27, color, TextSide.Right);
        c.Clip();
    }
    internal void Draw(Aircraft craft,Turbojet[] jets,Airbase field,Airbase[] fields,float[] folds,float brake,string clock,string targetMode)
    {
        Sample(craft,jets,field,folds,brake);for(int i=0;i<2;i++)jetsRatio[i]=jets[i]?jets[i].GetThrustRatio():0;
        bool metric=PlayerSettings.unitSystem==PlayerSettings.UnitSystem.Metric;
        c.Begin();c.Fill(0,0,W,H,Black);Tactical(craft,clock,targetMode,metric);
        Tape(true,craft.speed*(metric?3.6f:1.94384f),metric);Tape(false,craft.GlobalPosition().y*(metric?1:FeetPerMeter),metric);
        Nav(craft,field,fields,metric);Engine(craft);Configuration(folds,brake);c.Commit();
    }
    public void Dispose()=>map.Dispose();
}

internal sealed class Fs20EPilotMap : IDisposable
{
    internal readonly Texture2D Texture;
    internal readonly Vector2 Size;
    internal readonly string Name;
    internal Fs20EPilotMap()
    {
        var settings=UnityEngine.Object.FindObjectOfType<MapSettings>();
        if(!settings||!settings.MapImage){Name="unavailable";return;}
        var sprite=settings.MapImage;var source=sprite.texture;var rect=sprite.textureRect;
        Size=settings.MapSize;Name=settings.name+" / "+sprite.name;
        const int side=1024;var previous=RenderTexture.active;
        var rt=RenderTexture.GetTemporary(side,side,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
        var copy=new Texture2D(side,side,TextureFormat.RGBA32,false,true);
        try
        {
            Graphics.Blit(source,rt,new Vector2(rect.width/source.width,rect.height/source.height),new Vector2(rect.x/source.width,rect.y/source.height));
            RenderTexture.active=rt;copy.ReadPixels(new Rect(0,0,side,side),0,0);copy.Apply();var pixels=copy.GetPixels32();
            var output=new Color32[pixels.Length];
            for(int y=0;y<side;y++)for(int x=0;x<side;x++)
            {
                int k=y*side+x;var p=pixels[k];float lum=(p.r*.25f+p.g*.6f+p.b*.15f)/255;
                var right=pixels[y*side+Mathf.Min(x+1,side-1)];var up=pixels[Mathf.Min(y+1,side-1)*side+x];
                float edge=(Mathf.Abs(p.r-right.r)+Mathf.Abs(p.g-right.g)+Mathf.Abs(p.b-right.b)+Mathf.Abs(p.r-up.r)+Mathf.Abs(p.g-up.g)+Mathf.Abs(p.b-up.b))/255f;
                byte tone=(byte)(255*Mathf.Clamp(.025f+lum*.13f+edge*.6f,0,.8f));output[k]=new Color32(tone,tone,tone,255);
            }
            Texture=new Texture2D(side,side,TextureFormat.RGBA32,true,true){name="FS-20E navigation / native mission map",filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp};
            Texture.SetPixels32(output);Texture.Apply(true,true);
        }
        finally {RenderTexture.active=previous;RenderTexture.ReleaseTemporary(rt);UnityEngine.Object.Destroy(copy);}
    }
    public void Dispose(){if(Texture)UnityEngine.Object.Destroy(Texture);}
}
