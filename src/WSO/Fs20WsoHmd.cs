using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using TMPro;
using NuclearOption.UIStyleSystem;
using UnityEngine;
using UnityEngine.UI;

namespace Vortex.StrikeCrew
{
    [DefaultExecutionOrder(1400)]
    internal sealed class Fs20WsoHmd : MonoBehaviour
    {
        private const float Knots = 1.9438445f, Feet = 3.28084f;
        private Aircraft aircraft;
        private Camera worldView, cockpitView, maskedCamera;
        private MeshFilter panel;
        private int savedMask;
        private PhysicalHUDRoot root;
        private GameObject instruments;
        private readonly List<PhysicalHUDApp> physicalApps = new List<PhysicalHUDApp>();
        private readonly List<HUDApp> flatApps = new List<HUDApp>();
        private readonly TMP_Text[] cues = new TMP_Text[10];
        private bool physical, missileWarning, safeStore, ready;
        private PhysicalBearing bearingApp;
        private PhysicalWeaponIndicator weaponApp;
        private WeaponStation displayedStation;
        private HUDOptions markerOptions;
        private WeaponStation markerStation;
        private bool markerSafe;
        private int displayedAmmo;
        private bool refreshWeapon;
        // The native Refresh() only checks station identity, safety and colors.
        // A release or a remote ammo update may arrive after the station event.
        private static readonly System.Action<PhysicalWeaponIndicator> RefreshWeaponReadout =
            AccessTools.MethodDelegate<System.Action<PhysicalWeaponIndicator>>(
                AccessTools.Method(typeof(PhysicalWeaponIndicator), "OnStationFired"));
        private string targetIdentity, relative, fuel, maneuver, selected;
        private Unit target;
        private TrackingInfo track;
        private float nextReadout, previousRange, previousTime;
        private string sensorStatus, store, storeStatus, countermeasures, flight, targetData, targetBearing, mode;

        internal static Fs20WsoHmd Attach(CameraStateManager manager, Aircraft aircraft)
        {
            var hmd = manager.gameObject.AddComponent<Fs20WsoHmd>();
            hmd.aircraft = aircraft;
            hmd.worldView = manager.mainCamera;
            hmd.cockpitView = manager.cockpitCamRender;
            foreach (var mesh in aircraft.cockpit.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mesh.name != Fs20WsoDisplay.PanelName) continue;
                hmd.panel = mesh;
                break;
            }
            return hmd;
        }


        private void RestoreOverlay()
        {
            if (maskedCamera && maskedCamera.cullingMask == 0) maskedCamera.cullingMask = savedMask;
            maskedCamera = null;
        }

        private void Clear()
        {
            RestoreOverlay();
            if (instruments)
            {
                instruments.SetActive(false);
                Destroy(instruments);
            }
            instruments = null;
            bearingApp = null;
            weaponApp = null;
            displayedStation = null;
            physicalApps.Clear();
            flatApps.Clear();
            System.Array.Clear(cues, 0, cues.Length);
            ready = false;
        }

        internal void Release()
        {
            enabled = false;
            Clear();
            Destroy(this);
        }
        private void OnDisable() => Clear();

