using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using JpT.NuclearOption.SharedAirframes;
using Mirage;
using Mirage.Authentication;
using Mirage.Serialization;
using NuclearOption.Networking;
using NuclearOption.Networking.Authentication;
using NuclearOption.Networking.Lobbies;
using UnityEngine;
using Channel = Mirage.Channel;

namespace JpT.NuclearOption.VortexConventional
{
    // The experimental build substitutes this facade for the offline-only
    // source file. Ordinary builds keep their existing guard unchanged.
    internal static class Fs20SinglePlayer
    {
        internal static void Install(Harmony harmony, ManualLogSource log) => Fs20Multiplayer.Install(harmony, log);
        internal static void DrawNotice() => Fs20Multiplayer.DrawNotice();
    }

    internal static class Fs20CompatibilitySerialization
    {
        internal static void Write(NetworkWriter writer, VortexCompatibilityTransferRecordV01 message)
        {
            byte[] bytes = message.Encode();writer.WriteBytes(bytes, 0, bytes.Length);
        }
        internal static VortexCompatibilityTransferRecordV01 Read(NetworkReader reader)
        {
            if (!reader.CanReadBytes(VortexCompatibilityTransferRecordV01.Length)) throw new FormatException("Truncated FS-20 compatibility packet.");
            var bytes = new byte[VortexCompatibilityTransferRecordV01.Length];reader.ReadBytes(bytes, 0, bytes.Length);
            return VortexCompatibilityTransferRecordV01.Decode(bytes);
        }
    }

    internal static class Fs20Multiplayer
    {
        private static ManualLogSource logger;
        private static ConfigEntry<bool> enabled;
        private static ConfigEntry<bool> localStock;
        private static ConfigEntry<Fs20FlapMode> localFlaps;
        internal static void NotifyAn(AnFrame frame) {
            foreach(var peer in peers.Keys)
                if(!peer.IsHost && peer.IsAuthenticated && Accepted(peer))peer.Send(frame,Channel.Reliable);
        }
        private static readonly Dictionary<INetworkPlayer, Fs20NetworkPolicy.Peer> peers = new Dictionary<INetworkPlayer, Fs20NetworkPolicy.Peer>();
        private static readonly Fs20NetworkPolicy.ClientPolicy clientPolicy = new Fs20NetworkPolicy.ClientPolicy();
        private static MessageHandler serverHandler, clientHandler;
        private static byte[] serverDigest, clientDigest;
        private static bool serverOnline, serverStock;
        private static readonly HashSet<INetworkPlayer> serverAdmissions = new HashSet<INetworkPlayer>();
        private static readonly HashSet<INetworkPlayer> clientAdmissions = new HashSet<INetworkPlayer>();
        private static byte serverFlaps;
        private static ushort serverVariants = Fs20VariantPolicy.All;
        private static string notice;
        private static INetworkPlayer checkingClient;
        private static string checkFailure;
        private static int clientAttempt;
        internal static bool BuddyHost => serverOnline;
        internal static bool SessionActive => serverOnline || clientPolicy.Active;
        internal static bool ClientAccepted => clientPolicy.Active;
        internal static ushort VariantMask => serverOnline ? serverVariants : clientPolicy.Active ? clientPolicy.Variants : Fs20VariantAvailability.LocalMask;
        internal static bool Accepted(INetworkPlayer player) => player.IsHost || (serverOnline && peers.TryGetValue(player, out var p) && p.Accepted);

