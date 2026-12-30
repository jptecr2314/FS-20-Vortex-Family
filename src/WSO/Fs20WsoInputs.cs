using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using UnityEngine.UI;

namespace Vortex.StrikeCrew
{
    internal static partial class Fs20WsoView
    {
        private static readonly AccessTools.FieldRef<RadialMenuMain, Aircraft> WheelAircraft =
            AccessTools.FieldRefAccess<RadialMenuMain, Aircraft>("aircraft");

        private static void InstallRearInputs(Harmony harmony)
        {
            var t = typeof(Fs20WsoView);
            harmony.Patch(AccessTools.Method(typeof(CockpitWarningLights), "CockpitWarningLight_OnInitialize"),
                prefix: new HarmonyMethod(t, nameof(RememberLights)));
            // The pilot HUD has no owner on a WSO client. These native readers need
            // the current seat for the map icon, threat line and resume decision.
            foreach (var method in new[] {
                AccessTools.Method(typeof(DynamicMap), "CenterMinimizedMap"),
                AccessTools.Method(typeof(ThreatItem), "FoundIcon"),
                AccessTools.Method(typeof(ThreatItem), "AnimateItem"),
                AccessTools.Method(typeof(ThreatItem), "AlignNotchLine"),
                AccessTools.Method(typeof(ThreatItem), "AlignNotchIndicator"),
                AccessTools.Method(typeof(DynamicMap), "ShowNotchLine"),
                AccessTools.Method(typeof(DynamicMap), "ClampToMapEdge"),
                AccessTools.Method(typeof(DynamicMap), "UpdateIcons"),
                AccessTools.Method(typeof(GameplayUI), "ResumeGame"),
                AccessTools.Method(typeof(GameplayUI), "CloseJoinMenu") })
                harmony.Patch(method, transpiler: new HarmonyMethod(t, nameof(UseSeatForMap)));
            harmony.Patch(AccessTools.Method(typeof(RadialMenuMain), "OpenMenu"),
                prefix: new HarmonyMethod(t, nameof(CheckWheel)), transpiler: new HarmonyMethod(t, nameof(UseSeatForWheel)));
            harmony.Patch(AccessTools.Method(typeof(RadialMenuAction), "TriggerAction"),
                prefix: new HarmonyMethod(t, nameof(WheelCommand)));
        }

        // Scope both lookups to presentation. Never assign local aircraft or pilot authority.
        private static Aircraft MapAircraft(CombatHUD hud) => IsActive ? active.Aircraft : hud.aircraft;
        private static IEnumerable<CodeInstruction> UseSeatForMap(IEnumerable<CodeInstruction> instructions)
        {
            var field = AccessTools.Field(typeof(CombatHUD), "aircraft");
            foreach (var code in instructions)
            {
                if (code.LoadsField(field))
                {
                    code.opcode = OpCodes.Call;
                    code.operand = AccessTools.Method(typeof(Fs20WsoView), nameof(MapAircraft));
                }
                yield return code;
            }
        }

        private static bool WheelPlane(out Aircraft plane)
        {
            if (!IsActive) return GameManager.GetLocalAircraft(out plane);
            plane = active.Aircraft;
            return plane;
        }
        private static IEnumerable<CodeInstruction> UseSeatForWheel(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var code in instructions)
            {
                if (code.operand is MethodInfo method && method.DeclaringType == typeof(GameManager) &&
                    method.Name == "GetLocalAircraft" && method.GetParameters().Length == 1)
                    code.operand = AccessTools.Method(typeof(Fs20WsoView), nameof(WheelPlane));
                yield return code;
            }
        }