        // Use the Vortex's own instrument components. No pilot ownership, crew
        // simulation or global HUD mode is changed by the rear seat.
        private void Build(PhysicalHUDRoot current, bool use3D)
        {
            Clear();
            physical = use3D;
            root = current;
            var parameters = ((AircraftDefinition)aircraft.definition).aircraftParameters;
            instruments = new GameObject("FS-20 | WSO HUD", typeof(RectTransform));
            instruments.SetActive(false);
            TMP_Text sample = null;
            if (physical)
            {
                instruments.transform.SetParent(root.HMDCenter, false);
                foreach (var source in parameters.physicalHUDExtras.GetComponentsInChildren<PhysicalHUDApp>(true))
                {
                    if (!(source is PhysicalSpeedGauge || source is PhysicalAltitudeGauge ||
                        source is PhysicalBearing || source is PhysicalWeaponIndicator ||
                        source is PhysicalCounterMeasureIndicator || source is PhysicalClimbrateGauge)) continue;
                    var app = Instantiate(source, instruments.transform, false);
                    app.gameObject.SetActive(true);
                    physicalApps.Add(app);
                    if (app is PhysicalBearing bearing) bearingApp = bearing;
                    if (app is PhysicalWeaponIndicator weapon) weaponApp = weapon;
                    if (app is PhysicalSpeedGauge)
                        sample = AccessTools.Field(typeof(PhysicalSpeedGauge), "airspeedDisplay").GetValue(app) as TMP_Text;
                }
            }
            else
            {
                // Legacy HUDAppManager.Start reads CombatHUD.aircraft, which is
                // intentionally null for an observer. Bind only our local widgets.
                var canvas = instruments.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                var sizing = instruments.AddComponent<CanvasScaler>();
                sizing.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                sizing.referenceResolution = new Vector2(1920,1080);
                sizing.matchWidthOrHeight = 1;
                foreach (var source in parameters.HUDExtras.GetComponentsInChildren<HUDApp>(true))
                {
                    if (!(source is SpeedGauge || source is Altitude || source is Bearing || source is Climbrate)) continue;
                    var app = Instantiate(source, instruments.transform, false);
                    app.gameObject.SetActive(true);
                    flatApps.Add(app);
                    if (app is SpeedGauge)
                        sample = AccessTools.Field(typeof(SpeedGauge), "airspeedDisplay").GetValue(app) as TMP_Text;
                }
            }
            instruments.SetActive(true);
            foreach (var app in physicalApps) app.Initialize(aircraft);
            foreach (var app in flatApps) { app.Initialize(aircraft); app.RefreshSettings(); }
            if (sample)
            {
                cues[0] = Readout(sample, -25f, 9f, TextAlignmentOptions.Left);
                cues[1] = Readout(sample, -25f, 6.3f, TextAlignmentOptions.Left);
                cues[2] = Readout(sample, 0f, 18.5f, TextAlignmentOptions.Center);
                cues[3] = Readout(sample, 0f, 13f, TextAlignmentOptions.Center);
                cues[4] = Readout(sample, 19f, 9f, TextAlignmentOptions.Left);
                cues[5] = Readout(sample, 19f, 6.3f, TextAlignmentOptions.Left);
                cues[6] = Readout(sample, -25f, 16.4f, TextAlignmentOptions.Left);
                cues[7] = Readout(sample, -25f, 13.7f, TextAlignmentOptions.Left);
                cues[8] = Readout(sample, 19f, 16.4f, TextAlignmentOptions.Left);
                cues[9] = Readout(sample, 19f, 13.7f, TextAlignmentOptions.Left);
            }
            ready = true;
        }

        private TMP_Text Readout(TMP_Text sample, float x, float y, TextAlignmentOptions align)
        {
            var obj = new GameObject("WSO readout", typeof(RectTransform));
            obj.layer = sample.gameObject.layer;
            obj.transform.SetParent(instruments.transform, false);
            TMP_Text label = physical ? (TMP_Text)obj.AddComponent<TextMeshPro>() : obj.AddComponent<TextMeshProUGUI>();
            var rect = label.rectTransform;
            rect.pivot = new Vector2(align == TextAlignmentOptions.Left ? 0f : align == TextAlignmentOptions.Right ? 1f : .5f,.5f);
            rect.localPosition = new Vector3(x,y,0) * (physical ? 1f : 15f);
            rect.sizeDelta = new Vector2(16f, 3f) * (physical ? 1f : 15f);
            label.font = sample.font;
            label.fontSharedMaterial = sample.fontSharedMaterial;
            label.alignment = align;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            label.fontSize = sample.fontSize * .83f;
            label.color = sample.color;
            label.richText = false;
            label.raycastTarget = false;
            return label;
        }

        // The rear seat does not own CombatHUD. Mirror the pilot's station
        // and safety events without changing pilot authority or reapplying
        // the preset on ammo changes, which would reset manual HUD filters.
        private void SyncMarkerProfile(WeaponStation station, bool safe)
        {
            var options = HUDOptions.i;
            if (!options || options.listModes == null || options.listModes.Count <= (int)HUDOptions.HUDMode.LOG)
                return;
            if (options == markerOptions && station == markerStation && safe == markerSafe) return;
            options.AutomaticToggle(station, safe);
            markerOptions = options;
            markerStation = station;
            markerSafe = safe;
        }