        internal static void Install(Harmony harmony, ManualLogSource log)
        {
            logger = log;
            var plugin = (BaseUnityPlugin)AccessTools.Field(typeof(VortexConventionalPlugin), "instance").GetValue(null);
            ConfigureSessions(plugin.Config);
            localStock = (ConfigEntry<bool>)AccessTools.Field(typeof(SharedAirframeStock), "sharedStock").GetValue(null);
            localFlaps = (ConfigEntry<Fs20FlapMode>)AccessTools.Field(typeof(VortexConventionalPlugin), "flapMode").GetValue(plugin);
            if (localStock == null || localFlaps == null) throw new InvalidOperationException("FS-20 session settings are unavailable.");
            Writer<VortexCompatibilityTransferRecordV01>.Write = Fs20CompatibilitySerialization.Write;
            Reader<VortexCompatibilityTransferRecordV01>.Read = Fs20CompatibilitySerialization.Read;
            Fs20NetworkSurfaces.Install(harmony);
            global::Vortex.Buddy.BuddyOps.InstallNetwork();
            foreach (var patch in new[] { typeof(MenuGate), typeof(ClientGate), typeof(HostGate), typeof(TransportClientGate), typeof(TransportServerGate),
                typeof(ServerAdmission), typeof(ClientAdmission),
                typeof(MapRotation), typeof(IndividualMap), typeof(MapBroadcast),
                typeof(ServerDisconnected), typeof(ClientDisconnected), typeof(ServerStopped), typeof(StockPolicy), typeof(FlapPolicy), typeof(FlightAuthority), typeof(HookForceAuthority), typeof(BayMassAuthority) })
                harmony.PatchAll(patch);
            logger.LogInfo("FS-20 experimental multiplayer hooks ready. Modded sessions enabled: " + enabled.Value);
        }

        internal static void ConfigureSessions(ConfigFile config)
        {
            enabled = config.Bind("Multiplayer", "Enable matching modded sessions", true,
                "Experimental. Enable on the host and every client, using matching FS-20 builds, Blueprinter and aircraft/weapon definitions. Local display plugins can differ. The host authorizes these aircraft and controls shared stock/flap policy for the session. Restart the session after changing settings.");
            // One-time migration: older releases wrote a disabled default.
            // Subsequent explicit opt-outs remain respected.
            var migrated = config.Bind("Multiplayer", "0.7 session default migrated", false,
                "Internal migration marker. Preserves later explicit multiplayer opt-outs.");
            if (!migrated.Value) { enabled.Value = true; migrated.Value = true; }
        }

