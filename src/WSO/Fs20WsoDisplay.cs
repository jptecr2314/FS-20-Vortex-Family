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
    internal sealed class Fs20WsoDisplay : IDisposable
    {
        private const float KnotsPerMetrePerSecond = 1.9438445f;
        private const float FeetPerMetre = 3.28084f;
        internal const string PanelName = Fs20WsoCockpitGeometry.CameraPrefix + Fs20WsoCockpitGeometry.Face;
        private static readonly string[] PageNames = { "PFD / FLIGHT", "TSD / TACTICAL", "SMS / STORES", "ENGINE / SYSTEMS" };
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
            ReadInstruments();
            canvas.Begin();
            for (int screen = 0; screen < pages.Length; screen++)
                DrawPage(screen, pages[screen]);
            DrawOverview();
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

        private void DrawOverview()
        {
            canvas.Screen(2);
            bool metric = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric;
            var selected = aircraft.weaponManager ? aircraft.weaponManager.GetTargetList() : null;
            var designation = selected?.FirstOrDefault(target => target);
            var origin = aircraft.transform.position;
            var current = aircraft.weaponManager ? aircraft.weaponManager.currentWeaponStation : null;
            bool safe = current == null || current.SafetyIsOn(aircraft);
            canvas.Text(95, 12, 280, 32, "RDR  /  " + RadarState(), 20, canvas.Green);
            canvas.Text(387, 12, 343, 32, "W S O    /    T A C T I C A L", 20, canvas.Green, RearMfdCanvas.Align.Center);
            canvas.Text(745, 12, 275, 32, "HDG  " + Bearing(aircraft.transform.eulerAngles.y), 20, canvas.Green, RearMfdCanvas.Align.Right);
            canvas.Line(72, 51, 1045, 51, canvas.Dim);
            int count = Scope(203, 196, 123, metric);
            canvas.Text(39, 309, 110, 27, metric ? "40 KM" : "20 NM", 17, canvas.Dim);
            canvas.Text(250, 309, 110, 27, "TRK " + count, 17, canvas.Dim, RearMfdCanvas.Align.Right);
            canvas.Line(374, 67, 374, 334, canvas.Rule);
            canvas.Text(395, 71, 315, 29, "DESIGNATION", 19, canvas.Dim);
            canvas.Text(395, 109, 320, 45, designation ? designation.unitName.ToUpperInvariant() : "NO TARGET",
                29, designation ? canvas.Amber : RearMfdCanvas.White);
            Vector3 offset = designation ? designation.transform.position - origin : Vector3.zero;
            Readout(392, 171, 320, "BRG", designation ? Bearing(Mathf.Atan2(offset.x,offset.z)*Mathf.Rad2Deg) : "---");
            Readout(392, 212, 320, "RANGE", designation ? Number(offset.magnitude / (metric ? 1000f : 1852f), "0.0") +
                (metric ? " KM" : " NM") : "---");
            Readout(392, 253, 320, "ALT", designation ? Number((float)designation.GlobalPosition().y *
                (metric ? 1f : FeetPerMetre)) + (metric ? " M" : " FT") : "---");
            Readout(392, 294, 320, "FUEL", Number(aircraft.GetFuelQuantity()) + " KG");
            canvas.Line(732, 67, 732, 334, canvas.Rule);
            canvas.Text(754, 71, 289, 29, "WEAPON STATION", 19, canvas.Dim);
            canvas.Text(754, 109, 303, 45, current?.WeaponInfo ? current.WeaponInfo.weaponName.ToUpperInvariant() :
                "NO STATION", 28, RearMfdCanvas.White);
            Readout(751, 171, 310, "SMS", safe ? "SAFE" : "ARMED");
            Readout(751, 212, 310, "FLARES", dispensers.Length == 0 ? "--" : FlareCount().ToString(CultureInfo.InvariantCulture));
            Readout(751, 253, 310, "POWER", Percent(charge));
            var gear = aircraft.gearState;
            Readout(751, 294, 310, "GEAR", gear == LandingGear.GearState.LockedRetracted ? "UP" :
                gear == LandingGear.GearState.LockedExtended ? "DOWN" : "TRANSIT");
        }

        internal static RectInt TabRect(int tab) => new RectInt(15 + 145 * tab, 296, 135, 26);

        private void DrawPage(int screen, int page)
        {
            canvas.Screen(screen);
            canvas.Text(16, 8, 372, 29, PageNames[page], 24, canvas.Green);
            bool focused = screen == focusedScreen;
            if (focused) canvas.Box(412, 9, 171, 26, canvas.Green);
            canvas.Text(418, 9, 159, 26, focused ? (pageOpen ? "ACTIVE" : "SELECT PAGE") : "LIVE",
                17, focused ? canvas.Green : canvas.Dim, RearMfdCanvas.Align.Right);
            canvas.Line(14, 39, 586, 39, canvas.Dim);
            switch (page)
            {
                case 0: DrawFlight(screen); break;
                case 1: DrawTactical(); break;
                case 2: DrawStores(); break;
                case 3: DrawSystems(); break;
            }
            canvas.Line(14, 288, 586, 288, canvas.Dim);
            for (int tab = 0; tab < TabNames.Length; tab++)
            {
                var rect = TabRect(tab);
                bool cursor = focused && !pageOpen && tab == highlightedPage;
                canvas.Fill(rect.x, rect.y, rect.width, rect.height, cursor ? canvas.Green : RearMfdCanvas.Rail);
                canvas.Box(rect.x, rect.y, rect.width, rect.height, tab == page || cursor ? canvas.Green : canvas.Rule);
                canvas.Text(rect.x + 2, rect.y, rect.width - 4, rect.height, TabNames[tab], 17,
                    cursor ? RearMfdCanvas.Black : tab == page ? canvas.Green : canvas.Dim, RearMfdCanvas.Align.Center);
            }
        }

        private void DrawFlight(int screen)
        {
            bool metric = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric;
            var body = aircraft.CockpitRB();
            var velocity = body ? body.velocity : Vector3.zero;
            float heightScale = metric ? 1f : FeetPerMetre;
            Tape(14, true, "SPD", metric ? "KM/H" : "KT",
                aircraft.speed * (metric ? 3.6f : KnotsPerMetrePerSecond), metric ? 50 : 20);
            Tape(494, false, "ALT", metric ? "M MSL" : "FT MSL",
                (float)aircraft.GlobalPosition().y * heightScale, metric ? 200 : 500);

            canvas.Box(115, 50, 370, 195, canvas.Rule);
            canvas.Screen(screen, new RectInt(116, 51, 368, 193));
            var attitude = aircraft.transform.eulerAngles;
            float pitch = -Mathf.DeltaAngle(0f, attitude.x);
            float roll = Mathf.DeltaAngle(0f, attitude.z) * Mathf.Deg2Rad;
            var right = new Vector2(Mathf.Cos(roll), Mathf.Sin(roll));
            var down = new Vector2(-right.y, right.x);
            right.x *= canvas.UnitX;
            down.x *= canvas.UnitX;
            var center = new Vector2(300, 150);
            for (int mark = -90; mark <= 90; mark += 5)
            {
                if (Mathf.Abs(mark - pitch) > 35f) continue;
                var slot = center + down * (pitch - mark) * 4.2f;
                float length = mark == 0 ? 300 : mark % 10 == 0 ? 58 : 29;
                canvas.Line(slot - right * length, slot + right * length, mark == 0 ? canvas.Green : canvas.Dim);
            }
            canvas.Line(238, 150, 277, 150, RearMfdCanvas.White, 2f);
            canvas.Line(323, 150, 362, 150, RearMfdCanvas.White, 2f);
            int halfWidth = Mathf.RoundToInt(5 * canvas.UnitX);
            canvas.Box(300 - halfWidth, 145, 2 * halfWidth, 10, RearMfdCanvas.White);
            canvas.Screen(screen);

            Readout(14, 250, 160, "RA", Number(aircraft.radarAlt * heightScale) + (metric ? " M" : " FT"));
            Readout(184, 250, 158, "HDG", Bearing(aircraft.transform.eulerAngles.y));
            Readout(351, 250, 234, "V/S", Number(velocity.y * (metric ? 1f : FeetPerMetre * 60f), "+0;-0;0") +
                (metric ? " M/S" : " FT/MIN"));
        }

        private void Tape(int x, bool speed, string label, string unit, float value, int step)
        {
            const int mid = 163;
            int edge = speed ? x + 90 : x + 1;
            int inward = speed ? -1 : 1;
            canvas.Text(x, 46, 92, 27, label, 22, canvas.Green, RearMfdCanvas.Align.Center);
            canvas.Text(x, 72, 92, 21, unit, 15, canvas.Dim, RearMfdCanvas.Align.Center);
            canvas.Line(edge, 97, edge, 236, canvas.Dim);
            if (float.IsFinite(value))
            {
                int start = Mathf.FloorToInt(value / step) - 2;
                for (int tick = start; tick <= start + 5; tick++)
                {
                    int number = tick * step;
                    int y = mid - Mathf.RoundToInt(29f * (number - value) / step);
                    if (y < 103 || y > 230 || Mathf.Abs(y - mid) < 22 || speed && number < 0) continue;
                    canvas.Line(edge, y, edge + 12 * inward, y, canvas.Dim);
                    canvas.Text(x + (speed ? 3 : 18), y - 10, 70, 20,
                        number.ToString(CultureInfo.InvariantCulture), 16, canvas.Dim, RearMfdCanvas.Align.Center);
                }
            }
            canvas.Fill(x, mid - 15, 92, 30, RearMfdCanvas.Black);
            canvas.Box(x, mid - 15, 92, 30, canvas.Green);
            canvas.Text(x + 2, mid - 15, 88, 30, Number(value), 24, RearMfdCanvas.White, RearMfdCanvas.Align.Center);
        }

        private void DrawTactical()
        {
            bool metric = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric;
            canvas.Box(15, 50, 286, 229, canvas.Rule);
            int count = Scope(157, 167, 89, metric);
            var origin = aircraft.transform.position;
            var selected = aircraft.weaponManager ? aircraft.weaponManager.GetTargetList() : null;
            canvas.Text(21, 52, 95, 24, metric ? "40 KM" : "20 NM", 16, canvas.Dim);
            canvas.Text(199, 52, 96, 24, "HDG " + Bearing(aircraft.transform.eulerAngles.y), 16,
                canvas.Dim, RearMfdCanvas.Align.Right);

            canvas.Text(320, 53, 253, 29, "TACTICAL DATA", 20, canvas.Green);
            Readout(319, 87, 264, "RADAR", RadarState());
            Readout(319, 118, 264, "TRACKS IN RANGE", count.ToString(CultureInfo.InvariantCulture));
            canvas.Line(319, 151, 583, 151, canvas.Rule);
            canvas.Text(320, 159, 257, 27, "DESIGNATED", 17, canvas.Dim);
            var designation = selected?.FirstOrDefault(target => target);
            if (designation)
            {
                Vector3 offset = designation.transform.position - origin;
                canvas.Text(320, 184, 257, 33, designation.unitName.ToUpperInvariant(), 24, RearMfdCanvas.White);
                Readout(319, 220, 264, "BRG", Bearing(Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg));
                Readout(319, 250, 264, "RANGE", Number(offset.magnitude / (metric ? 1000f : 1852f), "0.0") +
                    (metric ? " KM" : " NM"));
            }
            else canvas.Text(320, 184, 257, 33, "NO TARGET", 21, canvas.Dim);
        }

        private int Scope(int x, int y, int radius, bool metric)
        {
            float range = metric ? 40000f : 20f * 1852f;
            for (int ring = 1; ring <= 4; ring++)
                canvas.Arc(x, y, radius * ring / 4f, 0, 360, canvas.Rule);
            float horizontal = radius * canvas.UnitX;
            canvas.Line(x - horizontal, y, x + horizontal, y, canvas.Rule);
            canvas.Line(x, y - radius, x, y + radius, canvas.Rule);
            canvas.Line(x, y - 7, x - 7, y + 5, canvas.Green, 2f);
            canvas.Line(x, y - 7, x + 7, y + 5, canvas.Green, 2f);
            Quaternion yaw = Quaternion.Euler(0f, -aircraft.transform.eulerAngles.y, 0f);
            var origin = aircraft.transform.position;
            var selected = aircraft.weaponManager ? aircraft.weaponManager.GetTargetList() : null;
            int count = 0;
            foreach (var target in Fs20WsoControls.Targets(aircraft))
            {
                Vector3 delta = yaw * (target.transform.position - origin);
                if (new Vector2(delta.x, delta.z).sqrMagnitude > range * range) continue;
                count++;
                var point = new Vector2(x + horizontal * delta.x / range, y - radius * delta.z / range);
                bool designated = selected != null && selected.Contains(target);
                Color32 tint = designated ? canvas.Amber : canvas.Green;
                if (target is Aircraft || target is Missile)
                {
                    canvas.Line(point + new Vector2(0, -5), point + new Vector2(-5, 0), tint);
                    canvas.Line(point + new Vector2(-5, 0), point + new Vector2(0, 5), tint);
                    canvas.Line(point + new Vector2(0, 5), point + new Vector2(5, 0), tint);
                    canvas.Line(point + new Vector2(5, 0), point + new Vector2(0, -5), tint);
                }
                else canvas.Box(Mathf.RoundToInt(point.x) - 4, Mathf.RoundToInt(point.y) - 4, 9, 9, tint);
            }

            return count;
        }

        private void DrawStores()
        {
            var current = aircraft.weaponManager ? aircraft.weaponManager.currentWeaponStation : null;
            canvas.Box(15, 50, 570, 41, canvas.Rule);
            canvas.Text(22, 52, 387, 37, current?.WeaponInfo ? current.WeaponInfo.weaponName.ToUpperInvariant() : "NO STATION",
                23, RearMfdCanvas.White);
            bool safe = current == null || current.SafetyIsOn(aircraft);
            canvas.Text(416, 52, 160, 37, safe ? "SMS SAFE" : "SMS ARMED", 21,
                safe ? canvas.Dim : canvas.Green, RearMfdCanvas.Align.Right);

            var stations = aircraft.weaponStations;
            int count = Mathf.Min(stations?.Count ?? 0, 16);
            if (count == 0) canvas.Text(23, 109, 530, 34, "NO STORES LOADED", 21, canvas.Dim);
            int columns = count <= 6 ? 2 : count <= 12 ? 3 : 4;
            int pitch = 576 / columns;
            int row = count <= 6 ? 60 : 45;
            for (int i = 0; i < count; i++)
            {
                var station = stations[i];
                if (station == null) continue;
                int x = 15 + (i % columns) * pitch;
                int y = 100 + (i / columns) * row;
                int title = row == 60 ? 24 : 17;
                bool active = station == current;
                Color32 tint = active ? canvas.Green : canvas.Dim;
                if (active) canvas.Fill(x, y, pitch - 6, row - 4, RearMfdCanvas.Rail);
                canvas.Box(x, y, pitch - 6, row - 4, active ? canvas.Green : canvas.Rule);
                canvas.Text(x + 6, y + 1, pitch - 66, title, "STA " + station.Number.ToString("00"), title - 3, tint);
                canvas.Text(x + pitch - 59, y + 1, 47, title, station.GetAmmoReadout(), title - 2,
                    station.Ammo > 0 ? RearMfdCanvas.White : canvas.Amber, RearMfdCanvas.Align.Right);
                canvas.Text(x + 6, y + title + 1, pitch - 18, row - title - 7,
                    station.WeaponInfo ? station.WeaponInfo.weaponName.ToUpperInvariant() : "EMPTY",
                    row == 60 ? 23 : 17, active ? RearMfdCanvas.White : canvas.Green);
            }
        }

        private void DrawSystems()
        {
            for (int i = 0; i < 2; i++) Engine(i, 94 + 164 * i);
            canvas.Line(176, 54, 176, 223, canvas.Rule);
            canvas.Line(339, 54, 339, 223, canvas.Rule);
            canvas.Text(354, 54, 228, 26, "SYSTEM STATUS", 19, canvas.Green);
            string gear = aircraft.gearState == LandingGear.GearState.LockedRetracted ? "UP" :
                aircraft.gearState == LandingGear.GearState.LockedExtended ? "DOWN" : "TRANSIT";
            Readout(353, 83, 230, "RADAR", RadarState());
            Readout(353, 113, 230, "FCS", aircraft.flightAssist ? "ASSIST" : "MAN");
            Readout(353, 143, 230, "GEAR", gear);
            Readout(353, 173, 230, "POWER", Percent(charge));
            Readout(353, 203, 230, "FLARES", dispensers.Length != 0 ? FlareCount().ToString(CultureInfo.InvariantCulture) : "--");

            canvas.Line(16, 237, 584, 237, canvas.Dim);
            float fuel = aircraft.NetworkfuelLevel;
            canvas.Text(17, 242, 216, 38, "FUEL " + Number(aircraft.GetFuelQuantity()) + " KG", 22, canvas.Green);
            canvas.Box(245, 252, 266, 17, canvas.Dim);
            int fill = Mathf.RoundToInt(260 * Mathf.Clamp01(fuel));
            canvas.Fill(248, 255, fill, 11, canvas.Green);
            for (int tick = 1; tick < 10; tick++)
                canvas.Line(248 + 26 * tick, 254, 248 + 26 * tick, 267, canvas.Rule);
            canvas.Text(516, 243, 66, 35, Percent(fuel), 19, RearMfdCanvas.White, RearMfdCanvas.Align.Right);
        }

        private void Engine(int index, int x)
        {
            float ratio = rpm[index];
            Color32 tint = fire[index] ? canvas.Red : canvas.Green;
            canvas.Text(x - 67, 54, 134, 25, index == 0 ? "ENG L" : "ENG R", 19, canvas.Green, RearMfdCanvas.Align.Center);
            canvas.Arc(x, 134, 46, -130, 130, canvas.Rule, 5f);
            if (float.IsFinite(ratio)) canvas.Arc(x, 134, 46, -130, -130 + 260 * Mathf.Clamp01(ratio), tint, 5f);
            canvas.Text(x - 40, 104, 80, 20, "RPM", 15, canvas.Dim, RearMfdCanvas.Align.Center);
            canvas.Text(x - 49, 124, 98, 38, Percent(ratio), 29, RearMfdCanvas.White, RearMfdCanvas.Align.Center);
            Readout(x - 68, 188, 136, "THR", float.IsFinite(thrustKn[index]) ? Number(thrustKn[index], "0.0") + " KN" : "--");
            if (fire[index])
                canvas.Text(x - 63, 213, 126, 20, "FIRE", 18, tint, RearMfdCanvas.Align.Center);
        }

        private void Readout(int x, int y, int width, string label, string value)
        {
            int labelWidth = label.Length <= 3 ? width / 3 : width / 2 + 6;
            canvas.Box(x, y, width, 26, canvas.Rule);
            canvas.Text(x + 4, y, labelWidth - 7, 26, label, 16, canvas.Green);
            canvas.Text(x + labelWidth, y, width - labelWidth - 5, 26, value, 17, RearMfdCanvas.White, RearMfdCanvas.Align.Right);
        }

        private string RadarState() => !aircraft.radar ? "N/A" :
            !aircraft.radar.IsOperational() ? "FAIL" : aircraft.radar.activated ? "ON" : "STBY";

        private static string Bearing(float angle) =>
            (Mathf.RoundToInt(Mathf.Repeat(angle, 360f)) % 360).ToString("000", CultureInfo.InvariantCulture);

        private static string Percent(float ratio) => float.IsFinite(ratio) ? Number(ratio * 100f) + "%" : "--";

        private static string Number(float value, string format = "0") =>
            float.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "--";

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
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
        private bool curved;

        internal void Line(Vector2 a, Vector2 b)
        {
            start = a;
            end = b;
            curved = false;
            SetVerticesDirty();
        }

        internal void Arc(Vector2 center, float r, float from, float to)
        {
            start = center;
            radius = r;
            fromAngle = from;
            toAngle = to;
            curved = true;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            int count = curved ? Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(toAngle - fromAngle) / 3f)) : 1;
            Vector2 previous = curved ? Polar(fromAngle) : start;
            var solid = (Color32)color;
            var clear = solid;
            clear.a = 0;
            float half = Thickness * .5f;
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