        private void Update()
        {
            if (!aircraft || !Fs20WsoView.IsActive) return;
            var weapons = aircraft.weaponManager;
            var station = weapons ? weapons.currentWeaponStation : null;
            if (station != null && !station.WeaponInfo) station = null;
            if (station != displayedStation || (station != null && station.Ammo != displayedAmmo))
            {
                displayedStation = station;
                displayedAmmo = station?.Ammo ?? 0;
                refreshWeapon = true;
            }
            else if (Time.unscaledTime < nextReadout) return;
            nextReadout = Time.unscaledTime + .2f;

            int tracks = 0;
            foreach (Unit contact in Fs20WsoControls.Targets(aircraft)) ++tracks;
            string radar = "RDR " + Fs20WsoControls.RadarLabel(aircraft);
            sensorStatus = $"{radar}   TRK {tracks:00}";
            var cm = aircraft.countermeasureManager;
            string flares = cm != null && cm.TryGetFlareEjector(out var bank) && bank ? bank.GetAmmo().ToString() : "--";
            bool chaff = Fs20WsoControls.CanUseCountermeasure(aircraft, Fs20WsoAction.Chaff);
            bool jammer = Fs20WsoControls.CanUseCountermeasure(aircraft, Fs20WsoAction.JammerOn);
            string ecm = aircraft.GetECMIntensity() > .001f ? "ECM TX" : jammer ? "ECM STBY" : "ECM —";
            countermeasures = $"[{Fs20WsoView.DefenseName}]  FLR {flares}   " + (chaff ? "CHF   " : "") + ecm;

            var warning = aircraft.GetMissileWarningSystem();
            missileWarning = warning && warning.IsWarning();
            if (station != null)
            {
                safeStore = station.SafetyIsOn(aircraft);
                string shortName = station.WeaponInfo.shortName;
                store = Limit(string.IsNullOrEmpty(shortName) ? station.WeaponInfo.weaponName : shortName, 17).ToUpperInvariant()
                    + "  " + station.GetAmmoReadout();
                mode = Fs20WsoControls.CanSelectStation(station) ? "WSO" : "PILOT";
                storeStatus = safeStore ? "SAFE" : station.SalvoInProgress ? "RELEASING" :
                    station.Ready() ? "READY" : "NOT READY";
            }
            else
            {
                store = "NO STATION";
                mode = "SMS";
                safeStore = true;
                storeStatus = "SAFE";
            }

            SyncMarkerProfile(station, safeStore);
            bool metric = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric;
            string speed = Number(aircraft.speed * (metric ? 3.6f : Knots)) + (metric ? " KM/H" : " KT");
            string altitude = Number(aircraft.radarAlt * (metric ? 1f : Feet)) + (metric ? " M" : " FT");
            flight = $"{speed}   RA {altitude}";
            var nativeTargets = weapons ? weapons.GetTargetList() : null;
            Unit assigned = nativeTargets != null && nativeTargets.Count != 0 ? nativeTargets[0] : station?.GetStationTarget();
            UpdateTrack(assigned, metric);
            selected = "DES " + (nativeTargets?.Count ?? 0).ToString("00") +
                (station != null ? "   STA " + station.Number.ToString("00") : "");
            float kg = aircraft.GetFuelQuantity();
            fuel = "FUEL " + Number(kg * (metric ? 1f : 2.2046226f)) + (metric ? " KG" : " LB");
            float sound = LevelInfo.GetSpeedOfSound(aircraft.GlobalPosition().y);
            float load = Vector3.Dot(aircraft.pilots[1].GetAccel() + Vector3.up, aircraft.transform.up);
            maneuver = "M " + (sound > .001f ? Number(aircraft.speed / sound, "0.00") : "--")
                + "   G " + Number(load, "0.0");

        }

