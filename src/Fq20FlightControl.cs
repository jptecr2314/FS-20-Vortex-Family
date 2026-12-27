using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using UnityEngine.UI;

namespace JpT.NuclearOption.VortexConventional
{
    internal static class Fq20FlightControl
    {
        private static readonly AccessTools.FieldRef<ControlsFilter.FlyByWire, float> MaximumPitchRate =
            AccessTools.FieldRefAccess<ControlsFilter.FlyByWire, float>("maxPitchAngularVel");
        private static readonly AccessTools.FieldRef<ControlsFilter.FlyByWire, float> AlphaLimit =
            AccessTools.FieldRefAccess<ControlsFilter.FlyByWire, float>("alphaLimiter");
        private static readonly Action<Pilot> StartNativeAi =
            AccessTools.MethodDelegate<Action<Pilot>>(AccessTools.Method(typeof(Pilot), "SetStartingAiState"));
        private static readonly Action<Player, PersistentID?> SetPlayerUnit =
            AccessTools.MethodDelegate<Action<Player, PersistentID?>>(AccessTools.PropertySetter(typeof(Player), nameof(Player.UnitID)));

        internal static bool IsDrone(Aircraft aircraft) => aircraft && aircraft.TryGetComponent<Fq20Unmanned>(out _);

        internal static void HideOccupant(Pilot pilot)
        {
            var seat = pilot.transform.Find("EjectionSeat");
            foreach (var renderer in pilot.GetComponentsInChildren<Renderer>(true))
                if (!seat || !renderer.transform.IsChildOf(seat)) renderer.enabled = false;
            foreach (var collider in pilot.GetComponentsInChildren<Collider>(true))
                if (!seat || !collider.transform.IsChildOf(seat)) collider.enabled = false;
        }

        internal static void Install(Harmony harmony)
        {
            harmony.PatchAll(typeof(RateCommand));
            harmony.PatchAll(typeof(OccupantVisibility));
            harmony.PatchAll(typeof(OccupantDamage));
            harmony.PatchAll(typeof(SeatEligibility));
            harmony.PatchAll(typeof(EjectionCommand));
            harmony.PatchAll(typeof(AircraftEjection));
            harmony.PatchAll(typeof(PlayerEjection));
            harmony.PatchAll(typeof(RemoteExitCommand));
            harmony.PatchAll(typeof(RemoteExitAcknowledgement));
            harmony.PatchAll(typeof(Blackout));
            harmony.PatchAll(typeof(LossOfConsciousness));
            harmony.PatchAll(typeof(CockpitShakeEvents));
            harmony.PatchAll(typeof(CockpitShake));
            harmony.PatchAll(typeof(CockpitInertia));
            Fq20Jamming.Install(harmony);
            AnBay.BindHud(harmony);
        }

