using System;
using System.Collections.Generic;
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
        private static Func<FactionHQ, Color> feedFactionColor;

        private static void InstallCrewDeathFeed(Harmony harmony)
        {
            feedFactionColor = AccessTools.MethodDelegate<Func<FactionHQ, Color>>(
                AccessTools.Method(typeof(MessageManager), "ColorFromFaction"));
            harmony.Patch(AccessTools.Method(typeof(MessageManager), nameof(MessageManager.RpcKillMessage)),
                prefix: new HarmonyMethod(typeof(Fs20Multicrew), nameof(AnnounceCrewLoss)));
            harmony.Patch(AccessTools.GetDeclaredMethods(typeof(MessageManager)).Find(m => m.Name.StartsWith("UserCode_RpcKillMessage_", StringComparison.Ordinal)),
                prefix: new HarmonyMethod(typeof(Fs20Multicrew), nameof(SetCrewKillLabel)),
                finalizer: new HarmonyMethod(typeof(Fs20Multicrew), nameof(RestoreCrewKillLabel)));
        }

        private static void AnnounceCrewLoss(MessageManager __instance, PersistentID killedID, KillType killedType)
        {
            var service = Instance;
            if (!service || !__instance.IsServer || GameManager.gameState != GameState.Multiplayer ||
                killedType != KillType.Aircraft || !killedID.TryGetUnit(out Unit killed) ||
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

        private static void SetCrewKillLabel(PersistentID killedID, KillType killedType, out KillLabel __state)
        {
            __state = default;
            var service = Instance;
            if (!service || killedType != KillType.Aircraft ||
                !service.crewLosses.TryGetValue(killedID.Id, out var loss)) return;

            service.crewLosses.Remove(killedID.Id);
            if (!UnitRegistry.TryGetPersistentUnit(killedID, out var unit) ||
                !(unit.definition is AircraftDefinition definition) || VariantCode(definition) == 0) return;

            var pilot = FeedPlayer(loss.Lease);
            var wso = FeedPlayer(loss.Target);
            if (!pilot || !wso) return;

            __state = new KillLabel { Unit = unit, Name = unit.unitName, Player = unit.player };
            string pilotName = pilot.GetDisplayName(PlayerNameContext.Other);
            string wsoName = wso.GetDisplayName(PlayerNameContext.Other);
            unit.unitName = $"({pilotName} & {wsoName}) [{definition.unitName}]";
            if (GameManager.IsLocalPlayer(wso)) unit.player = wso;
        }

        private static void RestoreCrewKillLabel(KillLabel __state)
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

