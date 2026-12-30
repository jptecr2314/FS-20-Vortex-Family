using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

namespace Vortex.StrikeCrew
{
    internal enum Fs20WsoAction : byte
    {
        SelectTarget = 1,
        ClearTarget = 2,
        SelectStation = 3,
        Fire = 4,
        Flare = 5,
        JammerOn = 6,
        JammerOff = 7,
        Chaff = 8,
        ToggleRadar = 9
    }

    internal static class Fs20WsoControls
    {
        private static readonly System.Reflection.FieldInfo CountermeasureStations =
            AccessTools.Field(typeof(CountermeasureManager), "countermeasureStations");
        private static readonly Action<Aircraft, bool> SetRadar = AccessTools.MethodDelegate<Action<Aircraft, bool>>(
            AccessTools.Method(typeof(Aircraft), "RpcToggleRadar"));

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Aircraft), nameof(Aircraft.Countermeasures)),
                prefix: new HarmonyMethod(typeof(Fs20WsoControls), nameof(KeepWsoCountermeasure)));
        }

        internal enum RadarMode : byte { Unknown, Standby, On, Failed, Missing }

        internal static RadarMode ReadRadar(Aircraft plane)
        {
            if (!plane || !plane.radar) return RadarMode.Missing;
            if (!plane.radar.IsOperational()) return RadarMode.Failed;
            return plane.radar.activated ? RadarMode.On : RadarMode.Standby;
        }

        internal static string RadarLabel(Aircraft plane)
        {
            switch (Fs20Multicrew.RearRadar(plane))
            {
                case RadarMode.On: return "ON";
                case RadarMode.Standby: return "STBY";
                case RadarMode.Failed: return "FAIL";
                default: return "N/A";
            }
        }

        internal static bool Owns(Aircraft aircraft)
        {
            return aircraft && aircraft.Identity.IsSpawned && aircraft.LocalSim && aircraft.definition &&
                (aircraft.HasAuthority && aircraft.Player && aircraft.Player.IsLocalPlayer ||
                 aircraft.IsServer && Fs20Multicrew.IsAiWso(aircraft)) &&
                Fs20Multicrew.Matches(aircraft.definition);
        }

        internal static bool CanSelectTarget(Aircraft aircraft, Unit target)
        {
            return aircraft && aircraft.NetworkHQ && target && target.Identity.IsSpawned &&
                target != aircraft && !target.disabled && target.NetworkHQ && target.NetworkHQ != aircraft.NetworkHQ &&
                aircraft.NetworkHQ.IsTargetBeingTracked(target);
        }

        internal static IEnumerable<Unit> Targets(Aircraft aircraft)
        {
            if (!aircraft || !aircraft.NetworkHQ) yield break;
            foreach (var track in aircraft.NetworkHQ.trackingDatabase.Values)
                if (track.TryGetUnit(out var target) && CanSelectTarget(aircraft, target))
                    yield return target;
        }

        internal static bool CanSelectStation(WeaponStation station)
        {
            return station?.WeaponInfo != null &&
                (station.WeaponInfo.missile || station.WeaponInfo.bomb || station.WeaponInfo.glideBomb);
        }

        internal static bool CanUseCountermeasure(Aircraft aircraft, Fs20WsoAction action)
        {
            return FindCountermeasure(aircraft, action, out _);
        }

        internal static bool Execute(Aircraft aircraft, Fs20WsoAction action, uint argument, uint expectedTarget)
        {
            if (!Owns(aircraft) || aircraft.disabled || !aircraft.cockpit || aircraft.cockpit.IsDetached() ||
                aircraft.pilots == null || aircraft.pilots.Length != 2 || !aircraft.pilots[0] ||
                aircraft.pilots[0].dead || aircraft.pilots[0].ejected)
                return false;

            var weapons = aircraft.weaponManager;
            var hud = SceneSingleton<CombatHUD>.i;
            switch (action)
            {
                case Fs20WsoAction.SelectTarget:
                    return ResolveTarget(aircraft, argument, out var target) && weapons &&
                        weapons.currentWeaponStation != null && SelectTarget(weapons, hud, aircraft, target);

                case Fs20WsoAction.ClearTarget:
                    if (!weapons || weapons.currentWeaponStation == null) return false;
                    ClearTargets(weapons, hud, aircraft);
                    return true;

                case Fs20WsoAction.SelectStation:
                    if (!weapons || argument >= aircraft.weaponStations.Count) return false;
                    var station = aircraft.weaponStations[(int)argument];
                    if (!CanSelectStation(station) || station.Number != argument) return false;
                    aircraft.SetActiveStation(station.Number);
                    if (hud && hud.aircraft == aircraft) hud.ShowWeaponStation(station);
                    return true;

                case Fs20WsoAction.Fire:
                    if (!weapons || !CanSelectStation(weapons.currentWeaponStation)) return false;
                    var selected = weapons.currentWeaponStation;
                    if (selected.Number != argument || selected.SafetyIsOn(aircraft) ||
                        !selected.Ready() || selected.SalvoInProgress) return false;
                    // Use one selected target for a WSO release. The normal HUD
                    // target list can otherwise ask WeaponManager to fire a salvo.
                    var targets = weapons.GetTargetList();
                    if (targets.Count > 1 || (targets.Count == 1 && !CanSelectTarget(aircraft, targets[0]))) return false;
                    uint activeTarget = targets.Count == 1 ? targets[0].NetId : 0;
                    if (activeTarget != expectedTarget) return false;
                    if (Fs20Multicrew.IsAiWso(aircraft)) weapons.Fire();
                    else aircraft.pilots[0].Fire();
                    return true;

                case Fs20WsoAction.Flare:
                case Fs20WsoAction.Chaff:
                case Fs20WsoAction.JammerOn:
                    if (aircraft.radarAlt <= .2f || !FindCountermeasure(aircraft, action, out var index)) return false;
                    var pulse = aircraft.GetComponent<Fs20WsoCountermeasurePulse>();
                    if (!pulse) pulse = aircraft.gameObject.AddComponent<Fs20WsoCountermeasurePulse>();
                    pulse.Hold(aircraft, index, action == Fs20WsoAction.JammerOn);
                    return true;

                case Fs20WsoAction.JammerOff:
                    var active = aircraft.GetComponent<Fs20WsoCountermeasurePulse>();
                    if (active && active.IsJammer) active.Release();
                    return true;

                case Fs20WsoAction.ToggleRadar:
                    if (!aircraft.radar || !aircraft.radar.IsOperational()) return false;
                    if (Fs20Multicrew.IsAiWso(aircraft)) SetRadar(aircraft, !aircraft.radar.activated);
                    else aircraft.CmdToggleRadar();
                    return true;

                default:
                    return false;
            }
        }

        internal static void Release(Aircraft aircraft)
        {
            if (aircraft && aircraft.TryGetComponent<Fs20WsoCountermeasurePulse>(out var pulse))
                pulse.Release();
        }

        private static bool ResolveTarget(Aircraft aircraft, uint netId, out Unit target)
        {
            target = null;
            var network = NetworkManagerNuclearOption.i;
            if (!network || netId == 0) return false;
            var world = network.Server.Active ? network.Server.World : network.Client.World;
            if (world == null || !world.TryGetIdentity(netId, out var identity)) return false;
            target = identity.GetComponent<Unit>();
            return CanSelectTarget(aircraft, target);
        }

        private static bool SelectTarget(WeaponManager weapons, CombatHUD hud, Aircraft aircraft, Unit target)
        {
            var targets = weapons.GetTargetList();
            if (targets.Count == 1 && targets[0] == target) return true;
            ClearTargets(weapons, hud, aircraft);
            if (hud && hud.aircraft == aircraft)
            {
                hud.CreateMarker(target.persistentID);
                hud.SelectUnit(target);
            }
            else
                weapons.AddTargetList(target);
            return targets.Count == 1 && targets[0] == target;
        }

        private static void ClearTargets(WeaponManager weapons, CombatHUD hud, Aircraft aircraft)
        {
            if (hud && hud.aircraft == aircraft)
                hud.DeselectAll();
            else
                weapons.ClearTargetList();
        }

        private static bool FindCountermeasure(Aircraft aircraft, Fs20WsoAction action, out byte index)
        {
            index = byte.MaxValue;
            if (!aircraft || aircraft.countermeasureManager == null ||
                !(CountermeasureStations?.GetValue(aircraft.countermeasureManager) is IList stations)) return false;
            for (int i = 0; i < Math.Min(stations.Count, byte.MaxValue); i++)
            {
                var row = stations[i];
                if (row == null) continue;
                var countermeasures = AccessTools.Field(row.GetType(), "countermeasures")?.GetValue(row) as IEnumerable<Countermeasure>;
                if (countermeasures == null || !countermeasures.Any(cm => CountermeasureMatches(cm, action))) continue;
                index = (byte)i;
                return true;
            }
            return false;
        }

        private static bool CountermeasureMatches(Countermeasure countermeasure, Fs20WsoAction action)
        {
            if (!countermeasure || countermeasure.ammo <= 0) return false;
            if (action == Fs20WsoAction.JammerOn) return countermeasure is RadarJammer;
            var types = countermeasure.GetThreatTypes();
            if (types == null) return false;
            if (action == Fs20WsoAction.Flare) return types.Contains("IR");
            return action == Fs20WsoAction.Chaff && !countermeasure.chargeable &&
                !(countermeasure is RadarJammer) && (types.Contains("ARH") || types.Contains("SARH"));
        }

        private static bool KeepWsoCountermeasure(Aircraft __instance, bool __0, byte? __1)
        {
            if (!__instance.TryGetComponent<Fs20WsoCountermeasurePulse>(out var pulse) || !pulse.enabled || pulse.Writing)
                return true;
            // Stock PilotPlayerState releases the trigger when its own button is
            // up. Keep a short rear-seat hold, but respect a pilot station change.
            if (__1 == pulse.Index && !__0) return false;
            if (__1 != pulse.Index) pulse.CancelForPilot();
            return true;
        }
    }

    public sealed class Fs20WsoCountermeasurePulse : MonoBehaviour
    {
        private Aircraft aircraft;
        private float expires;
        internal bool Writing { get; private set; }
        internal byte Index { get; private set; }
        internal bool IsJammer { get; private set; }

        internal void Hold(Aircraft owner, byte index, bool jammer)
        {
            bool same = enabled && aircraft && Index == index;
            if (!same) Release();
            aircraft = owner;
            Index = index;
            IsJammer = jammer;
            expires = Time.realtimeSinceStartup + (jammer ? 1.1f : .2f);
            enabled = true;
            if (!same) Write(true);
        }

        internal void CancelForPilot() => enabled = false;

        internal void Release()
        {
            bool wasActive = enabled && aircraft;
            enabled = false;
            if (wasActive && Fs20WsoControls.Owns(aircraft) &&
                aircraft.countermeasureManager != null && aircraft.countermeasureManager.activeIndex == Index)
                Write(false);
        }

        private void Update()
        {
            if (Time.realtimeSinceStartup >= expires || !Fs20WsoControls.Owns(aircraft) || aircraft.disabled ||
                aircraft.radarAlt <= .2f || aircraft.pilots == null || aircraft.pilots.Length != 2 ||
                !aircraft.pilots[0] || aircraft.pilots[0].ejected || aircraft.pilots[0].dead ||
                !aircraft.pilots[1] || aircraft.pilots[1].ejected || aircraft.pilots[1].dead)
                Release();
        }

        private void Write(bool active)
        {
            Writing = true;
            try { aircraft.Countermeasures(active, Index); }
            finally { Writing = false; }
        }
    }
}