        private static bool Reject(string reason)
        {
            notice = reason;logger?.LogWarning(reason);return false;
        }
        private static bool AllowStart()
        {
            if (enabled == null || !enabled.Value) return Reject("FS-20 multiplayer is disabled. Enable matching modded sessions on the host and every client, or disable this mod to join an ordinary server.");
            return true;
        }
        private static bool PrepareTransport(out byte[] digest)
        {
            digest = null;
            if (!AllowStart()) return false;
            notice = null;
            try
            {
                EnsureMessageType();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                digest = Fs20NetworkSignature.Create();
                logger?.LogInfo("FS-20 compatibility prepared before transport in " + watch.ElapsedMilliseconds + " ms.");
                return true;
            }
            catch (Exception error) { logger?.LogError("FS-20 multiplayer startup verification failed: " + error); return Reject("FS-20 multiplayer compatibility check failed: " + error.Message); }
        }
        internal static void DrawNotice()
        {
            if (notice == null) return;
            float x = (Screen.width - 540f) / 2f, y = (Screen.height - 170f) / 2f;
            GUI.Box(new Rect(x, y, 540f, 170f), "FS-20 multiplayer compatibility");
            GUI.Label(new Rect(x + 16f, y + 34f, 508f, 92f), notice);
            if (GUI.Button(new Rect(x + 220f, y + 132f, 100f, 25f), "Close")) notice = null;
        }
        private static Fs20NetworkPolicy.Peer Peer(INetworkPlayer player)
        {
            if (!peers.TryGetValue(player, out var peer)) peers[player] = peer = new Fs20NetworkPolicy.Peer(serverDigest);
            return peer;
        }
        private static void EnsureMessageType()
        {
            int id = MessagePacker.GetId<VortexCompatibilityTransferRecordV01>();
            if (MessagePacker.MessageTypes.TryGetValue(id, out var type))
            {
                if (type != typeof(VortexCompatibilityTransferRecordV01)) throw new InvalidOperationException("FS-20 message ID conflicts with another message.");
                return;
            }
            MessagePacker.RegisterMessage<VortexCompatibilityTransferRecordV01>();
        }
        private static void ClearServer()
        {
            foreach (var peer in peers.Values) peer.Reject("Server stopped.");
            awaitingBroadcast = null;
            peers.Clear();serverOnline = false;serverDigest = null;serverHandler = null;serverVariants = Fs20VariantPolicy.All;
        }
        private static void Register(MessageHandler handler, bool server)
        {
            if (handler == null || (server ? serverHandler : clientHandler) == handler) return;
            var handlers = (System.Collections.IDictionary)AccessTools.Field(typeof(MessageHandler), "_messageHandlers").GetValue(handler);
            if (handlers.Contains(MessagePacker.GetId<VortexCompatibilityTransferRecordV01>())) throw new InvalidOperationException("FS-20 message ID is already registered.");
            // Mirage sends AuthSuccess before invoking server admission. Both peers
            // can therefore finish native auth before exchanging any FS-20 packets.
            if (server) { handler.RegisterHandler<VortexCompatibilityTransferRecordV01>(ReceiveServer, allowUnauthenticated: false);serverHandler = handler; }
            else { handler.RegisterHandler<VortexCompatibilityTransferRecordV01>(ReceiveClient, allowUnauthenticated: false);clientHandler = handler; }
            Fs20NetworkSurfaces.Register(handler, server);
            global::Vortex.Buddy.BuddyOps.RegisterNetwork(handler, server);
        }
        private static void ReceiveServer(INetworkPlayer player, VortexCompatibilityTransferRecordV01 message)
        {
            if (!serverOnline || player.IsHost) { player.Disconnect();return; }
            var peer = Peer(player);
            if (message.Phase == 0)
            {
                if (!peer.Hello(message.Protocol, message.Digest))
                {
                    logger?.LogWarning(peer.Failure);
                    player.Disconnect();
                }
                return;
            }
            bool accepted = message.Phase == 2 && peer.Acknowledge(message.Protocol, message.Digest, message.Nonce, message.Stock, message.Flaps, message.Variants);
            if (!accepted) { peer.Reject(peer.Failure ?? "Invalid FS-20 handshake order.");player.Disconnect(); }
        }
        private static void ReceiveClient(INetworkPlayer player, VortexCompatibilityTransferRecordV01 message)
        {
            if (!ReferenceEquals(checkingClient, player)) { player.Disconnect();return; }
            if (message.Phase != 1 || clientDigest == null || !clientPolicy.Offer(message.Protocol, message.Digest, message.Nonce, message.Stock, message.Flaps, message.Variants))
            {
                checkFailure = Fs20NetworkPolicy.Mismatch;
                player.Disconnect();
            }
        }
        private static async UniTask<bool> WaitForCompatibility(INetworkPlayer player, CancellationToken token)
        {
            // Mirage has already stored the game's real authentication data.
            // Delaying AuthenticateAsync itself leaves that data null while the
            // game's Steam-session monitor is running. Gate game admission here.
            if (!player.IsAuthenticated || !serverOnline) return false;
            if (player.IsHost) return true;
            var peer = Peer(player);peer.NativeResult(true);
            float deadline = Time.realtimeSinceStartup + Fs20NetworkPolicy.TimeoutMilliseconds / 1000f;
            while (player.IsConnected && !token.IsCancellationRequested && Time.realtimeSinceStartup < deadline)
            {
                if (!serverOnline || !peers.TryGetValue(player, out var current) || !ReferenceEquals(current, peer) || peer.Failure != null) return false;
                if (peer.HelloReceived && !peer.OfferSent)
                {
                    byte[] nonce = Guid.NewGuid().ToByteArray();
                    if (!peer.Offer(nonce, serverStock, serverFlaps, serverVariants)) return false;
                    player.Send(new VortexCompatibilityTransferRecordV01 { Protocol = Fs20NetworkPolicy.Protocol, Phase = 1, Digest = serverDigest, Nonce = nonce, Stock = serverStock, Flaps = serverFlaps, Variants = serverVariants }, Channel.Reliable);
                }
                if (peer.Accepted) return true;
                if (peer.Failure != null) return false;
                if (!player.IsConnected) break;
                await UniTask.Delay(100, ignoreTimeScale: true, cancellationToken: token);
            }
            peer.Reject("FS-20 handshake timed out. Install matching mods and enable the mod on both sides.");
            return false;
        }

