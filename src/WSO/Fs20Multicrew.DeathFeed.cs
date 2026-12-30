using Vortex.StrikeCrew.Networking;
using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.UIStyleSystem;
using UnityEngine;

namespace Vortex.StrikeCrew
{
    public sealed partial class Fs20Multicrew
    {
        private struct KillLabel
        {
            internal PersistentUnit Unit;
            internal string Name;
            internal Player Player;
        }

        private readonly Dictionary<uint, Fs20CrewMessage> crewLosses = new Dictionary<uint, Fs20CrewMessage>();
        private Fs20CrewMessage pendingCrewKill;
        private static readonly AccessTools.FieldRef<Unit, Dictionary<PersistentID, float>> DamageCredit =
            AccessTools.FieldRefAccess<Unit, Dictionary<PersistentID, float>>("damageCredit");
        private static Func<FactionHQ, Color> feedFactionColor;

        private static void InstallCrewDeathFeed(Harmony harmony)
        {
            feedFactionColor = AccessTools.MethodDelegate<Func<FactionHQ, Color>>(
                AccessTools.Method(typeof(MessageManager), "ColorFromFaction"));
            harmony.Patch(AccessTools.Method(typeof(Unit), "ReportKilled", new[] { typeof(KillCause) }),
                transpiler: new HarmonyMethod(typeof(Fs20Multicrew), nameof(BeforePlayerRewards)));
            harmony.Patch(AccessTools.Method(typeof(MessageManager), nameof(MessageManager.RpcKillMessage)),
                prefix: new HarmonyMethod(typeof(Fs20Multicrew), nameof(AnnounceCrewLoss)));
            harmony.Patch(AccessTools.GetDeclaredMethods(typeof(MessageManager)).Find(m => m.Name.StartsWith("UserCode_RpcKillMessage_", StringComparison.Ordinal)),
                prefix: new HarmonyMethod(typeof(Fs20Multicrew), nameof(SetCrewKillLabel)),
                finalizer: new HarmonyMethod(typeof(Fs20Multicrew), nameof(RestoreCrewKillLabel)));
        }

        // Resolve the current crew on the authority only. A client never sends a score or a claim.
        private bool AttackingCrew(PersistentID id, FactionHQ victim, out Player pilot, out Player wso)
        {
            pilot = wso = null;
            if (!victim || !id.TryGetUnit(out Unit source) || !(source is Aircraft plane) ||
                !plane.IsServer || !LiveSeat(plane) || plane.NetworkHQ == victim || !plane.NetworkHQ) return false;
            if (GameManager.gameState == GameState.SinglePlayer)
            {
                wso = ControlledSortie(plane)?.Player;
                return wso && wso.HQ == plane.NetworkHQ && !wso.Aircraft;
            }
            if (GameManager.gameState != GameState.Multiplayer ||
                !seats.TryGetValue(plane.NetId, out Seat seat) || seat.Aircraft != plane ||
                seat.Guest == null || !CanBoard(seat.Guest, seat) || !PlayerFor(seat.Guest, out wso)) return false;
            pilot = plane.Player;
            return seat.Ai != null || (pilot && pilot != wso && pilot.HQ == plane.NetworkHQ);
        }