        private void UpdateTrack(Unit assigned, bool metric)
        {
            var observed = Fs20WsoControls.CanSelectTarget(aircraft, assigned)
                ? aircraft.NetworkHQ.GetTrackingData(assigned.persistentID) : null;
            if (assigned != target || observed != track)
            {
                target = assigned;
                track = observed;
                previousTime = -1f;
            }
            if (track == null)
            {
                targetData = null;
                return;
            }

            var delta = track.GetPosition() - aircraft.GlobalPosition();
            float range = delta.magnitude;
            int brg = Mathf.RoundToInt(Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg + 360f) % 360;
            targetBearing = $"BRG {brg:000}";
            float offset = Mathf.DeltaAngle(aircraft.transform.eulerAngles.y, brg);
            targetIdentity = target.definition ? Limit(target.definition.unitName, 18).ToUpperInvariant() : "TRACK";
            relative = (Mathf.Abs(offset) < 1 ? "FWD" : (offset < 0 ? "L " : "R ") +
                Mathf.RoundToInt(Mathf.Abs(offset)).ToString("000")) + "  " +
                Number(delta.y * (metric ? 1f : Feet), "+0;-0;0") + (metric ? " M" : " FT");
            float now = Time.timeSinceLevelLoad;
            float elapsed = now - previousTime;
            string closure = previousTime >= 0f && elapsed > .05f
                ? "   CLS " + Number((previousRange - range) / elapsed * (metric ? 3.6f : Knots), "+0;-0;0") +
                    (metric ? " KM/H" : " KT") : string.Empty;
            targetData = Number(range / (metric ? 1000f : 1852f), "0.0") + (metric ? " KM" : " NM") + closure;
            previousRange = range;
            previousTime = now;
        }

        private bool panelFocus;
        private bool LookingAtDisplay()
        {
            return panelFocus = Fs20WsoView.LookingAtPanel(cockpitView.transform.forward);
        }

        private void LateUpdate()
        {
            if (!aircraft || !worldView || !cockpitView || !panel || !Fs20WsoView.IsActive)
            {
                if (instruments) Clear();
                return;
            }
            var current = PhysicalHUDRoot.i;
            bool use3D = current && (!HUDModeManager.i || HUDModeManager.i.IsPhysical3D);
            var bus = aircraft.GetPowerSupply();
            bool overlayAllowed = !aircraft.disabled && aircraft.cockpit && !aircraft.cockpit.IsDetached() &&
                !GameplayUI.UIHidden && !GameplayUI.GameIsPaused && !DynamicMap.mapMaximized &&
                (!bus || bus.GetPowerAvailable() > .001f || bus.GetCharge() > .001f);
            // The notch cue belongs to the shared overlay. Hide only WSO
            // instruments while reading a display or using the panel cursor.
            bool visible = overlayAllowed &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) && !LookingAtDisplay();
            if (current != root || physical != use3D || !instruments) Build(current, use3D);
            if (instruments.activeSelf != visible)
            {
                instruments.SetActive(visible);
                refreshWeapon = true;
            }
            if (!overlayAllowed)
            {
                if (use3D && current.HUDOverlayCamera && !maskedCamera)
                {
                    maskedCamera = current.HUDOverlayCamera;
                    savedMask = maskedCamera.cullingMask;
                    maskedCamera.cullingMask = 0;
                }
                return;
            }
            RestoreOverlay();
            if (!visible || !ready) return;
            // The visor already provides a look bearing off boresight.
            if (bearingApp) bearingApp.gameObject.SetActive(Vector3.Dot(worldView.transform.forward, aircraft.transform.forward) > .94f);
            foreach (var app in physicalApps) if (app && app.isActiveAndEnabled) app.Refresh();
            if (refreshWeapon && weaponApp && weaponApp.isActiveAndEnabled)
            {
                if (displayedStation != null) RefreshWeaponReadout(weaponApp);
                refreshWeapon = false;
            }
            foreach (var app in flatApps) if (app && app.isActiveAndEnabled) app.Refresh();
            if (cues[0] && sensorStatus != null)
            {
                var theme = ThemeManager.Active?.ColorTheme;
                var clear = theme != null ? theme.AllClear : Color.green;
                var alert = theme != null ? theme.Alert : Color.red;
                foreach (var cue in cues) cue.color = clear;
                cues[0].text = sensorStatus;
                cues[1].text = countermeasures;
                cues[2].text = target && track != null ? targetBearing + "   " + targetData : "";
                cues[3].text = missileWarning ? "MISSILE" : "";
                cues[3].color = alert;
                cues[4].text = store;
                cues[5].text = mode + "  " + storeStatus;
                cues[6].text = target && track != null ? targetIdentity : "NO DESIGNATION";
                cues[7].text = target && track != null ? relative : selected;
                cues[8].text = fuel;
                cues[9].text = maneuver;
            }
        }

        private static string Limit(string text, int width) => string.IsNullOrEmpty(text) ? "—" :
            text.Length > width ? text.Substring(0, width - 1) + "…" : text;

        private static string Number(float value, string format = "0") => float.IsNaN(value) || float.IsInfinity(value)
            ? "—" : value.ToString(format);
    }
}