        private static async UniTask AdmitServer(NetworkManagerNuclearOption manager, INetworkPlayer player)
        {
            try
            {
                if (await WaitForCompatibility(player, CancellationToken.None))
                    AccessTools.Method(typeof(NetworkManagerNuclearOption), "OnServerAuthenticated").Invoke(manager, new object[] { player });
                else if (player.IsConnected && peers.TryGetValue(player, out var peer))
                {
                    Reject(peer.Failure ?? "FS-20 session compatibility was not confirmed.");
                    player.Disconnect();
                }
            }
            catch (Exception error) { logger?.LogError("FS-20 server admission failed: " + error);player.Disconnect(); }
            finally { serverAdmissions.Remove(player); }
        }

        private static async UniTask AdmitClient(NetworkManagerNuclearOption manager, INetworkPlayer player)
        {
            var digest = clientDigest;
            try
            {
                // Leave NetworkAuthenticatorNuclearOption.OnClientConnected (including
                // Steam ticket acquisition, callbacks and password handling) untouched.
                checkingClient = player;
                JoinLobbyOverlay.Open(JoinProgress.Joining("Checking FS-20 Family " + VortexConventionalPlugin.ReleaseVersion + " with host"));
                Register(manager.Client.MessageHandler, false);
                clientPolicy.Begin(digest);
                player.Send(new VortexCompatibilityTransferRecordV01 { Protocol = Fs20NetworkPolicy.Protocol, Phase = 0,
                    Digest = digest, Nonce = Guid.NewGuid().ToByteArray() }, Channel.Reliable);
                float deadline = Time.realtimeSinceStartup + Fs20NetworkPolicy.TimeoutMilliseconds / 1000f;
                while (player.IsConnected && player.IsAuthenticated && ReferenceEquals(checkingClient, player) && ReferenceEquals(digest, clientDigest) && Time.realtimeSinceStartup < deadline)
                {
                    if (clientPolicy.OfferReceived && clientPolicy.Authenticate(true))
                    {
                        // Prepare the native client before letting the server send the map.
                        AccessTools.Method(typeof(NetworkManagerNuclearOption), "OnClientAuthenticated").Invoke(manager, new object[] { player });
                        if (!ReferenceEquals(checkingClient, player) || !player.IsConnected || !player.IsAuthenticated) return;
                        player.Send(new VortexCompatibilityTransferRecordV01 {
                            Protocol = Fs20NetworkPolicy.Protocol, Phase = 2, Digest = digest, Nonce = clientPolicy.Nonce,
                            Stock = clientPolicy.SharedStock, Flaps = clientPolicy.FlapMode, Variants = clientPolicy.Variants
                        }, Channel.Reliable);
                        checkingClient = null;
                        logger.LogInfo("FS-20 host compatibility confirmed. Waiting for native map.");
                        return;
                    }
                    await UniTask.Yield();
                }
                if (!ReferenceEquals(digest, clientDigest) || !ReferenceEquals(checkingClient, player) || !player.IsConnected) return;
                checkFailure = "FS-20 check timed out. Check the host and client mod versions.";
                player.Disconnect();
            }
            catch (Exception error)
            {
                logger?.LogError("FS-20 client admission failed: " + error);
                if (ReferenceEquals(checkingClient, player)) checkFailure = "FS-20 verification failed. See BepInEx/LogOutput.log.";
                player.Disconnect();
            }
            finally { clientAdmissions.Remove(player); }
        }

        private static async UniTask ShowCheckFailure(int attempt, string reason)
        {
            // The native disconnect listener can replace the overlay in this frame.
            // Never reopen a failed join over a retry or a local game.
            await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);
            if (attempt != clientAttempt || serverOnline || clientDigest != null) return;
            JoinLobbyOverlay.Open(JoinProgress.Fail(reason));
        }

