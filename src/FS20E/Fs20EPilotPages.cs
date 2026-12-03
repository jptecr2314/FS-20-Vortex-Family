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
    void Framed(int x,int y,int w,int h,string text,int size=18,Color32? color=null)
    {c.Box(x,y,w,h,color??Dim);c.Text(x+7,y+3,text,size,color??Green);}

    void Tape(bool speed,float value,bool metric)
    {
        int l=speed?179:1218,r=speed?270:1281,axis=speed?259:1220,dir=speed?-1:1;
        int step=speed?(metric?50:20):(metric?200:500);const int mid=393;
        c.Clip(l,278,r-l+1,198);c.Text(speed?184:1230,279,speed?"SPD":"ALT",22,Green);
        c.Text(speed?184:1230,302,speed?(metric?"KM/H":"KT"):(metric?"M MSL":"FT MSL"),14,Dim);
        c.Clip(l,326,r-l+1,150);c.Line(axis,326,axis,474,Dim);
        int first=Mathf.FloorToInt(value/step)-3;
        for(int n=first;n<=first+6;n++)
        {
            int v=n*step;if(speed&&v<0)continue;int y=mid-Mathf.RoundToInt((v-value)*27f/step);
            c.Line(axis,y,axis+dir*16,y,Dim);c.Line(axis,y-13.5f,axis+dir*7,y-13.5f,Rule);
            c.Text(speed?axis-22:axis+20,y-8,v.ToString(),18,Dim,speed?2:0);
        }
        c.Fill(l,mid-13,r-l,28,Black);c.Box(l,mid-13,r-l,28,Green);
        c.Text((l+r)/2,mid-10,Num(value),27,White,1);c.Clip();
    }
    void Tactical(Aircraft craft,string clock)
    {
        c.Clip(166,157,1118,319);
        string[] labels={"TAC","RADAR","STORES","SYS"};
        for(int i=0;i<4;i++)Framed(238,165+i*35,73,26,labels[i],17,i==1&&!radarOn?Amber:Green);
        c.Box(321,157,329,319,Rule);c.Text(334,162,"TSD / "+(radarOn?"RADAR":"STBY"),16,Green);
        c.Text(640,162,Deg(heading),16,Dim,2);
        c.Clip(659,157,132,319);
        c.Text(725,162,string.IsNullOrWhiteSpace(clock)?"--:--:--":clock.Trim(),22,Green,1);
        Framed(660,189,129,32,safe?"SMS SAFE":"SMS ARMED",18,safe?Dim:Green);
        Framed(660,233,129,53,"RA "+Num(craft.radarAlt)+" M",17);
        c.Text(667,263,"M "+Num(craft.speed/LevelInfo.GetSpeedOfSound(craft.GlobalPosition().y),"0.00"),17,Dim);
        var names=new[]{"ACFT","FCS","RDR","PWR","ENG"};
        var state=new[]{damaged?"CHECK":"OK",fcs?(assisted?"AUTO":"MAN"):"FAIL",radarOn?"ON":radarFitted?"OFF":"N/A",Num(charge*100)+"%",fire.Any(f=>f)?"FIRE":operable.All(v=>v)?"OK":"FAIL"};
        for(int i=0;i<5;i++)
        {
            int y=296+i*31;c.Box(660,y,129,31,Rule);c.Text(667,y+5,names[i],18,Green);
            c.Text(781,y+5,state[i],18,state[i]=="FAIL"||state[i]=="FIRE"?Red:state[i]=="CHECK"?Amber:Green,2);
        }
        c.Clip(800,158,411,318);c.Text(807,161,"STORES",20,Green);
        c.Line(800,358,1210,358,Dim);c.Line(905,358,905,474,Rule);c.Line(1053,358,1053,474,Rule);c.Line(1112,358,1112,474,Rule);
        c.Text(810,366,"FUEL KG",17,Green);
        c.Text(810,397,"INT",14,Dim);c.Text(898,397,Num(Mathf.Max(0,fuel-external)),16,White,2);
        c.Text(810,421,"EXT",14,Dim);c.Text(898,421,Num(external),16,White,2);
        c.Text(810,446,"TOT",14,Green);c.Text(898,446,Num(fuel),16,White,2);
        c.Text(916,366,"ENG / RPM",17,Green);
        for(int i=0;i<2;i++)Gauge(943+72*i,428,27,rpm[i],19,i==0?"L":"R");
        c.Text(1082,366,"THR",16,Green,1);
        for(int i=0;i<2;i++)
        {
            int x=1065+24*i;c.Box(x,390,12,63,Dim);c.Fill(x+2,451-Mathf.RoundToInt(Mathf.Clamp01(jetsRatio[i])*59),8,Mathf.RoundToInt(Mathf.Clamp01(jetsRatio[i])*59),Green);
            c.Text(x+6,456,i==0?"L":"R",14,Dim,1);
        }
        Framed(1119,367,88,27,"CAUT "+caution,16,caution>0?Amber:Dim);
        Framed(1119,402,88,27,"ADV "+advisory,16,advisory>0?Amber:Dim);
        c.Text(1122,449,"CM "+Num(cm*100)+"%",15,Green);c.Clip();
    }
    readonly float[] jetsRatio=new float[2];
    void Gauge(int x,int y,int radius,float ratio,int size,string title)
    {
        c.Text(x,y-radius-24,title,17,Green,1);c.Arc(x,y,radius,-130,130,Rule,5);
        if(float.IsFinite(ratio))c.Arc(x,y,radius,-130,-130+260*Mathf.Clamp01(ratio),Green,5);
        if(radius>40)c.Text(x,y-29,"RPM",16,Dim,1);
        c.Text(x,y-(radius>40?6:12),Num(ratio*100)+"%",size,White,1);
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
        c.Text(232,566,"NAV",29,Green);c.Text(680,573,"HSI / MAP",19,Dim,2);c.Line(226,592,687,592,Dim);
        Framed(223,605,99,25,"HDG "+Deg(heading),17);Framed(394,605,89,25,"CRS "+(float.IsFinite(course)?Deg(course):"---"),16);
        const int cx=352,cy=748,r=104;c.Arc(cx,cy,r,0,360,Dim);
        for(int deg=0;deg<360;deg+=10)
        {
            var p=Polar(cx,cy,r,deg-heading);var q=Polar(cx,cy,r-(deg%30==0?10:5),deg-heading);
            c.Line(p.x,p.y,q.x,q.y,Dim);
            if(deg%30==0)
            {
                var label=Polar(cx,cy,r-22,deg-heading);
                c.Text((int)label.x,(int)label.y-9,deg%90==0?Cardinal(deg):(deg/10).ToString("00"),19,deg%90==0?White:Dim,1);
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
        c.Text(227,888,"BRG "+(float.IsFinite(bearing)?Deg(bearing):"---"),17,Green);
        c.Text(380,888,Num(range,"0.0")+(metric?" KM":" NM"),17,White);
        c.Text(684,888,"ETE "+time,17,Green,2);
        string name=(field?.SavedAirbase?.DisplayName??"NO FRIENDLY AIRFIELD").ToUpperInvariant();
        int size=17;while(size>12&&c.Width(name,size)>455)size--;
        c.Text(227,915,name,size,Dim);c.Clip();
    }
    void DrawMap(Aircraft craft,Airbase field,Airbase[] fields,bool metric)
    {
        const int x=497,y=602,w=190,h=269;float range=metric?10000:9260;
        c.Clip(x,y,w,h);var position=craft.transform.GlobalPosition();
        if(map.Texture)
        {
            var uv=new Rect((position.x-range)/map.Size.x+.5f,(position.z-range*h/w)/map.Size.y+.5f,2*range/map.Size.x,2*range*h/w/map.Size.y);
            c.Picture(map.Texture,uv,x,y,w,h,Green);
        }
        else c.Text(x+w/2,y+h/2,"MAP N/A",17,Dim,1);
        for(int n=1;n<4;n++){c.Line(x+n*w/4f,y,x+n*w/4f,y+h,Rule,.5f);c.Line(x,y+n*h/4f,x+w,y+n*h/4f,Rule,.5f);}
        Vector2 Project(Vector3 p){var d=p-craft.transform.position;return new Vector2(x+w/2f+d.x*w/(2*range),y+h/2f-d.z*w/(2*range));}
        var runway=field?field.GetLandingRunway():null;
        if(runway?.Start)
        {
            var target=Project(runway.Start.position);c.Line(x+w/2f,y+h/2f,target.x,target.y,Magenta,1.5f);
            c.Line(target.x-5,target.y,target.x,target.y-6,Magenta);c.Line(target.x,target.y-6,target.x+5,target.y,Magenta);
            c.Line(target.x+5,target.y,target.x,target.y+6,Magenta);c.Line(target.x,target.y+6,target.x-5,target.y,Magenta);
        }
        foreach(var f in fields)
        {
            if(!f||f.disabled||f.CurrentHQ!=craft.NetworkHQ)continue;var rw=f.GetLandingRunway();if(rw?.Start==null)continue;
            var p=Project(rw.Start.position);c.Line(p.x-3,p.y+4,p.x,p.y-4,Dim);c.Line(p.x,p.y-4,p.x+3,p.y+4,Dim);c.Line(p.x-3,p.y+4,p.x+3,p.y+4,Dim);
        }
        Ownship(x+w/2f,y+h/2f,heading,Green,.8f);c.Fill(x+w-58,y+5,54,22,Black);c.Text(x+w-6,y+7,metric?"10 KM":"5 NM",16,White,2);
        c.Text(x+7,y+7,"N",17,Dim);
    }
    void Engine(Aircraft craft)
    {
        c.Clip(747,558,490,380);c.Text(760,566,"ENGINE / SYSTEMS",27,Green);c.Text(1226,574,"LIVE",17,Dim,2);
        c.Line(758,592,1227,592,Dim);c.Line(1030,599,1030,819,Rule);c.Line(894,599,894,819,Rule);
        for(int i=0;i<2;i++)
        {
            int x=826+136*i;Gauge(x,675,46,rpm[i],28,i==0?"ENG L":"ENG R");
            var labels=new[]{"THR","FF","COND"};var values=new[]{Num(thrust[i],"0.0")+" KN",Num(flow[i])+" KG/H",Num(condition[i]*100,"0.0")+"%"};
            for(int row=0;row<3;row++)
            {
                int y=733+row*24;c.Line(x-60,y-5,x+60,y-5,Rule);c.Text(x-61,y,labels[row],16,Green);c.Text(x+60,y,values[row],16,White,2);
            }
            c.Text(x,806,fire[i]?"FIRE":!operable[i]?"FAILED":condition[i]<.99f?"DEGRADED":craft.Ignition?"NOMINAL":"OFF",16,fire[i]?Red:!operable[i]||condition[i]<.99f?Amber:Dim,1);
        }
        c.Text(1042,607,"SYSTEM STATUS",19,Green);
        string[] name={"CAP","LOAD","RADAR","FCS","GEAR","BAY","CM"};
        string[] value={Num(charge*100)+"%",Num(load*100)+"%",radarOn?"ON":radarFitted?"OFF":"N/A",fcs?(assisted?"ASSIST":"MAN"):"FAIL",gearState,bay>.01f?Num(bay*100)+"%":"SHUT",Num(cm*100)+"%"};
        for(int i=0;i<name.Length;i++)
        {
            int y=637+i*24;c.Box(1040,y-2,188,24,Rule);c.Text(1045,y,name[i],17,Green);
            c.Text(1223,y,value[i],17,value[i]=="FAIL"||value[i]=="CHECK"?Amber:White,2);
        }
        c.Line(759,835,1227,835,Dim);c.Text(761,844,"FUEL KG",22,Green);
        c.Text(761,874,"INT "+Num(Mathf.Max(0,fuel-external)),17,White);c.Text(761,900,"EXT "+Num(external),17,Dim);
        c.Text(925,848,"FF "+Num(flow.Sum())+" KG/H",18,Green);
        c.Text(1225,848,Num(craft.GetFuelLevel()*100)+"%",18,White,2);
        c.Text(925,874,"TOT "+Num(fuel)+" KG",21,White);
        c.Box(924,907,302,15,Dim);int fill=Mathf.RoundToInt(298*Mathf.Clamp01(craft.GetFuelLevel()));
        c.Fill(926,909,fill,11,Green);for(int n=1;n<12;n++)c.Line(925+n*25,909,925+n*25,919,Rule,.7f);c.Clip();
    }
    void Configuration(float[] fold,float brake)
    {
        c.Clip(166,476,1117,36);bool down=gearState=="DOWN",up=gearState=="UP";
        c.Text(327,478,"GEAR",15,Dim);c.Text(327,495,gearState,14,down?Green:up?White:Amber);
        for(int i=0;i<3;i++)
        {
            float f=fold[i];bool safe=f<=.002f,stowed=f>=.998f;Color32 ink=float.IsNaN(f)||(!safe&&!stowed)?Amber:safe?Green:Dim;
            int x=411+62*i;c.Box(x,479,46,24,ink);if(safe)c.Fill(x+2,481,42,20,Green);
            c.Text(x+23,482,float.IsNaN(f)?"-":i==0?"L":i==1?"N":"R",20,safe?Black:ink,1);
            if(!safe&&!stowed&&!float.IsNaN(f))c.Line(x+2,501,x+43,481,Amber);
        }
        c.Text(830,482,"AIR BRK",21,Dim);Color32 color=brake>.005f?Amber:Green;
        for(int i=0;i<5;i++)if(i+.5f<=brake*5)c.Fill(969+15*i,486,8,8,color);else c.Box(969+15*i,486,8,8,Rule);
        c.Text(1152,479,float.IsNaN(brake)?"--":brake<.005f?"IN":brake>.995f?"OUT":Num(brake*100)+"%",27,color,2);c.Clip();
    }
    internal void Draw(Aircraft craft,Turbojet[] jets,Airbase field,Airbase[] fields,float[] folds,float brake,string clock)
    {
        Sample(craft,jets,field,folds,brake);for(int i=0;i<2;i++)jetsRatio[i]=jets[i]?jets[i].GetThrustRatio():0;
        bool metric=PlayerSettings.unitSystem==PlayerSettings.UnitSystem.Metric;
        c.Begin();c.Fill(0,0,W,H,Black);Tactical(craft,clock);
        Tape(true,craft.speed*(metric?3.6f:1.94384f),metric);Tape(false,craft.GlobalPosition().y*(metric?1:3.28084f),metric);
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
