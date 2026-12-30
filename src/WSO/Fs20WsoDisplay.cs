using Vortex.StrikeCrew.Networking;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Vortex.StrikeCrew
{
    /// <summary>Owns the local operator's instruments for the duration of one seat assignment.</summary>
    internal sealed partial class Fs20WsoDisplay : IDisposable
    {
        private const float KnotsPerMetrePerSecond = 1.9438445f;
        private const float FeetPerMetre = 3.28084f;
        internal const string PanelName = Fs20WsoCockpitGeometry.CameraPrefix + Fs20WsoCockpitGeometry.Face;
        private static readonly string[] PageNames = { "ATT / FLIGHT", "TSD / RADAR", "STORES", "ENG / SYSTEMS" };
        private static readonly string[] TabNames = { "FLT", "TAC", "STRS", "SYS" };
        private static readonly AccessTools.FieldRef<TacScreen, TextMeshProUGUI> TacticalClock =
            AccessTools.FieldRefAccess<TacScreen, TextMeshProUGUI>("timeDisplay");
        private readonly Aircraft aircraft;
        private readonly List<Object> resources = new List<Object>();
        private readonly int[] pages = { 0, 3 };
        private GameObject panel;
        private RearMfdCanvas canvas;
        private MeshFilter panelMesh;
        private MeshRenderer panelRenderer;
        private Mesh normalMesh, faultMesh;
        private Material[] normalMaterials, offMaterials;
        private UnitPart nose;
        private DisplayState shown;
        private float nextDraw;
        private int focusedScreen = -1, highlightedPage;
        private bool pageOpen;
        private bool disposed;
        private Fs20RearEjection ejection;

        private enum DisplayState { Live, Fault, Off }

        private readonly Turbojet[] jets;
        private readonly Countermeasure[] dispensers;

        private Fs20WsoDisplay(Aircraft aircraft)
        {
            this.aircraft = aircraft;
            // The two E engines live on attached parts, outside the donor engine list.
            var roots = aircraft.GetAllParts().Where(part => part).Select(part => part.transform)
                .Concat(new[] { aircraft.transform }).ToArray();
            jets = FindEngines(aircraft);
            dispensers = roots.SelectMany(t => t.GetComponentsInChildren<Countermeasure>(true)).Distinct()
                .Where(d => d && d.GetThreatTypes()?.Contains("IR") == true).ToArray();
        }

        internal static Turbojet[] FindEngines(Aircraft plane)
        {
            var roots = plane.GetAllParts().Where(part => part).Select(part => part.transform)
                .Concat(new[] {plane.transform});
            var engines = roots.SelectMany(t => t.GetComponentsInChildren<Turbojet>(true)).Distinct().ToArray();
            return new[] {engines.FirstOrDefault(j => j.name == "engine"), engines.FirstOrDefault(j => j.name == "engine_R")};
        }

        // The two pages read one coherent sample per frame. Never present a
        // replica's estimated thrust or expired values as live pilot readings.
        private readonly float[] rpm = new float[2], thrustKn = new float[2];
        private readonly bool[] fire = new bool[2];
        private float charge;

        private void ReadInstruments()
        {
            if (aircraft.LocalSim || GameManager.gameState != GameState.Multiplayer)
            {
                var bus = aircraft.GetPowerSupply();
                charge = bus ? bus.GetCharge() : float.NaN;
                for (int i = 0; i < 2; i++)
                {
                    var jet = jets[i];
                    rpm[i] = jet ? jet.GetRPMRatio() : float.NaN;
                    thrustKn[i] = jet ? jet.GetThrust()/1000f : float.NaN;
                    fire[i] = jet && jet.engineFire;
                }
                return;
            }
            var crew = Fs20Multicrew.Instance;
            Fs20CrewMessage sample = default;
            bool current = crew && crew.TryPanelSample(aircraft, out sample);
            charge = current && sample.Action <= 100 ? sample.Action*.01f : float.NaN;
            for (int i = 0; i < 2; i++)
            {
                uint packed = sample.Target >> (12*i);
                uint ratio = packed & 2047u;
                short force = unchecked((short)(sample.ExpectedTarget >> (16*i)));
                rpm[i] = current && ratio != 2047 ? ratio*.001f : float.NaN;
                thrustKn[i] = current && force != short.MinValue ? force*.1f : float.NaN;
                fire[i] = current && (packed & 2048u) != 0;
            }
        }

        internal int FlareCount()
        {
            int total = 0;
            foreach (var d in dispensers) if (d) total += Math.Max(0, d.ammo);
            return total;
        }

        internal static Fs20WsoDisplay Create(Aircraft aircraft, bool live = true)
        {
            var ejection = Fs20RearEjection.For(aircraft);
            if (ejection.Started) return null;
            var display = new Fs20WsoDisplay(aircraft);
            display.ejection = ejection;
            try
            {
                display.Load(live);
                if (live)
                {
                    ejection.Display = display;
                    display.Update();
                }
                return display;
            }
            catch (Exception error)
            {
                display.Dispose();
                Debug.LogWarning("FS-20 WSO display could not open: " + error.Message);
                return null;
            }
        }

        private void Load(bool live)
        {
            // Read the native damage owner from partLookup, which retains detached parts.
            nose = aircraft.GetAllParts().FirstOrDefault(part => part && part.name == "nose");
            BindGlass();
            if (!live) return;

            var tacticalScreen = aircraft.GetComponentInChildren<TacScreen>(true);
            if (!tacticalScreen && GameAssets.i && GameAssets.i.tacScreen)
                tacticalScreen = GameAssets.i.tacScreen.GetComponentInChildren<TacScreen>(true);
            var clock = tacticalScreen ? TacticalClock(tacticalScreen) : null;
            var font = clock && clock.font ? clock.font : TMP_Settings.defaultFontAsset;
            if (!font) throw new InvalidOperationException("The native instrument font is missing.");
            canvas = new RearMfdCanvas(font);
            var liveScreen = ScreenMaterial(offMaterials[0], canvas.Texture);
            normalMaterials = new[] {liveScreen, liveScreen, liveScreen};
            SetScreens(DisplayState.Live, normalMaterials, normalMesh);
        }

        // Only the material bindings belong to this session. The fixed deck
        // and display faces belong to the aircraft, including after ejection.
        private void BindGlass()
        {
            var screen = aircraft.cockpit.GetComponentsInChildren<MeshRenderer>(true)
                .Single(r => r.name == PanelName);
            var mesh = screen.GetComponent<MeshFilter>();
            if (!mesh || !mesh.sharedMesh || mesh.sharedMesh.subMeshCount != 3 || screen.sharedMaterials.Length != 3)
                throw new InvalidOperationException("Missing tandem display faces");
            panelRenderer = screen;
            panelMesh = mesh;
            normalMesh = mesh.sharedMesh;
            offMaterials = screen.sharedMaterials;
            panel = screen.gameObject;
            faultMesh = aircraft.GetComponent<Fs20EPilotPanel>()?.rearFailureLens;
            shown = DisplayState.Off;
        }

        private Material ScreenMaterial(Material source, Texture texture)
        {
            var material = new Material(source) { name = "FS-20 rear instrument screen" };
            resources.Add(material);
            SetScreenMap(material.HasProperty("_BaseMap") ? "_BaseMap" : "_MainTex");
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
            if (material.HasProperty("_EmissionMap"))
            {
                SetScreenMap("_EmissionMap");
                material.SetColor("_EmissionColor", new Color(.74f, .74f, .74f));
                material.EnableKeyword("_EMISSION");
            }
            return material;

            void SetScreenMap(string property)
            {
                material.SetTexture(property, texture);
                material.SetTextureScale(property, Vector2.one);
                material.SetTextureOffset(property, Vector2.zero);
            }
        }

        internal void Update()
        {
            if (disposed || !aircraft || !panel) return;
            if (shown == DisplayState.Off) return;
            if (aircraft.pilots.Length > 1 && aircraft.pilots[1] && aircraft.pilots[1].ejected)
            {
                PowerOff();
                return;
            }
            if (nose ? nose.IsDetached() : shown == DisplayState.Fault)
            {
                ShowNoseFault();
                return;
            }
            if (shown != DisplayState.Live)
            {
                SetScreens(DisplayState.Live, normalMaterials, normalMesh);
                nextDraw = 0f;
            }
            float now = Time.unscaledTime;
            if (now < nextDraw) return;
            nextDraw = now + .1f;
            ReadInstruments(); UpdateScope();
            canvas.Begin(); DrawOverview();
            for (int screen = 0; screen < pages.Length; screen++)
                DrawPage(screen, pages[screen]);

            canvas.Commit();
        }

        private void ShowNoseFault()
        {
            if (shown == DisplayState.Fault || !faultMesh || !GameAssets.i || !GameAssets.i.BSOD) return;
            SetScreens(DisplayState.Fault, new[]{GameAssets.i.BSOD}, faultMesh);
        }

        internal void PowerOff()
        {
            if (!disposed && panel && shown != DisplayState.Off)
                SetScreens(DisplayState.Off, offMaterials, normalMesh);
        }

        private void SetScreens(DisplayState state, Material[] materials, Mesh mesh)
        {
            panelMesh.sharedMesh = mesh;
            panelRenderer.sharedMaterials = materials;
            shown = state;
        }

        internal bool Interactive => !disposed && panel && shown == DisplayState.Live &&
            normalMesh && normalMesh.subMeshCount == 3 && normalMesh.GetIndexCount(2) > 0;

        internal void SetPage(int screen, int page)
        {
            if ((uint)screen >= pages.Length || (uint)page >= PageNames.Length || pages[screen] == page) return;
            pages[screen] = page;
            nextDraw = 0f;
        }

        internal void SetNavigation(int screen, int page, bool open)
        {
            if (focusedScreen == screen && highlightedPage == page && pageOpen == open) return;
            focusedScreen = screen;
            highlightedPage = page;
            pageOpen = open;
            nextDraw = 0f;
        }

        private static readonly int[] RangeKm = { 10, 20, 40, 80, 160 };
        private static readonly int[] RangeNm = { 5, 10, 20, 40, 80 };
        private static readonly RectInt RangePlus = new RectInt(10, 238, 92, 34);
        private static readonly RectInt RangeMinus = new RectInt(10, 279, 92, 34);
        private int rangeIndex = 2;
        private float externalKg;
        private readonly List<global::JpT.NuclearOption.Fs20EEscort.EscortPod> pods = new List<global::JpT.NuclearOption.Fs20EEscort.EscortPod>();
        private float nextPodCheck;
        private bool IsEscortVariant => aircraft.definition.jsonKey=="JP_EF20_G";
        private string TypeName => IsEscortVariant ? "E/F-20G" : aircraft.definition.jsonKey=="JP_FS20_EX" ? "FS-20EX" : "FS-20E";
        private string Gear => aircraft.gearState==LandingGear.GearState.LockedRetracted?"UP":aircraft.gearState==LandingGear.GearState.LockedExtended?"DOWN":"TRANSIT";
        private string Ecm => aircraft.GetECMIntensity() > .001f ? "ON" : Fs20WsoControls.CanUseCountermeasure(aircraft,Fs20WsoAction.JammerOn) ? "RDY" : "--";
        private string Flares => dispensers.Length==0?"--":FlareCount().ToString(CultureInfo.InvariantCulture);
        private string Cm(string key) => Fs20WsoView.DefenseName==key?"["+key+"]":key;
        private void Cell(int x,int y,int w,string name,string value,Color32? ink=null)
        {
            canvas.Box(x,y,w,30,canvas.Rule);
            int n=w*43/100;
            canvas.Text(x+4,y,n,30,name,16,canvas.Green);
            canvas.Text(x+n+5,y,w-n-10,30,value,18,ink??RearMfdCanvas.White,Right);
        }
        private void DrawOverview()
        {
            externalKg=0;
            foreach(var tank in aircraft.GetFuelTanks())
                if(tank&&tank.GetComponentInParent<Weapon>()) externalKg+=tank.GetLevel();
            if(IsEscortVariant && Time.unscaledTime>=nextPodCheck)
            {
                nextPodCheck=Time.unscaledTime+1;
                aircraft.GetComponentsInChildren(false,pods);
            }
            canvas.Screen(2);
            var station=aircraft.weaponManager ? aircraft.weaponManager.currentWeaponStation : null;
            bool safe=station==null||station.SafetyIsOn(aircraft);
            float alt=aircraft.GlobalPosition().y;
            Tape(5,true,"SPD",metricScope?"KM/H":"KT",aircraft.speed*(metricScope?3.6f:KnotsPerMetrePerSecond),metricScope?50:20,95);
            Tape(1020,false,"ALT",metricScope?"M MSL":"FT MSL",alt*(metricScope?1:FeetPerMetre),metricScope?200:500,95);
            canvas.Box(107,8,348,307,canvas.Rule);
            canvas.Text(126,12,225,26,"TSD / "+(RadarState()=="ON"?"RADAR":RadarState()),18,canvas.Green);
            canvas.Text(352,12,90,26,Bearing(heading),18,canvas.Dim,Right);
            DrawTactical(true);
            canvas.Text(116,284,115,27,scale+units,17,canvas.Green);
            canvas.Text(326,284,120,27,"TRK "+plots.Count,17,canvas.Green,Right);
            canvas.Text(461,8,165,31,TypeName,22,canvas.Green,Center);
            canvas.Box(465,43,156,31,safe?canvas.Dim:canvas.Amber);
            canvas.Text(466,43,154,31,safe?"SMS SAFE":"SMS ARMED",18,safe?canvas.Dim:canvas.Amber,Center);
            Cell(465,84,156,"RA",Number(aircraft.radarAlt*(metricScope?1:FeetPerMetre))+(metricScope?" M":" FT"));
            Cell(465,114,156,"M",Number(aircraft.speed/LevelInfo.GetSpeedOfSound(alt),"0.00"));
            Cell(465,151,156,"FCS",aircraft.flightAssist?"AUTO":"MAN");
            Cell(465,181,156,"RDR",RadarState(),RadarState()=="FAIL"?canvas.Red:canvas.Green);
            Cell(465,211,156,"PWR",Percent(charge));
            Cell(465,241,156,"ENG",fire[0]||fire[1]?"FIRE":!float.IsFinite(rpm[0]+rpm[1])?"--":aircraft.Ignition?"ON":"OFF",fire[0]||fire[1]?canvas.Red:canvas.Green);
            Cell(465,271,156,"GEAR",Gear);
            canvas.Text(639,9,250,28,"STORES",20,canvas.Green);
            canvas.Text(883,9,105,28,"WSO",17,canvas.Dim,Right);
            canvas.Box(633,39,374,143,canvas.Rule);
            canvas.Text(642,44,268,35,station?.WeaponInfo?station.WeaponInfo.weaponName.ToUpperInvariant():"NO STATION",21,RearMfdCanvas.White);
            canvas.Text(908,44,90,35,station?.GetAmmoReadout()??"--",24,canvas.Green,Right);
            canvas.Line(634,82,1006,82,canvas.Rule);
            canvas.Text(641,85,358,32,designation!=null&&designated?designated.unitName.ToUpperInvariant():designated?"TRACK LOST":"NO TARGET",20,designation!=null?canvas.Amber:canvas.Dim);
            var offset=designation!=null?designation.GetPosition()-aircraft.GlobalPosition():Vector3.zero;
            Cell(637,124,146,"BRG",designation!=null?Bearing(Mathf.Atan2(offset.x,offset.z)*Mathf.Rad2Deg):"--");
            Cell(787,124,214,"RNG",designation!=null?Number(offset.magnitude/distanceUnit,"0.0")+units:"--");
            canvas.Line(633,192,1007,192,canvas.Dim);
            canvas.Text(637,199,120,25,"FUEL KG",16,canvas.Green,Center);
            canvas.Text(637,231,120,34,Number(aircraft.GetFuelQuantity()),22,RearMfdCanvas.White,Center);
            canvas.Text(760,199,240,25,"ENG / RPM",16,canvas.Green,Center);
            for(int i=0;i<2;i++)Cell(760+i*122,232,120,i==0?"L":"R",Percent(rpm[i]),fire[i]?canvas.Red:canvas.Green);
            Cell(637,276,179,Fs20WsoView.DefenseName=="CHF"?"FLR [CHF]":Cm("FLR"),Flares);
            Cell(820,276,181,Cm("ECM"),Ecm);
            canvas.Text(641,314,335,27,designation!=null?"ALT  "+Number(designation.GetPosition().y*(metricScope?1:FeetPerMetre))+(metricScope?" M":" FT"):"",17,canvas.Green,Center);
        }
        internal static RectInt TabRect(int tab) => new RectInt(9,47+47*tab,94,39);
        private void DrawPage(int screen,int page)
        {
            canvas.Screen(screen);
            bool focus=screen==focusedScreen;
            canvas.Text(10,6,92,29,screen==0?"L":"R",18,focus?canvas.Green:canvas.Dim,Center);
            canvas.Text(119,5,295,30,PageNames[page],20,canvas.Green);
            canvas.Text(416,6,173,28,focus?(pageOpen?"ACTIVE":"SELECT"):TypeName,16,focus?canvas.Green:canvas.Dim,Right);
            canvas.Line(8,37,590,37,canvas.Rule);
            for(int i=0;i<4;i++)
            {
                var r=TabRect(i);
                bool cursor=focus&&!pageOpen&&i==highlightedPage;
                canvas.Box(r.x,r.y,r.width,r.height,cursor?canvas.Amber:canvas.Green);
                if(page==i)canvas.Fill(r.x+2,r.y+2,r.width-4,r.height-4,canvas.Green);
                canvas.Text(r.x,r.y,r.width,r.height,TabNames[i],17,page==i?RearMfdCanvas.Black:cursor?canvas.Amber:canvas.Green,Center);
            }
            switch(page){
                case 0: DrawFlight(screen);break;
                case 1: DrawTactical(screen:screen);break;
                case 2: DrawStores();break;
                case 3: DrawSystems();break;
            }
        }

        private void DrawFlight(int screen)
        {
            canvas.Box(116,46,297,220,canvas.Rule);
            canvas.Screen(screen,new RectInt(117,47,295,218));
            var attitude=aircraft.transform.eulerAngles;
            float pitch=-Mathf.DeltaAngle(0,attitude.x);
            float roll=Mathf.DeltaAngle(0,attitude.z)*Mathf.Deg2Rad;
            var right=new Vector2(Mathf.Cos(roll)*canvas.UnitX,Mathf.Sin(roll));
            var down=new Vector2(-Mathf.Sin(roll)*canvas.UnitX,Mathf.Cos(roll));
            var center=new Vector2(264,156);
            for(int mark=-90;mark<=90;mark+=5){
                if(Mathf.Abs(mark-pitch)>36)continue;
                if(Mathf.Abs(mark-pitch)>13)continue;
                var slot=center+down*(pitch-mark)*4;
                int length=mark==0?54:mark%10==0?32:20;
                foreach(int side in Sides)canvas.Line(slot+right*(side*8),slot+right*(side*length),mark==0?canvas.Green:canvas.Dim);
            }
            const float radius=91;
            canvas.Arc(264,156,radius,0,360,canvas.Dim,1.4f);
            for(int degree=0;degree<360;degree+=10)
            {
                float relative=degree-heading;
                canvas.Line(Radial(center,relative,radius),Radial(center,relative,radius-(degree%30==0?8:4)),canvas.Dim);
                if(degree%30!=0)continue;
                var loc=Radial(center,relative,74);
                bool cardinal=degree%90==0;
                canvas.Text(loc.x-15,loc.y-10,30,20,cardinal?"NESW"[degree/90].ToString():Azimuths[degree/30],14,cardinal?RearMfdCanvas.White:canvas.Dim,Center);
            }
            canvas.Line(254,55,264,65,RearMfdCanvas.White,2);
            canvas.Line(264,65,274,55,RearMfdCanvas.White,2);
            bool hasNav=Fs20Multicrew.NavBearing(aircraft,out var course,out var range);
            if(hasNav)
            {
                var cue=global::Fs20EPilotCanvas.Magenta;
                canvas.Line(Radial(center,course-heading,18),Radial(center,course-heading,86),cue,2);
                canvas.Text(119,242,290,23,"NAV  "+Bearing(course)+(range<0?"  HDG":"   "+Number(range/distanceUnit,"0.0")+units),16,cue,Center);
            }
            canvas.Line(225,156,254,156,RearMfdCanvas.White,2);
            canvas.Line(274,156,303,156,RearMfdCanvas.White,2);
            canvas.Box(258,151,12,10,RearMfdCanvas.White);
            canvas.Screen(screen);
            var body=aircraft.CockpitRB();
            Cell(422,47,166,"HDG",Bearing(heading));
            Cell(422,79,166,"RA",Number(aircraft.radarAlt*(metricScope?1:FeetPerMetre))+(metricScope?" M":" FT"));
            Cell(422,111,166,"V/S",body?Number(body.linearVelocity.y*(metricScope?1:FeetPerMetre*60),"+0;-0;0")+(metricScope?" M/S":" FPM"):"--");
            Cell(422,143,166,"FCS",aircraft.flightAssist?"AUTO":"MAN");
            Cell(422,175,166,"GEAR",Gear);
            Cell(422,207,166,"RDR",RadarState());
            Cell(422,239,166,"PWR",Percent(charge));
            Cell(117,279,229,"SPD",Number(aircraft.speed*(metricScope?3.6f:KnotsPerMetrePerSecond))+(metricScope?" KM/H":" KT"));
            Cell(353,279,235,"ALT",Number(aircraft.GlobalPosition().y*(metricScope?1:FeetPerMetre))+(metricScope?" M":" FT"));
        }


        private void Tape(int x, bool speed, string label, string unit, float value, int step, int vertical)
        {
            int mid = 163+vertical;
            int edge = speed ? x + 90 : x + 1;
            int inward = speed ? -1 : 1;
            canvas.Text(x, 46+vertical, 92, 27, label, 22, canvas.Green, RearMfdCanvas.Align.Center);
            canvas.Text(x, 72+vertical, 92, 21, unit, 15, canvas.Dim, RearMfdCanvas.Align.Center);
            canvas.Line(edge, 97+vertical, edge, 236+vertical, canvas.Dim);
            if (float.IsFinite(value))
            {
                int start = Mathf.FloorToInt(value / step) - 2;
                for (int tick = start; tick <= start + 5; tick++)
                {
                    int number = tick * step;
                    int y = mid - Mathf.RoundToInt(29f * (number - value) / step);
                    if (y < 103+vertical || y > 230+vertical || Mathf.Abs(y - mid) < 22 || speed && number < 0) continue;
                    canvas.Line(edge, y, edge + 12 * inward, y, canvas.Dim);
                    canvas.Text(x + (speed ? 3 : 18), y - 10, 70, 20,
                        number.ToString(CultureInfo.InvariantCulture), 16, canvas.Dim, RearMfdCanvas.Align.Center);
                }
            }
            canvas.Fill(x, mid - 15, 92, 30, RearMfdCanvas.Black);
            canvas.Box(x, mid - 15, 92, 30, canvas.Green);
            canvas.Text(x + 2, mid - 15, 88, 30, Number(value), 24, RearMfdCanvas.White, RearMfdCanvas.Align.Center);
        }

        private void DrawRangeKey(RectInt key, bool plus, bool available)
        {
            var ink = available ? canvas.Green : canvas.Rule;
            canvas.Fill(key.x, key.y, key.width, key.height, RearMfdCanvas.Rail);
            canvas.Box(key.x, key.y, key.width, key.height, available ? canvas.Dim : canvas.Rule);
            var c = key.center;
            canvas.Line(c.x - 10, c.y, c.x + 10, c.y, ink, 3f);
            if (plus) canvas.Line(c.x, c.y - 8, c.x, c.y + 8, ink, 3f);
        }


        private static readonly RectInt ReleaseKey = new RectInt(434,45,153,44);
        private static RectInt StoreCell(int count,int i)
        {
            int columns=count<=4?2:count<=9?3:4;
            int step=474/columns, row=202/Mathf.Max(2,(count+columns-1)/columns);
            return new RectInt(116+(i%columns)*step,103+i/columns*row,step-4,row-4);
        }

        internal void Activate(int screen, float x, float y)
        {
            if (!Interactive || !aircraft || (uint)screen >= pages.Length) return;
            if (pages[screen] == 1)
            {
                var point = Vector2Int.FloorToInt(new Vector2(x, y));
                if (RangePlus.Contains(point) && rangeIndex < RangeKm.Length - 1) rangeIndex++;
                else if (RangeMinus.Contains(point) && rangeIndex > 0) rangeIndex--;
                else return;
                nextDraw = 0f;
                return;
            }
            if (pages[screen] != 2) return;
            if (ReleaseKey.Contains(Vector2Int.FloorToInt(new Vector2(x,y))))
            {
                Fs20WsoView.ReleaseStore(aircraft);
                return;
            }
            int count = Mathf.Min(aircraft.weaponStations?.Count ?? 0, 16);
            for (int i = 0; i < count; i++)
                if (StoreCell(count, i).Contains(new Vector2Int((int)x, (int)y)))
                {
                    Fs20WsoView.SelectStore(aircraft.weaponStations[i]);
                    return;
                }
        }

        private void DrawStores()
        {
            var current=aircraft.weaponManager?aircraft.weaponManager.currentWeaponStation:null;
            bool safe=current==null||current.SafetyIsOn(aircraft), ready=Fs20WsoView.CanRelease(aircraft,current);
            canvas.Text(118,43,305,26,current?.WeaponInfo?current.WeaponInfo.weaponName.ToUpperInvariant():"NO STATION",20,RearMfdCanvas.White);
            canvas.Text(118,69,300,22,(safe?"SMS SAFE":"SMS ARMED")+"    "+(current?.GetAmmoReadout()??"--"),16,safe?canvas.Dim:canvas.Amber);
            var r=ReleaseKey;
            canvas.Box(r.x,r.y,r.width,r.height,ready?canvas.Amber:canvas.Rule);
            canvas.Text(r.x,r.y,r.width,r.height,!Fs20WsoControls.CanSelectStation(current)?"PILOT":safe?"SAFE":ready?"RELEASE":"WAIT",19,ready?canvas.Amber:canvas.Dim,Center);
            canvas.Line(116,95,588,95,canvas.Dim);
            int count=Mathf.Min(aircraft.weaponStations?.Count??0,16);
            if(count==0)canvas.Text(116,135,470,40,"NO STORES",22,canvas.Dim,Center);
            for(int i=0;i<count;i++){
                var station=aircraft.weaponStations[i];if(station==null)continue;
                var b=StoreCell(count,i);
                bool active=station==current;
                var color=active?canvas.Green:canvas.Dim;
                canvas.Box(b.x,b.y,b.width,b.height,color);
                int row=b.height/2;
                if(active){canvas.Box(b.x+2,b.y+2,b.width-4,b.height-4,canvas.Green);canvas.Fill(b.x+3,b.y+4,4,row-6,canvas.Green);}
                canvas.Text(b.x+10,b.y,b.width/2-5,row,"S"+station.Number.ToString("00"),17,active?RearMfdCanvas.White:color);
                canvas.Text(b.x+b.width/2,b.y,b.width/2-5,row,station.GetAmmoReadout(),21,station.Ammo>0?RearMfdCanvas.White:canvas.Amber,Right);
                canvas.Text(b.x+4,b.y+row,b.width-8,row,station.WeaponInfo?(string.IsNullOrEmpty(station.WeaponInfo.shortName)?station.WeaponInfo.weaponName:station.WeaponInfo.shortName).ToUpperInvariant():"EMPTY",20,active?RearMfdCanvas.White:canvas.Green,Center);
            }
        }
        private void DrawSystems()
        {
            canvas.Text(120,42,265,24,"ENG / RPM",17,canvas.Green,Center);
            for(int i=0;i<2;i++){
                int x=181+142*i;
                float ratio=rpm[i];
                var ink=fire[i]?canvas.Red:canvas.Green;
                canvas.Arc(x,115,42,-130,130,canvas.Rule,5);
                if(float.IsFinite(ratio))canvas.Arc(x,115,42,-130,-130+260*Mathf.Clamp01(ratio),ink,5);
                canvas.Text(x-50,86,100,23,i==0?"L":"R",18,ink,Center);
                canvas.Text(x-54,110,108,31,Percent(ratio),25,RearMfdCanvas.White,Center);
                canvas.Text(x-66,159,132,29,fire[i]?"FIRE":Number(thrustKn[i],"0.0")+" KN",18,ink,Center);
            }
            Cell(397,47,191,"PWR",Percent(charge));
            Cell(397,79,191,"FCS",aircraft.flightAssist?"AUTO":"MAN");
            Cell(397,111,191,"GEAR",Gear);
            Cell(397,143,191,"RDR",RadarState(),RadarState()=="FAIL"?canvas.Red:canvas.Green);
            Cell(116,194,144,Fs20WsoView.DefenseName=="CHF"?"FLR [CHF]":Cm("FLR"),Flares);
            Cell(263,194,148,Cm("ECM"),Ecm);
            int mounted=0;
            foreach(var pod in pods)if(pod&&pod.isActiveAndEnabled&&pod.transform.IsChildOf(aircraft.transform))mounted++;
            if(IsEscortVariant)Cell(415,194,173,"MJP-67",mounted.ToString());
            else Cell(415,194,173,"TRK",plots.Count.ToString());
            canvas.Line(9,237,590,237,canvas.Dim);
            var fuel=aircraft.GetFuelQuantity();
            canvas.Text(8,247,99,29,"FUEL KG",17,canvas.Green,Center);
            Cell(116,245,148,"INT",Number(Mathf.Max(0,fuel-externalKg)));
            Cell(267,245,146,"EXT",Number(externalKg));
            Cell(416,245,172,"TOT",Number(fuel));
            float fraction=aircraft.NetworkfuelLevel;
            canvas.Text(8,279,99,25,Percent(fraction),18,RearMfdCanvas.White,Center);
            canvas.Box(116,286,472,16,canvas.Dim);
            canvas.Fill(119,289,Mathf.RoundToInt(466*Mathf.Clamp01(fraction)),10,canvas.Green);
            for(int i=1;i<12;i++)canvas.Line(119+39*i,288,119+39*i,300,canvas.Rule);
        }


        private string RadarState() => Fs20WsoControls.RadarLabel(aircraft);

        private static string Bearing(float angle) =>
            (Mathf.RoundToInt(Mathf.Repeat(angle, 360f)) % 360).ToString("000", CultureInfo.InvariantCulture);

        private static string Percent(float ratio) => float.IsFinite(ratio) ? Number(ratio * 100f) + "%" : "--";

        private static string Number(float value, string format = "0") =>
            float.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "--";

        public void Dispose()
        {
            if (disposed) return;
            disposed = true; BindRadar(null);
            if (ejection && ejection.Display == this) ejection.Display = null;
            if (panel && offMaterials != null) SetScreens(DisplayState.Off, offMaterials, normalMesh);
            canvas?.Dispose();
            foreach (var resource in resources)
                if (resource) Object.Destroy(resource);
            resources.Clear();
        }
    }

    // Adapted from the FS-20E's retained, clipped uGUI instrument compositor.
    internal sealed class RearMfdCanvas : IDisposable
    {
        // Pixel boundaries of the three glazed areas in the pilot panel UV map.
        internal const int Width = 1448, Height = 1086, PageWidth = 600, PageHeight = 330;
        private const int Layer = 5;
        internal static readonly RectInt[] Apertures = {
            new RectInt(209,554,495,390), new RectInt(742,554,501,390), new RectInt(166,154,1117,358)
        };
        internal float UnitX { get; private set; }
        internal static readonly Color32 Black = new Color32(2, 7, 4, 255);
        internal static readonly Color32 Rail = new Color32(8, 22, 12, 255);
        internal static readonly Color32 White = new Color32(221, 238, 217, 255);
        internal readonly Color32 Green, Dim, Rule, Amber, Red;
        internal RenderTexture Texture { get; }
        private static int slot;
        private readonly GameObject rig;
        private readonly Camera camera;
        private readonly TMP_FontAsset font;
        private readonly RectTransform[] windows = new RectTransform[3];
        private readonly Dictionary<(int, RectInt), Group> groups = new Dictionary<(int, RectInt), Group>();
        private Group group;

        internal enum Align { Left, Center, Right }

        private sealed class Group
        {
            internal RectInt Bounds;
            internal RectTransform Fills, Strokes, Texts;
            internal readonly List<Image> Images = new List<Image>();
            internal readonly List<RearMfdStroke> Lines = new List<RearMfdStroke>();
            internal readonly List<TextMeshProUGUI> Labels = new List<TextMeshProUGUI>();
            internal int ImageCount, LineCount, LabelCount;

            internal void Begin() => ImageCount = LineCount = LabelCount = 0;

            internal void End()
            {
                HideUnused(Images, ImageCount);
                HideUnused(Lines, LineCount);
                HideUnused(Labels, LabelCount);
            }

            private static void HideUnused<T>(List<T> widgets, int active) where T : Component
            {
                for (int i = active; i < widgets.Count; i++) widgets[i].gameObject.SetActive(false);
            }
        }

        internal RearMfdCanvas(TMP_FontAsset nativeFont)
        {
            font = nativeFont;
            var theme = global::NuclearOption.UIStyleSystem.ThemeManager.Active?.ColorTheme;
            Green = theme != null ? Tint(theme.AllClear, new Color32(140, 255, 89, 255)) : new Color32(140, 255, 89, 255);
            Amber = theme != null ? Tint(theme.Warning, new Color32(255, 183, 48, 255)) : new Color32(255, 183, 48, 255);
            Red = theme != null ? Tint(theme.Alert, new Color32(255, 75, 40, 255)) : new Color32(255, 75, 40, 255);
            Dim = Color32.Lerp(Black, Green, .77f);
            Rule = Color32.Lerp(Black, Green, .38f);

            rig = new GameObject("FS-20 WSO instrument compositor");
            var root = Rect("Rear instrument windows", rig.transform);
            root.sizeDelta = new Vector2(Width, Height);
            root.position = new Vector3(-20000, -20000, 40000 + 20 * (slot++ % 2048));
            var sheet = root.gameObject.AddComponent<Canvas>();
            sheet.renderMode = RenderMode.WorldSpace;
            for (int i = 0; i < windows.Length; i++)
            {
                var area = Apertures[i];
                var window = windows[i] = Rect(i == 2 ? "Tactical overview" : i == 0 ? "Left MFD" : "Right MFD", root);
                window.sizeDelta = i == 2 ? new Vector2(area.width, area.height) : new Vector2(PageWidth, PageHeight);
                window.anchoredPosition = new Vector2(area.x, -area.y);
                window.localScale = new Vector3(area.width / window.sizeDelta.x, area.height / window.sizeDelta.y, 1f);
            }

            int scale = AtlasScale();
            Texture = new RenderTexture(4 * scale, 3 * scale, 24, RenderTextureFormat.ARGB32)
            {
                name = "FS-20 rear MFDs / native SDF",
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
                mipMapBias = .10f,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = true,
                autoGenerateMips = false
            };
            Texture.Create();
            var eye = new GameObject("FS-20 private instrument camera");
            eye.transform.SetParent(rig.transform, false);
            eye.transform.position = root.position + new Vector3(Width * .5f, -Height * .5f, -5f);
            camera = eye.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = Height * .5f;
            camera.nearClipPlane = .1f;
            camera.farClipPlane = 10f;
            camera.cullingMask = 1 << Layer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Black;
            camera.targetTexture = Texture;
            camera.aspect = (float)Texture.width / Texture.height;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.enabled = false;
            sheet.worldCamera = camera;
        }

        private static Color32 Tint(Color color, Color32 fallback) => color.r + color.g + color.b < .05f ? fallback :
            (Color32)new Color(color.r, color.g, color.b, 1f);

        internal void Begin()
        {
            foreach (var entry in groups.Values) entry.Begin();
        }

        internal void Screen(int screen, RectInt? clip = null)
        {
            UnitX = windows[screen].localScale.y / windows[screen].localScale.x;
            var bounds = clip ?? new RectInt(0, 0, screen == 2 ? Apertures[2].width : PageWidth, screen == 2 ? Apertures[2].height : PageHeight);
            if (groups.TryGetValue((screen, bounds), out group)) return;
            var root = Rect("Instrument aperture", windows[screen]);
            root.anchoredPosition = new Vector2(bounds.x, -bounds.y);
            root.sizeDelta = new Vector2(bounds.width, bounds.height);
            root.gameObject.AddComponent<RectMask2D>();
            group = new Group { Bounds = bounds, Fills = Rect("Fills", root), Strokes = Rect("Strokes", root), Texts = Rect("Readouts", root) };
            groups.Add((screen, bounds), group);
        }

        // Cold Front shares render targets with the main camera. An oversized
        // auxiliary pass can break the sky pass for the rest of the session.
        // Keep the native 4:3 atlas and all three UV windows unchanged.
        private static int AtlasScale() => Mathf.Clamp(Mathf.Min(
            UnityEngine.Screen.width / 4, UnityEngine.Screen.height / 3), 1, Width / 4);

        internal void Commit()
        {
            foreach (var entry in groups.Values) entry.End();
            int scale = AtlasScale();
            if (Texture.height != 3 * scale)
            {
                // Keep the same texture instance referenced by the screen materials.
                camera.targetTexture = null;
                Texture.Release();
                Texture.width = 4 * scale;
                Texture.height = 3 * scale;
                Texture.Create();
                camera.targetTexture = Texture;
            }
            Canvas.ForceUpdateCanvases();
            camera.Render();
            // URP may leave the lower levels stale for a manually rendered
            // world-space UI camera. Filter the completed frame once per update.
            Texture.GenerateMips();
        }

        private static RectTransform Rect(string name, Transform parent)
        {
            var child = new GameObject(name, typeof(RectTransform)) { layer = Layer };
            child.transform.SetParent(parent, false);
            var rect = (RectTransform)child.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            return rect;
        }

        private static T Widget<T>(List<T> cache, int index, string name, RectTransform owner) where T : Graphic
        {
            if (index < cache.Count) return cache[index];
            var rect = Rect(name, owner);
            rect.gameObject.AddComponent<CanvasRenderer>();
            var widget = rect.gameObject.AddComponent<T>();
            widget.raycastTarget = false;
            cache.Add(widget);
            return widget;
        }

        private void Place(RectTransform rect, float x, float y, float w, float h)
        {
            rect.anchoredPosition = new Vector2(x - group.Bounds.x, group.Bounds.y - y);
            rect.sizeDelta = new Vector2(w, h);
            if (!rect.gameObject.activeSelf) rect.gameObject.SetActive(true);
        }

        internal void Text(float x, float y, float w, float h, string value, float size, Color32 color, Align align = Align.Left)
        {
            bool initialize = group.LabelCount == group.Labels.Count;
            var label = Widget(group.Labels, group.LabelCount++, "Native instrument label", group.Texts);
            if (initialize)
            {
                label.font = font;
                label.enableWordWrapping = false;
                label.enableAutoSizing = true;
                label.enableKerning = false;
                label.richText = false;
                label.overflowMode = TextOverflowModes.Ellipsis;
            }
            // Restore square glyph metrics inside each scaled layout. Expand
            // in local space so TMP still fits text to the exact same cell.
            label.rectTransform.localScale = new Vector3(UnitX, 1f, 1f);
            Place(label.rectTransform, x, y - 1f, w / UnitX, h + 2f);
            size = Mathf.Min(h + 1, size * (UnitX < .75f ? 1.58f : 1.33f));
            label.fontSizeMin = .65f * size;
            label.fontSizeMax = size;
            label.fontSize = size;
            label.color = color;
            label.alignment = align == Align.Center ? TextAlignmentOptions.Midline :
                align == Align.Right ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
            if (label.text != value) label.text = value;
        }

        internal void Fill(int x, int y, int w, int h, Color32 color)
        {
            if (w <= 0 || h <= 0) return;
            var image = Widget(group.Images, group.ImageCount++, "Instrument fill", group.Fills);
            Place(image.rectTransform, x, y, w, h);
            image.color = color;
        }

        internal void Box(int x, int y, int w, int h, Color32 color)
        {
            Fill(x, y, w, 1, color);
            Fill(x, y + h - 1, w, 1, color);
            Fill(x, y, 1, h, color);
            Fill(x + w - 1, y, 1, h, color);
        }

        private RearMfdStroke Stroke(Color32 color, float thickness)
        {
            var stroke = Widget(group.Lines, group.LineCount++, "Instrument vector", group.Strokes);
            var bounds = group.Bounds;
            Place(stroke.rectTransform, bounds.x, bounds.y, bounds.width, bounds.height);
            stroke.color = color;
            stroke.Origin = bounds.position;
            stroke.UnitX = UnitX;
            stroke.Thickness = thickness;
            return stroke;
        }

        internal void Line(Vector2 a, Vector2 b, Color32 color, float thickness = 1.25f) => Stroke(color, thickness).Line(a, b);

        internal void Line(float x, float y, float u, float v, Color32 color, float thickness = 1.25f) =>
            Line(new Vector2(x, y), new Vector2(u, v), color, thickness);

        internal void Arc(float x, float y, float radius, float from, float to, Color32 color, float thickness = 1.25f) =>
            Stroke(color, thickness).Arc(new Vector2(x, y), radius, from, to);

        internal void Sector(Vector2 center, float radius, float from, float to, Color32 color) =>
            Stroke(color, 0).Arc(center, radius, from, to, RearMfdStroke.Shape.Sector);

        internal void Ticks(Vector2 center, float radius, Color32 color) =>
            Stroke(color, 1.5f).Arc(center, radius, 0, 360, RearMfdStroke.Shape.Ticks);

        public void Dispose()
        {
            if (camera) camera.targetTexture = null;
            if (rig) { rig.SetActive(false); Object.Destroy(rig); }
            if (Texture) { Texture.Release(); Object.Destroy(Texture); }
        }
    }

    internal sealed class RearMfdStroke : MaskableGraphic
    {
        internal Vector2 Origin;
        internal float UnitX;
        internal float Thickness;
        private Vector2 start, end;
        private float radius, fromAngle, toAngle;
        internal enum Shape { Line, Arc, Sector, Ticks }
        private Shape shape;

        internal void Line(Vector2 a, Vector2 b)
        {
            start = a;
            end = b;
            shape = Shape.Line;
            SetVerticesDirty();
        }

        internal void Arc(Vector2 center, float r, float from, float to, Shape mode = Shape.Arc)
        {
            start = center;
            radius = r;
            fromAngle = from;
            toAngle = to;
            shape = mode;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            bool curved = shape != Shape.Line;
            int count = curved ? Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(toAngle - fromAngle) / 3f)) : 1;
            Vector2 previous = curved ? Polar(fromAngle) : start;
            var solid = (Color32)color;
            var clear = solid;
            clear.a = 0;
            float half = Thickness * .5f;
            if (shape == Shape.Ticks)
            {
                // One retained graphic for the whole azimuth scale.
                for (int i = 0; i < 72; i++)
                {
                    bool major = i % 6 == 0;
                    var a = Polar(i * 5);
                    var b = start + (a - start) * (1 + (major ? 5f : i % 2 == 0 ? 4f : 2f) / radius);
                    var dir = (b - a).normalized;
                    var normal = new Vector2(-dir.y, dir.x);
                    float h = major ? 1.25f : half;
                    Strip(mesh, a, b, normal, -h, h, solid, solid);
                }
                return;
            }
            if (shape == Shape.Sector)
            {
                mesh.AddVert(Point(start), solid, Vector2.zero);
                for (int i = 0; i <= count; i++)
                {
                    mesh.AddVert(Point(Polar(Mathf.Lerp(fromAngle, toAngle, (float)i / count))), clear, Vector2.zero);
                    if (i > 0) mesh.AddTriangle(0, i, i + 1);
                }
                return;
            }
            for (int i = 1; i <= count; i++)
            {
                Vector2 next = curved ? Polar(Mathf.Lerp(fromAngle, toAngle, (float)i / count)) : end;
                Vector2 direction = (next - previous).normalized;
                var normal = new Vector2(-direction.y, direction.x);
                Strip(mesh, previous, next, normal, -half, half, solid, solid);
                Strip(mesh, previous, next, normal, half, half + .75f, solid, clear);
                Strip(mesh, previous, next, normal, -half - .75f, -half, clear, solid);
                previous = next;
            }
        }

        private Vector2 Polar(float angle)
        {
            float radians = angle * Mathf.Deg2Rad;
            return start + new Vector2(Mathf.Sin(radians) * UnitX, -Mathf.Cos(radians)) * radius;
        }

        private Vector2 Point(Vector2 position) => new Vector2(position.x - Origin.x, Origin.y - position.y);

        private void Strip(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 normal, float inner, float outer,
            Color32 first, Color32 last)
        {
            int index = mesh.currentVertCount;
            mesh.AddVert(Point(a + normal * inner), first, Vector2.zero);
            mesh.AddVert(Point(b + normal * inner), first, Vector2.zero);
            mesh.AddVert(Point(b + normal * outer), last, Vector2.zero);
            mesh.AddVert(Point(a + normal * outer), last, Vector2.zero);
            mesh.AddTriangle(index, index + 1, index + 2);
            mesh.AddTriangle(index + 2, index + 3, index);
        }
    }
}
