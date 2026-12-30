using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption;
using NuclearOption.Networking;
using UnityEngine;

namespace Vortex.StrikeCrew
{
    public sealed partial class Fs20Multicrew
    {
        private sealed class AiSortie
        {
            internal Player Player;
            internal OwnedAirframe Airframe;
            internal float Deadline;
            internal Aircraft Aircraft;
            internal Airbase Airbase;
            internal readonly WeaponSelection PilotSelection = new WeaponSelection(), WsoSelection = new WeaponSelection();
            internal bool RunningAi, Controlled;
            internal readonly Route Plan = new Route();

            internal void BeginControl()
            {
                PilotSelection.Capture(Aircraft.weaponManager);
                WsoSelection.Capture(Aircraft.weaponManager);
                Controlled = true;
            }

            internal void EndControl()
            {
                Plan.Clear();
                Controlled = false;
                Fs20WsoControls.Release(Aircraft);
                if (Aircraft && Aircraft.weaponManager && !RunningAi) PilotSelection.Apply(Aircraft.weaponManager);
                WsoSelection.Targets.Clear();
                PilotSelection.Targets.Clear();
            }
        }

        private sealed class WeaponSelection
        {
            internal WeaponStation Station;
            internal readonly List<Unit> Targets = new List<Unit>();

            internal void Capture(WeaponManager weapons)
            {
                Station = weapons.currentWeaponStation;
                Targets.Clear();
                Targets.AddRange(weapons.GetTargetList());
            }

            internal void Apply(WeaponManager weapons)
            {
                weapons.currentWeaponStation = Station;
                var targets = weapons.GetTargetList();
                targets.Clear();
                targets.AddRange(Targets);
            }
        }

        private static readonly AccessTools.FieldRef<PilotBaseState, Aircraft> CombatAircraft =
            AccessTools.FieldRefAccess<PilotBaseState, Aircraft>("aircraft");
        private static readonly AccessTools.FieldRef<CountermeasureManager, Aircraft> CountermeasureAircraft =
            AccessTools.FieldRefAccess<CountermeasureManager, Aircraft>("aircraft");
        private readonly Dictionary<Aircraft, AiSortie> aiSorties =
            new Dictionary<Aircraft, AiSortie>();
        private AiSortie pendingSoloSortie, returningAiSortie;
        private Aircraft singlePlayerRearAircraft;
        private AiSortie soloControl;
        private float singlePlayerBailoutDeadline;
        private string soloBoardingNotice;

        internal string SoloBoardingNotice => soloBoardingNotice;
        internal void DismissSoloBoardingNotice() => soloBoardingNotice = null;

        private Aircraft SinglePlayerWsoAircraft => GameManager.gameState == GameState.SinglePlayer
            ? singlePlayerRearAircraft : null;

        private static AiSortie ControlledSortie(Aircraft aircraft) =>
            Instance && aircraft && Instance.aiSorties.TryGetValue(aircraft, out var sortie) &&
            sortie.Controlled ? sortie : null;

        internal static bool IsAiWso(Aircraft aircraft) => ControlledSortie(aircraft) != null;