        private static bool AcceptCommands => IsActive && active.Aircraft && active.Manager.allowInputs &&
            !GameplayUI.GameIsPaused && !DynamicMap.mapMaximized && !InputFieldChecker.InsideInputField &&
            Fs20Multicrew.Instance && Fs20Multicrew.Instance.MfdKeysAvailable &&
            !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt);

        private static bool CheckWheel(RadialMenuMain __instance)
        {
            if (!IsActive || (AcceptCommands && RadialMenuState(__instance) == RadialMenuMain.RadialMenuType.Weapons))
                return true;
            __instance.CloseMenu();
            return false;
        }

        private static bool WheelCommand(RadialMenuAction __instance, Aircraft __0)
        {
            if (!IsActive) return true;
            if (AcceptCommands && active.Aircraft == __0 &&
                __instance.GetActionType() == RadialMenuAction.ActionType.SelectWeapon &&
                (uint)__instance.weapon_number < __0.weaponStations.Count)
                SelectStore(__0.weaponStations[__instance.weapon_number]);
            return false;
        }

        internal static void SelectStore(WeaponStation station)
        {
            if (Fs20WsoControls.CanSelectStation(station) && station.Ammo > 0)
                Fs20Multicrew.Instance.RequestAction(Fs20WsoAction.SelectStation, station.Number);
        }

        private static void Cycle(Aircraft plane, int step)
        {
            var list = plane.weaponStations;
            if (list == null || !plane.weaponManager) return;
            int start = list.IndexOf(plane.weaponManager.currentWeaponStation);
            if (start < 0 && step < 0) start = 0;
            for (int i = 1; i <= list.Count; ++i)
            {
                var station = list[(start + step * i + list.Count) % list.Count];
                if (!Fs20WsoControls.CanSelectStation(station) || station.Ammo <= 0) continue;
                SelectStore(station);
                return;
            }
        }

        private static void Designate(Aircraft plane, Vector3 forward)
        {
            Unit best = null;
            float score = Mathf.Cos(5f * Mathf.Deg2Rad);
            foreach (var unit in Fs20WsoControls.Targets(plane))
            {
                var track = plane.NetworkHQ.GetTrackingData(unit.persistentID);
                if (track == null) continue;
                var delta = track.GetPosition() - plane.GlobalPosition();
                var dot = Vector3.Dot(forward, new Vector3(delta.x, delta.y, delta.z).normalized);
                if (dot <= score) continue;
                score = dot;
                best = unit;
            }
            if (best) Fs20Multicrew.Instance.RequestAction(Fs20WsoAction.SelectTarget, best.NetId);
            else Fs20Multicrew.Instance.RequestAction(Fs20WsoAction.ClearTarget);
        }

        internal static bool CanRelease(Aircraft plane, WeaponStation station) =>
            Fs20WsoControls.CanSelectStation(station) && station.Ammo > 0 && !station.SafetyIsOn(plane) &&
            station.Ready() && !station.SalvoInProgress;

        internal static void ReleaseStore(Aircraft plane)
        {
            var station = plane.weaponManager ? plane.weaponManager.currentWeaponStation : null;
            if (CanRelease(plane, station)) Fs20Multicrew.Instance.RequestAction(Fs20WsoAction.Fire, station.Number);
        }

        private static void ReadControls(Rewired.Player input, Aircraft plane, Camera cam)
        {
            if (input.GetButtonUp("Next Weapon") && !input.GetButtonTimedPressUp("Next Weapon", PlayerSettings.pressDelay))
                Cycle(plane, 1);
            else if (input.GetButtonUp("Previous Weapon")) Cycle(plane, -1);
            else if (Input.GetMouseButtonDown(0) || input.GetButtonDown("Select")) Designate(plane, cam.transform.forward);
            else if (input.GetButtonDown("Fire")) ReleaseStore(plane);
            active.defense.Read(plane, input.GetButtonDown("Next Countermeasure"), input.GetButton("Countermeasures"));
        }

        // The stock controller destroys itself on spectators, before we can claim a rear seat.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Aircraft, Renderer[]> lamps =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Aircraft, Renderer[]>();
        private static void RememberLights(Aircraft ___aircraft, Renderer[] ___lightRenderers, Renderer ___terrainWarningRenderer)
        {
            if (___aircraft && ___lightRenderers != null && Fs20Multicrew.Matches(___aircraft.definition as AircraftDefinition))
            {
                lamps.Remove(___aircraft);
                var group = new Renderer[___lightRenderers.Length + 1];
                ___lightRenderers.CopyTo(group, 0);
                group[group.Length - 1] = ___terrainWarningRenderer;
                lamps.Add(___aircraft, group);
            }
        }

        private sealed class RearWarnings
        {
            private readonly Aircraft plane;
            private readonly Renderer[] lights;
            private readonly ThreatList alarms;
            private bool attached;
            private static readonly AccessTools.FieldRef<CombatHUD, ThreatList> List =
                AccessTools.FieldRefAccess<CombatHUD, ThreatList>("threatList");
            private static readonly AccessTools.FieldRef<ThreatList, Aircraft> Owner =
                AccessTools.FieldRefAccess<ThreatList, Aircraft>("currentAircraft");
            private static readonly System.Action<ThreatList> Tick = AccessTools.MethodDelegate<System.Action<ThreatList>>(
                AccessTools.Method(typeof(ThreatList), "Update"));

            internal RearWarnings(Aircraft aircraft)
            {
                plane = aircraft;
                lamps.TryGetValue(plane, out lights);
                var hud = SceneSingleton<CombatHUD>.i;
                if (hud) alarms = List(hud);
                if (alarms && !Owner(alarms))
                {
                    alarms.SetAircraft(plane);
                    attached = true;
                }
            }

            internal void Update()
            {
                if (!plane) return;
                bool blink = plane.GetMissileWarningSystem()?.IsWarning() == true &&
                    Mathf.Sin(Time.timeSinceLevelLoad * 20f) > 0f;
                if (lights != null)
                {
                    var terrain = plane.autopilot?.GetTerrainWarningSystem();
                    bool check = terrain != null && plane.speed > 20 && !plane.gearDeployed &&
                        plane.radarAlt > 1 && plane.radarAlt < 1000;
                    if (check) terrain.CheckTerrain(plane, .1f);
                    for (int i = 0; i < lights.Length; i++)
                    {
                        bool on = i == lights.Length - 1 ? check && terrain.Urgency > .2f : blink;
                        if (lights[i] && lights[i].enabled != on) lights[i].enabled = on;
                    }
                }
                if (attached && alarms && Owner(alarms) == plane && !alarms.isActiveAndEnabled)
                    Tick(alarms);
            }
            internal void Close()
            {
                if (attached && alarms && Owner(alarms) == plane) alarms.SetAircraft(null);
                attached = false;
            }
        }

        // FlightHud is disabled for observers. Move just the two native widgets to a
        // separate canvas, mirroring their layout parents so maximize/minimize still works.
        private sealed class RearWidgets
        {
            private readonly GameObject root;
            private readonly List<(Transform widget, Transform parent, int index)> moved =
                new List<(Transform, Transform, int)>();

            internal RearWidgets()
            {
                var menu = SceneSingleton<RadialMenuMain>.i;
                var anchor = DynamicMap.i ? DynamicMap.i.hudMapAnchor : null;
                var source = anchor ? anchor.GetComponentInParent<Canvas>(true) : null;
                if (!source || source.gameObject.activeInHierarchy) return;
                root = new GameObject("FS-20 | Rear widgets", typeof(RectTransform), typeof(Canvas),
                    typeof(CanvasScaler), typeof(GraphicRaycaster));
                root.layer = source.gameObject.layer;
                var canvas = root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = source.sortingOrder;
                var scaler = root.GetComponent<CanvasScaler>();
                var original = source.GetComponent<CanvasScaler>();
                if (original)
                {
                    scaler.uiScaleMode = original.uiScaleMode;
                    scaler.referenceResolution = original.referenceResolution;
                    scaler.screenMatchMode = original.screenMatchMode;
                    scaler.matchWidthOrHeight = original.matchWidthOrHeight;
                    scaler.scaleFactor = original.scaleFactor;
                    scaler.referencePixelsPerUnit = original.referencePixelsPerUnit;
                }
                Move(anchor, source.transform);
                if (menu) Move(menu.transform, source.transform);
            }

            private void Move(Transform widget, Transform owner)
            {
                if (!widget || !widget.IsChildOf(owner)) return;
                Transform parent = root.transform;
                var path = new Stack<RectTransform>();
                for (var p = widget.parent; p && p != owner; p = p.parent)
                    if (p is RectTransform rect) path.Push(rect);
                foreach (var rect in path)
                {
                    var copy = (RectTransform)new GameObject(rect.name, typeof(RectTransform)).transform;
                    copy.SetParent(parent, false);
                    copy.anchorMin = rect.anchorMin;
                    copy.anchorMax = rect.anchorMax;
                    copy.pivot = rect.pivot;
                    copy.sizeDelta = rect.sizeDelta;
                    copy.anchoredPosition3D = rect.anchoredPosition3D;
                    copy.localScale = rect.localScale;
                    copy.localRotation = rect.localRotation;
                    parent = copy;
                }
                moved.Add((widget, widget.parent, widget.GetSiblingIndex()));
                widget.SetParent(parent, false);
            }

            internal void Restore()
            {
                for (int i = moved.Count - 1; i >= 0; i--)
                {
                    var entry = moved[i];
                    if (!entry.widget || !entry.parent || !entry.widget.IsChildOf(root.transform)) continue;
                    entry.widget.SetParent(entry.parent, false);
                    entry.widget.SetSiblingIndex(entry.index);
                }
                if (root) Object.Destroy(root);
            }
        }

        private sealed class Defense
        {
            private readonly Fs20WsoAction[] modes = { Fs20WsoAction.Flare, Fs20WsoAction.JammerOn, Fs20WsoAction.Chaff };
            private int mode;
            private float repeat;
            private bool jamming;
            internal string Name => mode == 0 ? "FLR" : mode == 1 ? "ECM" : "CHF";

            internal void Stop()
            {
                if (jamming && Fs20Multicrew.Instance) Fs20Multicrew.Instance.RequestAction(Fs20WsoAction.JammerOff);
                repeat = 0;
                jamming = false;
            }

            internal void Read(Aircraft plane, bool next, bool held)
            {
                if (next)
                {
                    Stop();
                    for (int i = 1; i <= modes.Length; i++)
                    {
                        int index = (mode + i) % modes.Length;
                        if (!Fs20WsoControls.CanUseCountermeasure(plane, modes[index])) continue;
                        mode = index;
                        break;
                    }
                }
                if (!held) { Stop(); return; }
                if (Time.unscaledTime < repeat) return;
                jamming = modes[mode] == Fs20WsoAction.JammerOn;
                repeat = Time.unscaledTime + (jamming ? .45f : .16f);
                Fs20Multicrew.Instance.RequestAction(modes[mode]);
            }
        }
        internal static string DefenseName => IsActive ? active.defense.Name : "FLR";
    }
}