        // At this point the game has already paid the faction. Edit only the per-player
        // factors before the stock loop calculates score, allocation and notifications.
        private static IEnumerable<CodeInstruction> BeforePlayerRewards(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var enumerate = AccessTools.Method(typeof(Dictionary<Player, float>), "GetEnumerator", Type.EmptyTypes);
            var reward = AccessTools.Method(typeof(FactionHQ), "ReportKillAction");
            int at = code.FindIndex(i => i.Calls(enumerate));
            if (at < 0 || at != code.FindLastIndex(i => i.Calls(enumerate)) ||
                reward == null || code.FindIndex(i => i.Calls(reward)) <= at)
            {
                Debug.LogWarning("[FS-20 WSO] Unknown kill reward loop. Keeping native rewards.");
                return code;
            }
            code.InsertRange(at, new[] {
                new CodeInstruction(OpCodes.Dup).MoveLabelsFrom(code[at]),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Fs20Multicrew), nameof(ShareCrewCredit)))
            });
            return code;
        }

        private static void ShareCrewCredit(Dictionary<Player, float> credits, Unit target)
        {
            var service = Instance;
            if (!service || !target.IsServer || (service.seats.Count == 0 && service.aiSorties.Count == 0) ||
                !UnitRegistry.TryGetPersistentUnit(target.persistentID, out var victim)) return;
            var damage = DamageCredit(target);
            if (damage == null || damage.Count == 0) return;
            float total = 0f;
            foreach (var amount in damage.Values) total += amount;
            if (!(total > 0f) || float.IsInfinity(total)) return;

            // Match Unit.ReportKilled's per-source cutoff and denominator, including other attackers.
            // Only transfer this aircraft's contribution. A pilot can have damage from a prior sortie.
            var hq = victim.GetHQ();
            foreach (var entry in damage)
            {
                float share = entry.Value / total;
                if (!(share >= .01f && share <= 1f) ||
                    !service.AttackingCrew(entry.Key, hq, out var pilot, out var wso) ||
                    !UnitRegistry.TryGetPersistentUnit(entry.Key, out var attacker) ||
                    attacker.GetHQ() != wso.HQ || (attacker.player && attacker.player != pilot && attacker.player != wso))
                    continue;
                if (!pilot && attacker.player == wso) continue;
                float portion = pilot ? share * .5f : share;
                if (attacker.player)
                {
                    if (!credits.TryGetValue(attacker.player, out float original) || original < portion) continue;
                    credits[attacker.player] = original - portion;
                }
                if (attacker.player != wso) AddCredit(credits, wso, portion);
                if (pilot && attacker.player != pilot) AddCredit(credits, pilot, portion);
            }
        }

        private static void AddCredit(Dictionary<Player, float> credits, Player player, float portion)
        {
            credits.TryGetValue(player, out float current);
            credits[player] = current + portion;
        }

        private static void AnnounceCrewLoss(MessageManager __instance, PersistentID killerID, PersistentID killedID, KillType killedType)
        {
            var service = Instance;
            if (!service || !__instance.IsServer || GameManager.gameState != GameState.Multiplayer) return;
            if (killerID.IsValid && UnitRegistry.TryGetPersistentUnit(killedID, out var victim) &&
                service.AttackingCrew(killerID, victim.GetHQ(), out var front, out var rear))
            {
                var kill = Message(Fs20CrewOp.CrewKill, killerID.Id, front ? front.NetId : 0, target: rear.NetId);
                kill.ExpectedTarget = killedID.Id;
                service.SendFeedMetadata(__instance, kill);
            }
            if (killedType != KillType.Aircraft || !killedID.TryGetUnit(out Unit killed) ||
                !(killed is Aircraft plane) || !Tandem(plane) ||
                !service.seats.TryGetValue(plane.NetId, out Seat seat) || seat.Aircraft != plane ||
                plane.pilots == null || plane.pilots.Length != 2 || !plane.pilots[0] || !plane.pilots[1] ||
                plane.pilots[0].ejected || plane.pilots[1].ejected ||
                !PlayerFor(seat.Pilot, out Player pilot) || !PlayerFor(seat.Guest, out Player wso) ||
                plane.Player != pilot || plane.NetworkHQ != wso.HQ)
                return;

            var loss = Message(Fs20CrewOp.CrewLoss, killedID.Id, pilot.NetId, target: wso.NetId);
            service.SendFeedMetadata(__instance, loss);
        }

        private void SendFeedMetadata(MessageManager messages, Fs20CrewMessage message)
        {
            var local = messages.Server.LocalPlayer;
            foreach (var observer in Observers(messages.Identity))
            {
                if (observer != local)
                    Reply(observer, message);
                else if (messages.IsClient)
                {
                    // A listen host renders the stock RPC synchronously rather than receiving it on the network.
                    if (message.Operation == Fs20CrewOp.CrewLoss) ReceiveCrewLoss(message);
                    else if (message.Operation == Fs20CrewOp.CrewKill) pendingCrewKill = message;
                    else ReceiveCrewEjection(message);
                }
            }
        }

        private void ReceiveCrewLoss(Fs20CrewMessage message)
        {
            if (message.Aircraft != 0 && message.Lease != 0 && message.Target != 0 && message.Lease != message.Target)
                crewLosses[message.Aircraft] = message;
        }

        private static Player FeedPlayer(uint id)
        {
            var manager = NetworkManagerNuclearOption.i;
            var world = manager ? manager.Client?.World : null;
            return id != 0 && world != null && world.TryGetIdentity(id, out NetworkIdentity identity) && identity
                ? identity.GetComponent<Player>() : null;
        }

        private struct FeedLabels
        {
            internal KillLabel Attacker, Victim;
        }

        private static void SetCrewKillLabel(PersistentID killerID, PersistentID killedID, KillType killedType, out FeedLabels __state)
        {
            __state = default;
            var service = Instance;
            if (!service) return;
            var kill = service.pendingCrewKill;
            service.pendingCrewKill = default;
            if (killerID.IsValid && killerID.Id != killedID.Id)
            {
                if (GameManager.gameState == GameState.SinglePlayer &&
                    UnitRegistry.TryGetPersistentUnit(killedID, out var victim) &&
                    service.AttackingCrew(killerID, victim.GetHQ(), out _, out var solo))
                    __state.Attacker = LabelCrew(killerID, null, solo);
                else if (kill.Aircraft == killerID.Id && kill.ExpectedTarget == killedID.Id)
                {
                    var front = FeedPlayer(kill.Lease);
                    if (front || kill.Lease == 0)
                        __state.Attacker = LabelCrew(killerID, front, FeedPlayer(kill.Target));
                }
            }
            if (killedType != KillType.Aircraft ||
                !service.crewLosses.TryGetValue(killedID.Id, out var loss)) return;

            service.crewLosses.Remove(killedID.Id);
            var pilot = FeedPlayer(loss.Lease);
            if (pilot) __state.Victim = LabelCrew(killedID, pilot, FeedPlayer(loss.Target));
        }

        private static KillLabel LabelCrew(PersistentID id, Player pilot, Player wso)
        {
            if (!wso || !UnitRegistry.TryGetPersistentUnit(id, out var unit) ||
                !(unit.definition is AircraftDefinition definition) || VariantCode(definition) == 0) return default;
            var original = new KillLabel { Unit = unit, Name = unit.unitName, Player = unit.player };
            string pilotName = pilot ? pilot.GetDisplayName(PlayerNameContext.Other) : "AI";
            string wsoName = wso.GetDisplayName(PlayerNameContext.Other);
            unit.unitName = $"({pilotName} & {wsoName}) [{definition.unitName}]";
            if (GameManager.IsLocalPlayer(wso)) unit.player = wso;
            return original;
        }

        private static void RestoreCrewKillLabel(FeedLabels __state)
        {
            RestoreLabel(__state.Attacker);
            RestoreLabel(__state.Victim);
        }

        private static void RestoreLabel(KillLabel __state)
        {
            if (__state.Unit == null) return;
            __state.Unit.unitName = __state.Name;
            __state.Unit.player = __state.Player;
        }

        private void ReportCrewEjection(Aircraft plane, Player player)
        {
            if (!plane || !plane.IsServer || !player || !Tandem(plane)) return;
            if (GameManager.gameState == GameState.SinglePlayer)
            {
                DisplayCrewEjection(plane.definition, plane.NetworkHQ, player);
                return;
            }
            var messages = NetworkSceneSingleton<MessageManager>.i;
            if (GameManager.gameState == GameState.Multiplayer && messages && plane.persistentID.IsValid)
                SendFeedMetadata(messages, Message(Fs20CrewOp.CrewEjected, plane.persistentID.Id, target: player.NetId));
        }

        private void ReceiveCrewEjection(Fs20CrewMessage message)
        {
            if (!UnitRegistry.TryGetPersistentUnit(new PersistentID { Id = message.Aircraft }, out var unit) ||
                !(unit.definition is AircraftDefinition definition) || VariantCode(definition) == 0) return;

            var player = FeedPlayer(message.Target);
            if (player) DisplayCrewEjection(definition, unit.GetHQ(), player);
        }

        private static void DisplayCrewEjection(AircraftDefinition definition, FactionHQ faction, Player player)
        {
            var ui = SceneSingleton<GameplayUI>.i;
            if (!ui || definition.value < PlayerSettings.killFeedMinValue) return;
            var filter = KillType.Aircraft.GetFilterLevel();
            if (filter == PlayerSettings.KillFeedFilter.None ||
                filter == PlayerSettings.KillFeedFilter.Player && !GameManager.IsLocalPlayer(player) ||
                filter == PlayerSettings.KillFeedFilter.Friendly && !GameManager.IsLocalHQ(faction) ||
                filter == PlayerSettings.KillFeedFilter.Enemy &&
                    (!faction || !GameManager.GetLocalHQ(out var localFaction) || localFaction == faction)) return;

            string label = $"{player.GetDisplayName(PlayerNameContext.Other)} [{definition.unitName}]";
            ui.KillFeed(label.AddColor(feedFactionColor(faction)) + " ejected");
        }
    }
}