        private static float TargetRate(float native, Aircraft aircraft, ControlInputs inputs, ControlsFilter.FlyByWire fbw)
        {
            if (!aircraft || !aircraft.rb || !aircraft.TryGetComponent<Fq20Unmanned>(out var drone)) return native;

            var body = aircraft.CockpitRB();
            if (!body) body = aircraft.rb;
            var inverse = Quaternion.Inverse(body.rotation);
            var flow = inverse * (body.velocity - aircraft.GetWindVelocity());
            var rates = inverse * body.angularVelocity;
            var acceleration = inverse * (aircraft.accel * 9.81f);
            if (!float.IsFinite(flow.sqrMagnitude) || !float.IsFinite(rates.sqrMagnitude) ||
                !float.IsFinite(acceleration.sqrMagnitude) || !float.IsFinite(inputs.pitch))
            {
                drone.PitchIncidence.Reset();
                return 0f;
            }
            float demand = Mathf.Clamp(inputs.pitch, -1f, 1f);
            float maximum = MaximumPitchRate(fbw);
            if (aircraft.gearDeployed)
                maximum *= Mathf.Lerp(.45f, 1f, Mathf.InverseLerp(65f, 135f, flow.z));

            float alpha = -Mathf.Atan2(flow.y, Mathf.Max(1f, flow.z)) * Mathf.Rad2Deg;
            float limit = AlphaLimit(fbw);
            if (flow.z <= 1f || flow.sqrMagnitude < 900f)
            {
                drone.PitchIncidence.Reset();
                float excess = Mathf.Abs(alpha) - limit;
                float reserve = alpha * demand < 0f ? 1f - Mathf.SmoothStep(0f, 1f, excess / 10f) : 1f;
                return demand * maximum * reserve;
            }

            // Request body rate relative to the flight path near the incidence
            // boundary. Braking before crossing it avoids a drop to zero
            // followed by a renewed full-rate pull as the nose falls back.
            float direction = demand > 0f ? -1f : 1f;
            float ceiling = direction * drone.PitchIncidence.ObserveIncidence(
                flow, acceleration, rates, alpha, direction * limit, Time.fixedDeltaTime);
            if (demand == 0f) return 0f;

            float signedAlpha = direction * alpha;
            float weight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(limit - 12f, limit - 4f, signedAlpha));
            float recovery = .20f * maximum * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(limit + 1f, limit + 8f, signedAlpha));
            float request = Mathf.Abs(demand) * maximum;
            float target = Mathf.Lerp(request, Mathf.Clamp(ceiling, -recovery, request), weight);
            return -direction * target;
        }

        [HarmonyPatch(typeof(ControlsFilter.FlyByWire), "Filter")]
        private static class RateCommand
        {
            // Keep the native Lerp/store pair intact for the released KR-67U transpiler.
            private static readonly AccessTools.FieldRef<ControlsFilter.FlyByWire,float> StoredPitch =
                AccessTools.FieldRefAccess<ControlsFilter.FlyByWire,float>("targetPitchAngVel");

            private static void ApplyStoredRate(ControlsFilter.FlyByWire fbw, Aircraft aircraft, ControlInputs inputs)
            {
                if (IsDrone(aircraft)) StoredPitch(fbw) = TargetRate(StoredPitch(fbw), aircraft, inputs, fbw);
            }

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code = new List<CodeInstruction>(instructions);
                var field = AccessTools.Field(typeof(ControlsFilter.FlyByWire), "targetPitchAngVel");
                var select = AccessTools.Method(typeof(RateCommand), nameof(ApplyStoredRate));
                int changes = 0;
                for (int i = 0; i < code.Count; i++)
                {
                    var store = code[i];
                    if (i > 0 && store.opcode == OpCodes.Stfld && Equals(store.operand, field) &&
                        code[i - 1].opcode == OpCodes.Call && code[i - 1].operand is MethodInfo blend &&
                        blend.DeclaringType == typeof(Mathf) && blend.Name == nameof(Mathf.Lerp))
                    {
                        yield return store;
                        yield return new CodeInstruction(OpCodes.Ldarg_0);
                        yield return new CodeInstruction(OpCodes.Ldarg_1);
                        yield return new CodeInstruction(OpCodes.Ldarg_2);
                        yield return new CodeInstruction(OpCodes.Call, select);
                        changes++;
                        continue;
                    }
                    yield return store;
                }
                if (changes != 1) throw new InvalidOperationException("FQ-20A native pitch-rate anchor changed.");
            }
        }

        [HarmonyPatch(typeof(Pilot), "TogglePilotVisibility")]
        private static class OccupantVisibility
        {
            private static void Postfix(Pilot __instance)
            {
                if (IsDrone(__instance.GetUnit() as Aircraft)) HideOccupant(__instance);
            }
        }

        [HarmonyPatch]
        private static class OccupantDamage
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(Pilot), nameof(Pilot.TakeGForceDamage));
                yield return AccessTools.Method(typeof(Pilot), nameof(Pilot.TakeWaterDamage));
                yield return AccessTools.Method(typeof(Pilot), nameof(Pilot.TakeDamage));
                yield return AccessTools.Method(typeof(Pilot), nameof(Pilot.ApplyDamage));
            }

            private static bool Prefix(Pilot __instance) => !IsDrone(__instance.GetUnit() as Aircraft);
        }

        [HarmonyPatch(typeof(Pilot), "HasEjectionSeat")]
        private static class SeatEligibility
        {
            private static bool Prefix(Pilot __instance, ref bool __result)
            {
                if (!IsDrone(__instance.GetUnit() as Aircraft)) return true;
                __result = false;
                return false;
            }
        }

        [HarmonyPatch(typeof(Pilot), "CommandEjection")]
        private static class EjectionCommand
        {
            private static bool Prefix(Pilot __instance, ref Cysharp.Threading.Tasks.UniTask __result)
            {
                if (!IsDrone(__instance.GetUnit() as Aircraft)) return true;
                __result = default;
                return false;
            }
        }

        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence))]
        private static class AircraftEjection
        {
            private static bool Prefix(Aircraft __instance)
            {
                if (!__instance.TryGetComponent<Fq20Unmanned>(out var drone)) return true;
                drone.QueueAiExit();
                return false;
            }
        }

        internal static bool CanRecoverOnGround(Aircraft drone) =>
            drone.speed < 2f && drone.IsLanded() && drone.NetworkHQ &&
            drone.transform.position.y > Datum.LocalSeaY &&
            drone.NetworkHQ.AnyNearAirbase(drone.transform.position, out _);

        private static void RequestPlayerEjection(Aircraft aircraft)
        {
            if (aircraft.TryGetComponent<Fq20Jamming>(out var link)) link.QueueExit();
            else aircraft.StartEjectionSequence();
        }

        private static bool TryHandOffToAi(Aircraft drone, Player player)
        {
            // An already locally simulated aircraft can continue with the same parts and stores.
            if (!player.IsLocalPlayer || !drone.LocalSim || drone.IsLanded() || !drone.NetworkHQ ||
                !drone.TryGetComponent<Fq20Jamming>(out var link) ||
                !UnitRegistry.TryGetPersistentUnit(drone.persistentID, out var persistent))
                return false;

            var parts = drone.GetAllParts();
            var pilot = drone.pilots[0];
            if (parts.Count == 0 || !parts.TrueForAll(part => part && part.hitPoints >= 100f && !part.IsDetached()) ||
                !pilot || pilot.dead || pilot.ejected || !link.CompleteExit())
                return false;

            pilot.player = null;
            pilot.playerControlled = false;
            persistent.player = null;
            drone.NetworkplayerRef = PlayerRef.Invalid;
            SetPlayerUnit(player, null);
            player.NetworkAirframeInUse = null;
            if (drone.Owner != null) drone.Identity.RemoveClientAuthority();
            StartNativeAi(pilot);
            if (pilot.currentState != pilot.AICombatState) pilot.SwitchState(pilot.AICombatState);
            return true;
        }

        [HarmonyPatch]
        private static class PlayerEjection
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(PilotPlayerState), "PlayerControls");
                yield return AccessTools.Method(typeof(RadialMenuAction), nameof(RadialMenuAction.TriggerAction));
            }

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var native = AccessTools.Method(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence));
                var request = AccessTools.Method(typeof(Fq20FlightControl), nameof(RequestPlayerEjection));
                return instructions.MethodReplacer(native, request);
            }
        }

        [HarmonyPatch(typeof(Aircraft), "UserCode_CmdStartEjectionSequence_1872290971")]
        private static class RemoteExitCommand
        {
            private static bool Prefix(Aircraft __instance)
            {
                if (!IsDrone(__instance)) return true;
                var drone = __instance;
                var player = drone.Player;
                // This is the server handler of the game's authority-required eject command.
                if (!drone.IsServer || drone.disabled || !player || player.Aircraft != drone ||
                    drone.Owner != player.Owner) return false;
                if (drone.TryGetComponent<AnBay>(out var an)) {
                    an.OperatorExit();
                    if (player.Aircraft == drone) player.RemoveAircraft(drone);
                    return false;
                }
                if (TryHandOffToAi(drone, player)) return false;

                if (CanRecoverOnGround(drone))
                    drone.ReturnToInventory();
                else
                    drone.DisableUnit();

                if (player.Aircraft == drone) player.RemoveAircraft(drone);
                return false;
            }
        }

        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.UnitDisabled))]
        private static class RemoteExitAcknowledgement
        {
            private static void Postfix(Aircraft __instance, bool __1)
            {
                if (__1 && __instance.TryGetComponent<Fq20Jamming>(out var link)) link.CompleteExit();
            }
        }

        [HarmonyPatch(typeof(GLOC), "SimulateGLOC")]
        private static class Blackout
        {
            private static bool Prefix(GLOC __instance, ref float __result, ref float ___bloodPressure,
                ref float ___stamina, ref bool ___conscious, Image ___blackoutImage)
            {
                if (!IsRemoteOperator(__instance)) return true;

                if (___bloodPressure != 1f || ___stamina != 1f || !___conscious ||
                    (___blackoutImage && ___blackoutImage.color.a > 0f))
                {
                    ___bloodPressure = ___stamina = 1f;
                    ___conscious = true;
                    if (___blackoutImage)
                    {
                        __instance.ResetGLOC();
                        ___blackoutImage.enabled = false;
                        AudioMixerVolume.SetMasterAudioFilterStrength(22000f);
                    }
                }
                __result = 1f;
                return false;
            }
        }

        private static bool IsRemoteOperator(GLOC state) =>
            state.TryGetComponent<Pilot>(out var pilot) && IsDrone(pilot.GetUnit() as Aircraft);

        [HarmonyPatch(typeof(GLOC), "LOC")]
        private static class LossOfConsciousness
        {
            private static bool Prefix(GLOC __instance, ref Cysharp.Threading.Tasks.UniTask __result)
            {
                if (!IsRemoteOperator(__instance)) return true;
                __result = default;
                return false;
            }
        }

        [HarmonyPatch]
        private static class CockpitShakeEvents
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(CameraCockpitState), "AddShake");
                yield return AccessTools.Method(typeof(CameraCockpitState), "CockpitCam_OnShake");
            }

            private static bool Prefix(Aircraft ___aircraft) => !IsDrone(___aircraft);
        }

        [HarmonyPatch(typeof(CameraCockpitState), "CameraShake")]
        private static class CockpitShake
        {
            private static bool Prefix(Aircraft ___aircraft, ref Vector3 __result)
            {
                if (!IsDrone(___aircraft)) return true;
                __result = Vector3.zero;
                return false;
            }
        }

        [HarmonyPatch(typeof(CameraCockpitState), "FixedUpdateState")]
        private static class CockpitInertia
        {
            private static readonly AccessTools.FieldRef<CameraStateManager, AudioSource> Rattle =
                AccessTools.FieldRefAccess<CameraStateManager, AudioSource>("cockpitRattle");

            private static bool Prefix(CameraStateManager __0, Aircraft ___aircraft, ref Vector3 ___camRelativePos,
                ref Vector3 ___camRelativeVel, ref Vector3 ___lowFreqShakeOffset, ref Vector3 ___highFreqShakeOffset,
                ref float ___lowFreqShake, ref float ___highFreqShake, ref float ___antiSlump)
            {
                if (!IsDrone(___aircraft)) return true;

                ___camRelativePos = ___camRelativeVel = ___lowFreqShakeOffset = ___highFreqShakeOffset = Vector3.zero;
                ___lowFreqShake = ___highFreqShake = ___antiSlump = 0f;
                var source = Rattle(__0);
                if (source && source.isPlaying) source.Stop();
                AoAFeedback.RunAoAFeedback(___aircraft);
                return false;
            }
        }
    }
}
