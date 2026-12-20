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
        private sealed class SinglePlayerSortie
        {
            internal Player Player;
            internal OwnedAirframe Airframe;
            internal float Deadline;
            internal Aircraft Aircraft;
            internal Airbase Airbase;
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
        private readonly Dictionary<Aircraft, SinglePlayerSortie> singlePlayerSorties =
            new Dictionary<Aircraft, SinglePlayerSortie>();
        private readonly WeaponSelection aiWeapons = new WeaponSelection(), wsoWeapons = new WeaponSelection();
        private SinglePlayerSortie pendingSinglePlayerSortie, returningSinglePlayerSortie;
        private Aircraft singlePlayerRearAircraft;
        private bool runningNativeAi;
        private float singlePlayerBailoutDeadline;
        private string soloBoardingNotice;

        internal string SoloBoardingNotice => soloBoardingNotice;
        internal void DismissSoloBoardingNotice() => soloBoardingNotice = null;

        private Aircraft SinglePlayerWsoAircraft => GameManager.gameState == GameState.SinglePlayer
            ? singlePlayerRearAircraft : null;

        internal static bool IsSinglePlayerWso(Aircraft aircraft) => Instance && aircraft &&
            Instance.SinglePlayerWsoAircraft == aircraft;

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
            if (GameManager.gameState != GameState.SinglePlayer || pendingSinglePlayerSortie != null ||
                !TandemDefinition(definition) || !GameManager.GetLocalPlayer(out Player local) || local.Aircraft ||
                local.AircraftSpawnPending || !NetworkManagerNuclearOption.i ||
                !NetworkManagerNuclearOption.i.Server.Active) return false;
            for (int i = local.OwnedAirframes.Count - 1; i >= 0; i--)
            {
                OwnedAirframe owned = local.OwnedAirframes[i];
                if (owned.Definition != definition) continue;
                pendingSinglePlayerSortie = new SinglePlayerSortie
                {
                    Player = local, Airframe = owned, Airbase = airbase, Deadline = Time.unscaledTime + 30f
                };
                return true;
            }
            return false;
        }

        private static bool TandemDefinition(AircraftDefinition definition) => definition &&
            Fs20EPlugin.IsEFamily(definition.jsonKey);

        private static void BeforeSinglePlayerSpawn(ref Player player, GameObject prefab, Hangar spawningHangar,
            out SinglePlayerSortie __state)
        {
            __state = null;
            if (GameManager.gameState != GameState.SinglePlayer || !Instance || !player || !spawningHangar || !prefab)
                return;
            var pending = Instance.pendingSinglePlayerSortie;
            if (pending == null || pending.Aircraft || pending.Player != player ||
                pending.Airframe.Definition.unitPrefab != prefab) return;
            // The normal hangar request still vets the loadout and charges the owned airframe.
            __state = pending;
            player = null;
        }

        private static void AfterSinglePlayerSpawn(Aircraft __result, SinglePlayerSortie __state)
        {
            if (__state == null || !__result || !Instance) return;
            __state.Aircraft = __result;
            __state.Deadline = Time.unscaledTime + 5f;
            Instance.singlePlayerSorties[__result] = __state;
        }

        private static void TrackSinglePlayerSpawnRequest(AircraftDefinition definition, ref UniTask<bool> __result)
        {
            if (GameManager.gameState != GameState.SinglePlayer || !Instance) return;
            var pending = Instance.pendingSinglePlayerSortie;
            if (pending != null && pending.Airframe.Definition == definition)
                __result = Instance.WaitForSinglePlayerSpawnRequest(__result, pending);
        }

        private async UniTask<bool> WaitForSinglePlayerSpawnRequest(UniTask<bool> request, SinglePlayerSortie pending)
        {
            bool accepted = false;
            try { return accepted = await request; }
            finally
            {
                if (!accepted && !pending.Aircraft && pendingSinglePlayerSortie == pending)
                    pendingSinglePlayerSortie = null;
            }
        }

        private static void BeforeSinglePlayerReturn(Aircraft __instance, out SinglePlayerSortie __state)
        {
            __state = null;
            if (Instance && Instance.singlePlayerSorties.TryGetValue(__instance, out __state))
                Instance.returningSinglePlayerSortie = __state;
        }

        private static void AfterSinglePlayerReturn(SinglePlayerSortie __state)
        {
            if (Instance && __state != null && Instance.returningSinglePlayerSortie == __state)
                Instance.returningSinglePlayerSortie = null;
        }

        private static bool ReturnSinglePlayerAirframe(FactionHQ __instance, UnitDefinition unitDefinition, int amount)
        {
            var sortie = Instance ? Instance.returningSinglePlayerSortie : null;
            if (sortie == null || !sortie.Aircraft || sortie.Aircraft.NetworkHQ != __instance ||
                sortie.Airframe.Definition != unitDefinition || amount != 1) return true;
            // This AI sortie spent the player's airframe, so return it to that inventory.
            Instance.singlePlayerSorties.Remove(sortie.Aircraft);
            if (!sortie.Player || sortie.Player.HQ != __instance) return true;
            sortie.Player.OwnedAirframes.Add(sortie.Airframe);
            return false;
        }

        private static bool BeforeSinglePlayerAiFire(Pilot __instance) => !IsSinglePlayerWso(__instance.aircraft);

        private static bool BeforeSinglePlayerCountermeasure(Aircraft __instance) => !IsSinglePlayerWso(__instance) ||
            __instance.TryGetComponent<Fs20WsoCountermeasurePulse>(out var pulse) && pulse.Writing;

        private static bool BeforeSinglePlayerAiFlares(CountermeasureManager __instance) =>
            !IsSinglePlayerWso(CountermeasureAircraft(__instance));

        private static bool BeforeSinglePlayerAiTargetReport(WeaponManager __instance) => !Instance ||
            !Instance.runningNativeAi || !Instance.SinglePlayerWsoAircraft ||
            Instance.SinglePlayerWsoAircraft.weaponManager != __instance;

        private static void BeforeSinglePlayerAi(AIPilotCombatModes __instance, out bool __state)
        {
            Aircraft plane = CombatAircraft(__instance);
            __state = IsSinglePlayerWso(plane) && !Instance.runningNativeAi && plane.weaponManager;
            if (!__state) return;
            Instance.runningNativeAi = true;
            Instance.aiWeapons.Apply(plane.weaponManager);
        }

        private static void AfterSinglePlayerAi(AIPilotCombatModes __instance, bool __state)
        {
            if (!__state || !Instance) return;
            Instance.runningNativeAi = false;
            var plane = CombatAircraft(__instance);
            if (!IsSinglePlayerWso(plane) || !plane.weaponManager) return;
            Instance.aiWeapons.Capture(plane.weaponManager);
            Instance.wsoWeapons.Apply(plane.weaponManager);
        }

        private void UpdateSinglePlayerWso()
        {
            if (GameManager.gameState != GameState.SinglePlayer)
            {
                pendingSinglePlayerSortie = null;
                singlePlayerSorties.Clear();
                if (!ReferenceEquals(singlePlayerRearAircraft, null)) LeaveSinglePlayerWso();
                return;
            }

            var pending = pendingSinglePlayerSortie;
            if (pending != null)
            {
                if (pending.Aircraft)
                {
                    if (pending.Player && !pending.Player.Aircraft && pending.Player.AirframeInUse.HasValue &&
                        pending.Player.AirframeInUse.Value.Equals(pending.Airframe))
                        pending.Player.NetworkAirframeInUse = null;
                    if (LiveSeat(pending.Aircraft) && pending.Aircraft.weaponManager && Fs20WsoView.Enter(pending.Aircraft))
                    {
                        singlePlayerRearAircraft = pending.Aircraft;
                        singlePlayerBailoutDeadline = 0f;
                        aiWeapons.Capture(singlePlayerRearAircraft.weaponManager);
                        wsoWeapons.Capture(singlePlayerRearAircraft.weaponManager);
                        pendingSinglePlayerSortie = null;
                        soloBoardingNotice = null;
                        SetWindow(false);
                    }
                }
                if (pendingSinglePlayerSortie == pending && Time.unscaledTime >= pending.Deadline)
                {
                    pendingSinglePlayerSortie = null;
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
            if (accepted && plane.weaponManager) wsoWeapons.Capture(plane.weaponManager);
            if (!accepted && action == Fs20WsoAction.JammerOn) jammerRequested = false;
            notice = accepted ? "Command sent to aircraft." : "Command blocked by aircraft systems.";
            return true;
        }

        private void LeaveSinglePlayerWso()
        {
            var plane = singlePlayerRearAircraft;
            Fs20WsoControls.Release(plane);
            singlePlayerRearAircraft = null;
            jammerRequested = false;
            contacts = System.Array.Empty<Unit>();
            if (plane && plane.weaponManager && !runningNativeAi) aiWeapons.Apply(plane.weaponManager);
            wsoWeapons.Targets.Clear();
            aiWeapons.Targets.Clear();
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