        [HarmonyPatch(typeof(MainMenu), "SelectMultiplayer")]
        private static class MenuGate { private static bool Prefix() => enabled.Value || Reject("Enable FS-20 matching modded sessions in the mod configuration first."); }
        [HarmonyPatch(typeof(NetworkManagerNuclearOption), "StartClient")]
        private static class ClientGate { private static bool Prefix() => AllowStart(); }
        [HarmonyPatch(typeof(NetworkManagerNuclearOption), "StartHostAsync")]
        private static class HostGate
        {
            private static bool Prefix(HostOptions __0, ref UniTask __result)
            {
                if (__0 != null && __0.SocketType == SocketType.Offline) return true;
                if (AllowStart()) return true;
                __result = default(UniTask);return false;
            }
        }
        [HarmonyPatch(typeof(NetworkClient), "Connect")]
        private static class TransportClientGate
        {
            private static bool Prefix(NetworkClient __instance)
            {
                // The native duplicate-connect exception must leave an active session alone.
                if (__instance.Active) return true;
                clientAttempt++;
                checkingClient = null;
                checkFailure = null;
                clientPolicy.Reset();
                return PrepareTransport(out clientDigest);
            }
        }
        [HarmonyPatch(typeof(NetworkServer), "StartServer")]
        private static class TransportServerGate
        {
            private static bool Prefix(NetworkServer __instance, out bool __state)
            {
                __state = false;
                if (__instance.Active) return true; // Keep the native duplicate-start failure.
                ClearServer();
                if (!__instance.Listening) return true;
                if (!PrepareTransport(out serverDigest)) return false;
                serverStock = localStock.Value && (bool)AccessTools.Field(typeof(SharedAirframeStock), "installed").GetValue(null);
                serverFlaps = (byte)localFlaps.Value;
                serverVariants = Fs20VariantAvailability.LocalMask;
                if (serverFlaps > 3) return Reject("FS-20 host flap policy is invalid.");
                serverOnline = true;peers.Clear();__state = true;return true;
            }
            private static void Postfix(NetworkServer __instance)
            {
                if (__instance.Active && __instance.Listening && serverOnline) Register(__instance.MessageHandler, true);
            }
            private static Exception Finalizer(Exception __exception, bool __state)
            {
                if (__exception != null && __state) ClearServer();
                return __exception;
            }
        }
        // Dedicated LoadNext brackets a rotation with Waiting and All. MapKey
        // becomes available earlier, while the same map is still loading.
        private static NetworkManagerNuclearOption awaitingBroadcast;

        [HarmonyPatch(typeof(NetworkManagerNuclearOption), "SendLoadWaitingMessage")]
        private static class MapRotation
        {
            private static void Prefix(NetworkManagerNuclearOption __instance)
            {
                if (serverOnline) awaitingBroadcast = __instance;
            }
        }

        [HarmonyPatch(typeof(NetworkManagerNuclearOption), "SendLoadMapMessageOne")]
        private static class IndividualMap
        {
            private static bool Prefix(NetworkManagerNuclearOption __instance, INetworkPlayer __0)
            {
                if (!serverOnline || __0.IsHost || !ReferenceEquals(awaitingBroadcast, __instance)) return true;
                // Keep native index assignment and player accounting. Only the
                // redundant unicast is deferred to the upcoming native broadcast.
                logger.LogDebug("FS-20 admission during rotation: waiting for map broadcast.");
                return false;
            }
        }

        [HarmonyPatch(typeof(NetworkManagerNuclearOption), "SendLoadMapMessageAll")]
        private static class MapBroadcast
        {
            private static bool Prefix(NetworkManagerNuclearOption __instance)
            {
                if (!serverOnline || !ReferenceEquals(awaitingBroadcast, __instance)) return true;
                awaitingBroadcast = null;

                // Mirage authentication can finish before the FS-20 handshake.
                // If that handshake crosses this boundary, only admitted players
                // get the map now. The others get the regular single send from
                // OnServerAuthenticated after compatibility and index assignment.
                if (serverAdmissions.Count == 0) return true;
                foreach (var player in __instance.Server.AuthenticatedPlayers)
                {
                    if (player.IsHost) continue;
                    if (serverAdmissions.Contains(player) || !Accepted(player))
                        player.SceneIsReady = false;
                    else
                        __instance.SendLoadMapMessageOne(player);
                }
                return false;
            }
        }

