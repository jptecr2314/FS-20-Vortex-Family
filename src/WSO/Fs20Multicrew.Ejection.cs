using Vortex.StrikeCrew.Networking;
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using NuclearOption.Networking;
using UnityEngine;

namespace Vortex.StrikeCrew
{
    public sealed partial class Fs20Multicrew
    {
        private static readonly AccessTools.FieldRef<Aircraft, Canopy[]> EjectionCanopies =
            AccessTools.FieldRefAccess<Aircraft, Canopy[]>("canopies");
        private static readonly AccessTools.FieldRef<EjectionSeat, Transform> SeatNozzle =
            AccessTools.FieldRefAccess<EjectionSeat, Transform>("nozzle");
        private static readonly AccessTools.FieldRef<EjectionSeat, PilotDismounted> EscapeOccupant =
            AccessTools.FieldRefAccess<EjectionSeat, PilotDismounted>("pilotDismounted");
        private readonly Dictionary<Aircraft, Player> rearEjections = new Dictionary<Aircraft, Player>();
        private Aircraft spawningRearAircraft;
        private Player spawningRearPlayer;

        private static void InstallCrewEjection(Harmony harmony)
        {
            Type patch = typeof(Fs20Multicrew);
            harmony.Patch(AccessTools.Method(typeof(Aircraft), nameof(Aircraft.SpawnEjectingPilot)),
                prefix: new HarmonyMethod(patch, nameof(BeforeSeatSpawn)),
                postfix: new HarmonyMethod(patch, nameof(AfterSeatSpawn)),
                finalizer: new HarmonyMethod(patch, nameof(EndSeatSpawn)));
            harmony.Patch(AccessTools.Method(typeof(PilotDismounted), "OnStartServer"),
                prefix: new HarmonyMethod(patch, nameof(AssignRearEscapeActor)));
            harmony.Patch(AccessTools.Method(typeof(PilotDismounted), "OnStartClient"),
                postfix: new HarmonyMethod(patch, nameof(FollowRearEscapeActor)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), nameof(Aircraft.UserCode_RpcJettisonCanopy_1196305304)),
                postfix: new HarmonyMethod(patch, nameof(AfterPilotJettison)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), nameof(Aircraft.RpcJettisonCanopy)),
                prefix: new HarmonyMethod(patch, nameof(BeforePilotJettison)));
            harmony.Patch(AccessTools.Method(typeof(EjectionSeat), nameof(EjectionSeat.Fire)),
                prefix: new HarmonyMethod(patch, nameof(AlignRearRail)));
        }

        private void ReadRearEjectionInput()
        {
            var camera = CameraStateManager.i;
            if (Fs20WsoView.IsActive && camera && camera.allowInputs && !GameplayUI.GameIsPaused &&
                !DynamicMap.mapMaximized && !InputFieldChecker.InsideInputField && !Fs20WsoView.RadialMenuIsVisible &&
                GameManager.playerInput?.GetButtonDown("Eject") == true)
                RequestRearEjection();
        }

        internal void RequestRearEjection()
        {
            if (TryEjectSinglePlayerRearSeat()) return;
            if (guestLease != 0 && LiveSeat(WsoAircraft) && Send(Fs20CrewOp.EjectRear, guestAircraft, guestLease))
                notice = "Ejecting from rear seat…";
        }

        private void EjectRearSeat(Aircraft aircraft, Player wso)
        {
            if (!LiveSeat(aircraft) || !aircraft.IsServer || aircraft.HasEjected() || rearEjections.ContainsKey(aircraft)) return;
            rearEjections.Add(aircraft, wso);
            bool needsRail = aircraft.speed >= 10f;
            OpenRearEjectionCanopy(aircraft, needsRail);
            if (GameManager.gameState == GameState.Multiplayer)
            {
                var canopy = Message(Fs20CrewOp.RearEjectionCanopy, aircraft.NetId, action: needsRail ? (byte)1 : (byte)0);
                foreach (var observer in Observers(aircraft.Identity)) Reply(observer, canopy);
            }
            StartCoroutine(SpawnRearAfterCanopy(aircraft, needsRail));
        }

        private static void BeforePilotJettison(Aircraft __instance)
        {
            if (__instance.IsServer) AfterPilotJettison(__instance);
        }

        private static void AfterPilotJettison(Aircraft __instance)
        {
            if (Tandem(__instance) && __instance.pilots.Length == 2 && __instance.pilots[1] &&
                !__instance.pilots[1].dead && !__instance.pilots[1].ejected)
                OpenRearEjectionCanopy(__instance, __instance.speed >= 10f);
        }

        private static void OpenRearEjectionCanopy(Aircraft aircraft, bool needsRail)
        {
            if (needsRail) Fs20RearEjection.For(aircraft).Begin(EjectionCanopies(aircraft) ?? Array.Empty<Canopy>());
            else aircraft.OpenCanopies();
        }

        private IEnumerator SpawnRearAfterCanopy(Aircraft aircraft, bool needsRail)
        {
            try
            {
                if (needsRail)
                {
                    var assembly = Fs20RearEjection.For(aircraft);
                    while (LiveSeat(aircraft) && !aircraft.HasEjected() && !assembly.SeatPathClear)
                        yield return new WaitForFixedUpdate();
                }
                else yield return new WaitForSeconds(1f);
                // If the pilot has started tandem ejection, its native sequence fires both seats.
                if (LiveSeat(aircraft) && !aircraft.HasEjected()) aircraft.SpawnEjectingPilot(new PilotIndex(1));
            }
            finally { rearEjections.Remove(aircraft); }
        }

        private static bool BeforeSeatSpawn(Aircraft __instance, PilotIndex __0, out Player __state)
        {
            int index = __0.Index;
            __state = null;
            var service = Instance;
            if (!__instance) return false; // A delayed second seat can outlive its despawned airframe.
            if (!service || !Tandem(__instance) || !__instance.IsServer) return true;
            if (__instance.pilots == null || index < 0 || index >= __instance.pilots.Length || !__instance.pilots[index]) return false;
            if (__instance.pilots.Length != 2) return true;
            if (__instance.pilots[index].ejected) return false;
            var assembly = __instance.GetComponent<Fs20RearEjection>();
            if (assembly && assembly.Started && assembly.DeferSeat(index)) return false;
            if (index == 0)
            {
                var pilot = __instance.Player;
                if (pilot && pilot.Aircraft == __instance) __state = pilot;
                return true;
            }
            if (!service.rearEjections.TryGetValue(__instance, out __state))
            {
                if (service.SinglePlayerWsoAircraft == __instance) GameManager.GetLocalPlayer(out __state);
                else if (service.seats.TryGetValue(__instance.NetId, out Seat seat)) PlayerFor(seat.Guest, out __state);
            }
            if (__state)
            {
                service.spawningRearAircraft = __instance;
                service.spawningRearPlayer = __state;
            }
            return true;
        }

        private static void AlignRearRail(EjectionSeat __instance, UnitPart __0)
        {
            var escape = EscapeOccupant(__instance);
            if (!escape || escape.NetworkpilotNumber.Index != 1 ||
                !UnitRegistry.TryGetUnit((PersistentID?)escape.NetworkparentUnit, out Aircraft aircraft) ||
                !Tandem(aircraft)) return;
            var nozzle = SeatNozzle(__instance);
            var axis = aircraft.transform.TransformDirection(new Vector3(0f, 1.27f, -.093f)).normalized;
            // FirePhysics resets the actor's orientation to the cockpit on the rail.
            Vector3 corrected = escape.transform.TransformDirection(__0.transform.InverseTransformDirection(axis));
            nozzle.rotation = Quaternion.FromToRotation(nozzle.up, corrected) * nozzle.rotation;
            // The Vortex uses its native ejection seat on both rails.
            escape.gameObject.AddComponent<Fs20RearSeatPose>().Bind(__instance, aircraft.pilots[1], escape);
        }

        private static void AssignRearEscapeActor(PilotDismounted __instance)
        {
            var service = Instance;
            if (service && service.spawningRearPlayer && service.spawningRearAircraft && __instance.NetworkpilotNumber.Index == 1 &&
                __instance.NetworkparentUnit.Equals(service.spawningRearAircraft.persistentID))
                __instance.Networkplayer = service.spawningRearPlayer;
        }

        private static void AfterSeatSpawn(Aircraft __instance, PilotIndex __0, Player __state)
        {
            int index = __0.Index;
            if (!__state || !Instance || !__instance.pilots[index].ejected) return;
            Instance.ReportCrewEjection(__instance, __state);
            if (index == 1 && Instance.seats.TryGetValue(__instance.NetId, out Seat seat))
                Instance.Close(__instance.NetId, seat);
        }

        private static void EndSeatSpawn(Aircraft __instance)
        {
            var service = Instance;
            if (!service || service.spawningRearAircraft != __instance) return;
            service.spawningRearAircraft = null;
            service.spawningRearPlayer = null;
        }

        private static void FollowRearEscapeActor(PilotDismounted __instance)
        {
            var service = Instance;
            if (!service || __instance.NetworkpilotNumber.Index != 1 || !__instance.Networkplayer ||
                !__instance.Networkplayer.IsLocalPlayer) return;
            if (service.guestLease != 0) service.ClearGuest();
            if (service.SinglePlayerWsoAircraft) service.LeaveSinglePlayerWso();
            service.SetWindow(false);
            service.StartCoroutine(FollowAfterSpawn(__instance));
        }

        private static IEnumerator FollowAfterSpawn(PilotDismounted actor)
        {
            // The stock actor initializes on the next physics update.
            yield return new WaitForFixedUpdate();
            yield return null;
            var camera = CameraStateManager.i;
            if (actor && camera && GameManager.GetLocalPlayer(out Player local) && !local.Aircraft &&
                local == actor.Networkplayer)
                camera.SetFollowingUnit(actor);
        }
    }
}