        private void InstallSinglePlayerWso(Harmony harmony)
        {
            // BOTE creates the aircraft in its prefix and skips the original spawn.
            // Reserve the AI pilot before it reads the player argument, in either load order.
            var boarding = SoloPatch(nameof(BeforeSinglePlayerSpawn));
            boarding.before = new[] { "com.minec.bote" };
            harmony.Patch(AccessTools.Method(typeof(Spawner), nameof(Spawner.SpawnAircraft)),
                prefix: boarding, postfix: SoloPatch(nameof(AfterSinglePlayerSpawn)));
            harmony.Patch(AccessTools.Method(typeof(Spawner), nameof(Spawner.RequestSpawnAtAirbase)),
                postfix: SoloPatch(nameof(TrackSinglePlayerSpawnRequest)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), nameof(Aircraft.ReturnToInventory)),
                prefix: SoloPatch(nameof(BeforeSinglePlayerReturn)), finalizer: SoloPatch(nameof(AfterSinglePlayerReturn)));
            harmony.Patch(AccessTools.Method(typeof(FactionHQ), nameof(FactionHQ.AddSupplyUnit)),
                prefix: SoloPatch(nameof(ReturnSinglePlayerAirframe)));
            harmony.Patch(AccessTools.Method(typeof(Pilot), nameof(Pilot.Fire)),
                prefix: SoloPatch(nameof(BeforeSinglePlayerAiFire)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), nameof(Aircraft.Countermeasures)),
                prefix: SoloPatch(nameof(BeforeSinglePlayerCountermeasure)));
            harmony.Patch(AccessTools.Method(typeof(CountermeasureManager), nameof(CountermeasureManager.PopFlares)),
                prefix: SoloPatch(nameof(BeforeSinglePlayerAiFlares)));
            harmony.Patch(AccessTools.Method(typeof(WeaponManager), nameof(WeaponManager.TargetListChanged)),
                prefix: SoloPatch(nameof(BeforeSinglePlayerAiTargetReport)));
            foreach (string method in new[] { nameof(AIPilotCombatModes.FixedUpdateState),
                "AIPilotCombatState_On1sInterval", "AIPilotCombatState_On5sInterval", "AICombat_OnRegisterMissile" })
                harmony.Patch(AccessTools.Method(typeof(AIPilotCombatModes), method),
                    prefix: SoloPatch(nameof(BeforeSinglePlayerAi)), finalizer: SoloPatch(nameof(AfterSinglePlayerAi)));
        }

        private static HarmonyMethod SoloPatch(string name) => new HarmonyMethod(typeof(Fs20Multicrew), name);

        internal bool PrepareSinglePlayerWso(AircraftDefinition definition, Airbase airbase)
        {
            if (GameManager.gameState != GameState.SinglePlayer || pendingSoloSortie != null ||
                !TandemDefinition(definition) || !GameManager.GetLocalPlayer(out Player local) || local.Aircraft ||
                local.AircraftSpawnPending || !NetworkManagerNuclearOption.i ||
                !NetworkManagerNuclearOption.i.Server.Active) return false;
            for (int i = local.OwnedAirframes.Count - 1; i >= 0; i--)
            {
                OwnedAirframe owned = local.OwnedAirframes[i];
                if (owned.Definition != definition) continue;
                pendingSoloSortie = new AiSortie
                {
                    Player = local, Airframe = owned, Airbase = airbase, Deadline = Time.unscaledTime + 30f
                };
                return true;
            }
            return false;
        }

        private static bool TandemDefinition(AircraftDefinition definition) => definition &&
            Fs20Multicrew.Matches(definition);

        private static void BeforeSinglePlayerSpawn(ref Player player, GameObject prefab, Hangar spawningHangar,
            out AiSortie __state)
        {
            __state = null;
            if (!Instance || !player || !spawningHangar || !prefab) return;
            AiSortie pending;
            if (GameManager.gameState == GameState.SinglePlayer) pending = Instance.pendingSoloSortie;
            else if (GameManager.gameState == GameState.Multiplayer && player.IsServer && player.Owner != null &&
                Instance.crewQueue.TryGetValue(player.Owner, out var entry) && entry.Team == player.HQ &&
                entry.AsWso && entry.Partner == null && !player.Aircraft) pending = entry.Ai;
            else return;
            if (pending == null || !ReferenceEquals(pending.Aircraft, null) || pending.Player != player ||
                pending.Airframe.Definition.unitPrefab != prefab) return;
            // The normal hangar request still vets the loadout and charges the owned airframe.
            __state = pending;
            player = null;
        }

        private static void AfterSinglePlayerSpawn(Aircraft __result, AiSortie __state)
        {
            if (__state == null || !__result || !Instance) return;
            __state.Aircraft = __result;
            __state.Deadline = Time.unscaledTime + 5f;
            Instance.aiSorties[__result] = __state;
        }

        private static void TrackSinglePlayerSpawnRequest(AircraftDefinition definition, ref UniTask<bool> __result)
        {
            if (!Instance) return;
            if (GameManager.gameState == GameState.Multiplayer && Instance.LaunchingAi && TandemDefinition(definition))
                __result = Instance.WaitForAiSpawn(__result, Instance.queueSequence);
            if (GameManager.gameState != GameState.SinglePlayer) return;
            var pending = Instance.pendingSoloSortie;
            if (pending != null && pending.Airframe.Definition == definition)
                __result = Instance.WaitForSinglePlayerSpawnRequest(__result, pending);
        }

        private async UniTask<bool> WaitForAiSpawn(UniTask<bool> request, uint sequence)
        {
            bool accepted = false;
            try { return accepted = await request; }
            finally
            {
                if (!accepted && LaunchingAi && queueSequence == sequence)
                {
                    CancelQueue();
                    queueStatus = "Launch declined. Check the loadout and airbase.";
                }
            }
        }

        private async UniTask<bool> WaitForSinglePlayerSpawnRequest(UniTask<bool> request, AiSortie pending)
        {
            bool accepted = false;
            try { return accepted = await request; }
            finally
            {
                if (!accepted && !pending.Aircraft && pendingSoloSortie == pending)
                    pendingSoloSortie = null;
            }
        }

        private static void BeforeSinglePlayerReturn(Aircraft __instance, out AiSortie __state)
        {
            __state = null;
            if (Instance && Instance.aiSorties.TryGetValue(__instance, out __state))
                Instance.returningAiSortie = __state;
        }

        private static void AfterSinglePlayerReturn(AiSortie __state)
        {
            if (Instance && __state != null && Instance.returningAiSortie == __state)
                Instance.returningAiSortie = null;
        }

        private static bool ReturnSinglePlayerAirframe(FactionHQ __instance, UnitDefinition unitDefinition, int amount)
        {
            var sortie = Instance ? Instance.returningAiSortie : null;
            if (sortie == null || !sortie.Aircraft || sortie.Aircraft.NetworkHQ != __instance ||
                sortie.Airframe.Definition != unitDefinition || amount != 1) return true;
            // This AI sortie spent the player's airframe, so return it to that inventory.
            Instance.aiSorties.Remove(sortie.Aircraft);
            if (!sortie.Player || sortie.Player.HQ != __instance) return true;
            sortie.Player.OwnedAirframes.Add(sortie.Airframe);
            return false;
        }

        private static bool BeforeSinglePlayerAiFire(Pilot __instance) => !IsAiWso(__instance.aircraft);

        private static bool BeforeSinglePlayerCountermeasure(Aircraft __instance) => !IsAiWso(__instance) ||
            __instance.TryGetComponent<Fs20WsoCountermeasurePulse>(out var pulse) && pulse.Writing;

        private static bool BeforeSinglePlayerAiFlares(CountermeasureManager __instance) =>
            !IsAiWso(CountermeasureAircraft(__instance));

        private static bool BeforeSinglePlayerAiTargetReport(WeaponManager __instance)
        {
            if (Instance)
                foreach (var sortie in Instance.aiSorties.Values)
                    if (sortie.RunningAi && sortie.Aircraft && sortie.Aircraft.weaponManager == __instance) return false;
            return true;
        }

        private static void BeforeSinglePlayerAi(AIPilotCombatModes __instance, out AiSortie __state)
        {
            __state = null;
            var plane = CombatAircraft(__instance);
            var sortie = ControlledSortie(plane);
            if (sortie == null || sortie.RunningAi || !plane.weaponManager) return;
            __state = sortie;
            sortie.RunningAi = true;
            sortie.PilotSelection.Apply(plane.weaponManager);
        }

        private static void AfterSinglePlayerAi(AiSortie __state)
        {
            if (__state == null) return;
            __state.RunningAi = false;
            var plane = __state.Aircraft;
            if (!__state.Controlled || !plane || !plane.weaponManager) return;
            __state.PilotSelection.Capture(plane.weaponManager);
            __state.WsoSelection.Apply(plane.weaponManager);
        }

        private static void ClearAirframeInUse(AiSortie pending)
        {
            if (pending.Player && !pending.Player.Aircraft && pending.Player.AirframeInUse.HasValue &&
                pending.Player.AirframeInUse.Value.Equals(pending.Airframe))
                pending.Player.NetworkAirframeInUse = null;
        }

        private void UpdateSinglePlayerWso()
        {
            if (GameManager.gameState != GameState.SinglePlayer)
            {
                pendingSoloSortie = null;
                if (GameManager.gameState != GameState.Multiplayer) aiSorties.Clear();
                if (!ReferenceEquals(singlePlayerRearAircraft, null)) LeaveSinglePlayerWso();
                return;
            }

            var pending = pendingSoloSortie;
            if (pending != null)
            {
                if (pending.Aircraft)
                {
                    ClearAirframeInUse(pending);
                    if (LiveSeat(pending.Aircraft) && pending.Aircraft.weaponManager && Fs20WsoView.Enter(pending.Aircraft))
                    {
                        singlePlayerRearAircraft = pending.Aircraft;
                        singlePlayerBailoutDeadline = 0f;
                        soloControl = pending;
                        pending.BeginControl();
                        pendingSoloSortie = null;
                        soloBoardingNotice = null;
                        SetWindow(false);
                    }
                }
                if (pendingSoloSortie == pending && Time.unscaledTime >= pending.Deadline)
                {
                    pendingSoloSortie = null;
                    var plane = pending.Aircraft;
                    bool recovered = plane && plane.IsServer && !plane.disabled && plane.IsLanded() &&
                        plane.NetworkHQ == pending.Player?.HQ;
                    if (recovered) plane.ReturnToInventory();
                    soloBoardingNotice = recovered ? "Rear view unavailable. Airframe returned to inventory." :
                        "Rear view unavailable. If the aircraft departed, the AI will continue the sortie.";
                    if (pending.Airbase && !pending.Airbase.UnitDestroyed() && GameplayUI.i && pending.Player &&
                        !pending.Player.Aircraft && pending.Player.HQ == pending.Airbase.CurrentHQ)
                    {
                        GameplayUI.i.SelectAirbase(pending.Airbase);
                        GameplayUI.i.SelectAircraft();
                    }
                }
            }

            if (!ReferenceEquals(singlePlayerRearAircraft, null) &&
                (!LiveSeat(singlePlayerRearAircraft) || GameManager.GetLocalAircraft(out var localAircraft) && localAircraft ||
                 !Fs20WsoView.KeepSeat(singlePlayerRearAircraft)) && !AwaitingSinglePlayerBailout())
                LeaveSinglePlayerWso();
        }

        private bool AwaitingSinglePlayerBailout()
        {
            var plane = singlePlayerRearAircraft;
            if (!plane || plane.pilots[1].dead || plane.pilots[1].ejected ||
                !plane.HasEjected() && !plane.pilots[0].dead) return false;
            if (singlePlayerBailoutDeadline == 0f) singlePlayerBailoutDeadline = Time.unscaledTime + 4f;
            return Time.unscaledTime < singlePlayerBailoutDeadline;
        }

        private bool TrySinglePlayerWsoAction(Fs20WsoAction action, uint argument)
        {
            var plane = SinglePlayerWsoAircraft;
            if (!plane) return false;
            var targets = plane.weaponManager ? plane.weaponManager.GetTargetList() : null;
            uint expected = action == Fs20WsoAction.Fire && targets?.Count == 1 && targets[0] ? targets[0].NetId : 0;
            bool accepted = LiveSeat(plane) && Fs20WsoControls.Execute(plane, action, argument, expected);
            if (accepted && plane.weaponManager) soloControl.WsoSelection.Capture(plane.weaponManager);
            if (!accepted && action == Fs20WsoAction.JammerOn) jammerRequested = false;
            notice = accepted ? "Command sent to aircraft." : "Command blocked by aircraft systems.";
            return true;
        }

        private void LeaveSinglePlayerWso()
        {
            soloControl?.EndControl();
            soloControl = null;
            singlePlayerRearAircraft = null;
            jammerRequested = false;
            contacts = System.Array.Empty<Unit>();
            Fs20WsoView.Exit();
            SetWindow(false);
        }

        private bool TryEjectSinglePlayerRearSeat()
        {
            var plane = SinglePlayerWsoAircraft;
            if (!LiveSeat(plane) || !GameManager.GetLocalPlayer(out Player local)) return false;
            EjectRearSeat(plane, local);
            return true;
        }
    }
}