        [HarmonyPatch(typeof(NetworkManagerNuclearOption), "OnServerAuthenticated")]
        private static class ServerAdmission
        {
            private static bool Prefix(NetworkManagerNuclearOption __instance, INetworkPlayer __0)
            {
                if (__0.IsHost || (serverOnline && peers.TryGetValue(__0, out var peer) && peer.Accepted)) return true;
                if (!serverOnline || !__0.IsAuthenticated || Peer(__0).Failure != null) { __0.Disconnect();return false; }
                if (serverAdmissions.Add(__0)) AdmitServer(__instance, __0).Forget();
                return false;
            }
        }
        [HarmonyPatch(typeof(NetworkManagerNuclearOption), "OnClientAuthenticated")]
        private static class ClientAdmission
        {
            private static bool Prefix(NetworkManagerNuclearOption __instance, INetworkPlayer __0)
            {
                if (__0.IsHost) return true;
                if (!__0.IsAuthenticated || clientDigest == null) { __0.Disconnect();return false; }
                if (clientPolicy.Active) return true;
                if (clientAdmissions.Add(__0)) AdmitClient(__instance, __0).Forget();
                return false;
            }
        }
        [HarmonyPatch(typeof(NetworkAuthenticatorNuclearOption), "OnServerDisconnected")]
        private static class ServerDisconnected { private static void Postfix(INetworkPlayer __0) { if (peers.TryGetValue(__0, out var p)) p.Reject("Disconnected.");peers.Remove(__0); } }
        [HarmonyPatch(typeof(NetworkAuthenticatorNuclearOption), "OnClientDisconnected")]
        private static class ClientDisconnected
        {
            private static void Postfix(ClientStoppedReason __0)
            {
                // Only a session that already passed native auth belongs to this check.
                var reason = checkFailure;
                if (checkingClient != null && reason == null && __0 != ClientStoppedReason.LocalConnectionClosed &&
                    __0 != ClientStoppedReason.ConnectingCancel && __0 != ClientStoppedReason.HostModeStopped)
                    reason = "Connection lost during FS-20 check. Compare the family ZIP, Blueprinter, aircraft and weapons with the host.";
                checkingClient = null;
                checkFailure = null;
                clientPolicy.Reset();clientDigest = null;clientHandler = null;
                if (reason == null) return;
                logger.LogWarning(reason + " (" + __0 + ")");
                ShowCheckFailure(clientAttempt, reason).Forget();
            }
        }
        [HarmonyPatch(typeof(NetworkAuthenticatorNuclearOption), "OnStopServer")]
        private static class ServerStopped { private static void Postfix() => ClearServer(); }
        [HarmonyPatch(typeof(SharedAirframeStock), "get_Enabled")]
        private static class StockPolicy { private static void Postfix(ref bool __result) { if (serverOnline) __result = serverStock;else if (clientPolicy.Active) __result = clientPolicy.SharedStock; } }
        [HarmonyPatch(typeof(VortexConventionalPlugin), "get_FlapMode")]
        private static class FlapPolicy { private static void Postfix(ref Fs20FlapMode __result) { if (serverOnline) __result = (Fs20FlapMode)serverFlaps;else if (clientPolicy.Active) __result = (Fs20FlapMode)clientPolicy.FlapMode; } }
        [HarmonyPatch]
        private static class FlightAuthority
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(Fs20FlightController), "PrepareControls");
                yield return AccessTools.Method(typeof(Fs20AFlightController), "PrepareControls");
                yield return AccessTools.Method(typeof(Fs20TFlightController), "PrepareControls");
                yield return AccessTools.Method(typeof(Fs20NAYawController), "Apply");
            }
            private static bool Prefix(Aircraft ___aircraft) => ___aircraft == null || ___aircraft.LocalSim;
        }
        [HarmonyPatch(typeof(TailHook), "ApplyForce")]
        private static class HookForceAuthority
        {
            [HarmonyPriority(Priority.First)]
            private static bool Prefix(TailHook __instance) => __instance.GetComponent<Fs20HookFairing>() == null ||
                __instance.unitPart == null || __instance.unitPart.parentUnit == null || __instance.unitPart.parentUnit.LocalSim;
        }
        [HarmonyPatch(typeof(Fs20BayMassCenter), "Refresh")]
        private static class BayMassAuthority { private static bool Prefix(AeroPart ___part) => ___part == null || ___part.parentUnit == null || ___part.parentUnit.LocalSim; }
    }
}
