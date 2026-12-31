using Vortex.StrikeCrew.Networking;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using Channel = Mirage.Channel;
using RadarMode = Vortex.StrikeCrew.Fs20WsoControls.RadarMode;

namespace Vortex.StrikeCrew
{
    internal enum Fs20CrewOp : byte
    {
        List, Listed, Available, Open, Close, Join, Leave, PilotSeat, GuestSeat, Closed, RequestAction, RunAction,
        Refused, PilotActionResult, GuestActionResult, QueueCrew, CancelQueue, QueueState,
        EjectRear, RearEjectionCanopy, CrewLoss, CrewEjected, RequestAiPilot,
        CrewList, Candidate, QuickMatch, Invite, Accept, Decline, RadarChanged, NavOrder, NavUpdate, CrewKill, PanelSample
    }
}

namespace Vortex.StrikeCrew.Networking
{
    // The full type name determines the message ID. The payload carries the protocol version.
    internal struct Fs20CrewMessage
    {
        internal Fs20CrewOp Operation;
        internal uint Aircraft;
        internal uint Lease;
        internal byte Action;
        internal uint Target;
        internal uint ExpectedTarget;
    }
}

namespace Vortex.StrikeCrew
{
    public sealed partial class Fs20Multicrew : MonoBehaviour
    {
        private sealed class Seat
        {
            internal Aircraft Aircraft;
            internal INetworkPlayer Pilot, Guest;
            internal AiSortie Ai;
            internal readonly Route Suggestions = new Route();
            internal Route Plan => Ai?.Plan ?? Suggestions;
            internal float NavWindow;
            internal int NavCount;
            internal uint Lease;
            internal RadarMode LastRadar;
            internal float NextJammer, NextPanel;
            private readonly Dictionary<Fs20WsoAction, float> repeatAfter = new Dictionary<Fs20WsoAction, float>();
            private float credits = 4f, lastRefill;

            internal bool TryCommand(Fs20WsoAction action, float now)
            {
                // Several distinct inputs can arrive in a single network update.
                // Allow a burst of four but keep the sustained rate at ten per second.
                const float interval = .10f;
                if (repeatAfter.TryGetValue(action, out float until) && now < until) return false;
                credits = Mathf.Min(4f, credits + (now - lastRefill) / interval);
                lastRefill = now;
                if (credits < 1f) return false;
                credits -= 1f;
                repeatAfter[action] = now + interval;
                return true;
            }

            internal void ResetCommands()
            {
                repeatAfter.Clear();
                credits = 4f;
                lastRefill = NextJammer = 0;
            }
        }

        private const byte Protocol = 6;
        private const string CrewReadyMessage = "FS-20 multicrew 6 ready";
        private const string ServiceKey = "jp.fs20vortexfamily.embedded-crew";
        private static readonly AccessTools.FieldRef<NetworkIdentity, HashSet<INetworkPlayer>> Observers =
            AccessTools.FieldRefAccess<NetworkIdentity, HashSet<INetworkPlayer>>("observers");
        private readonly Dictionary<uint, Seat> seats = new Dictionary<uint, Seat>();
        private readonly HashSet<uint> available = new HashSet<uint>();
        private MessageHandler serverHandler, clientHandler;
        private INetworkPlayer host, advertisedHost;
        private uint nextLease, pilotAircraft, pilotLease, guestAircraft, guestLease;
        private uint guestDesignatedTarget;
        private RadarMode guestRadar;
        private float nextSweep, waitingUntil, nextJammer;
        private bool pilotSeatOpen, windowOpen, jammerRequested, previousCursorVisible;
        private bool guestBoarding;
        private CursorLockMode previousCursorLock;
        private Rect window = new Rect(22, 112, 445, 340);
        private Vector2 seatScroll, targetScroll, stationScroll;
        private Unit[] contacts = Array.Empty<Unit>();
        private string notice;
        private ConfigEntry<KeyCode> windowKey;

        internal IReadOnlyCollection<uint> AvailableSeats => available;
        internal bool MfdKeysAvailable => !windowOpen;
        internal static Fs20Multicrew Instance { get; private set; }
        internal Aircraft WsoAircraft => guestAircraft != 0 ? ClientAircraft(guestAircraft) : SinglePlayerWsoAircraft;

        // An observer may still have a working local component after losing the nose
        // on the server. Keep damage reports scoped to the current seat reservation.
        internal static RadarMode RearRadar(Aircraft plane)
        {
            var local = Fs20WsoControls.ReadRadar(plane);
            var crew = Instance;
            if (!crew || !plane || crew.guestLease == 0 || crew.guestAircraft != plane.NetId ||
                plane.IsServer || plane.LocalSim) return local;
            if (crew.guestRadar == RadarMode.Missing || crew.guestRadar == RadarMode.Failed)
                return crew.guestRadar;
            return local;
        }

        private void ReceiveRadar(Aircraft plane, byte value)
        {
            if (value > (byte)RadarMode.Missing) return;
            guestRadar = (RadarMode)value;
            if (!plane || plane.LocalSim || plane.IsServer || !plane.radar || !plane.radar.IsOperational()) return;
            if (guestRadar == RadarMode.On || guestRadar == RadarMode.Standby)
                plane.radar.activated = guestRadar == RadarMode.On;
        }
        private bool CrewHostReady => Connected(host) && (host.IsHost || advertisedHost == host);

        internal static void Install(BaseUnityPlugin owner, ConfigFile config, ManualLogSource logger)
        {
            // Only one service may own the Vortex packet type.
            if (AppDomain.CurrentDomain.GetData(ServiceKey) is MonoBehaviour running && running) return;
            int id = MessagePacker.GetId<Fs20CrewMessage>();
            if (MessagePacker.MessageTypes.TryGetValue(id, out Type type) && type != typeof(Fs20CrewMessage))
            {
                throw new InvalidOperationException(type.FullName == typeof(Fs20CrewMessage).FullName
                    ? "The earlier FS-20 Multicrew DLL is still loaded. Remove the duplicate copy."
                    : "FS-20 crew registration skipped because the Mirage message ID is already in use.");
            }

            var service = owner.gameObject.AddComponent<Fs20Multicrew>();
            var harmony = new Harmony(ServiceKey);
            try
            {
                service.Initialize(config, harmony);
                AppDomain.CurrentDomain.SetData(ServiceKey, service);
                logger.LogInfo("FS-20 crew service registered for native multiplayer sessions.");
            }
            catch (Exception error)
            {
                service.enabled = false;
                try { harmony.UnpatchSelf(); }
                catch (Exception cleanup) { logger.LogError("WSO rollback: " + cleanup); }
                Destroy(service);
                throw new InvalidOperationException("WSO hooks unavailable.", error);
            }
        }

        private void Initialize(ConfigFile config, Harmony harmony)
        {
            windowKey = config.Bind("Crew", "Menu key", KeyCode.F9, "Open the FS-20 two-seat crew panel in multiplayer.");
            Writer<Fs20CrewMessage>.Write = (w, m) =>
            {
                w.WriteByte(Protocol);
                w.WriteByte((byte)m.Operation);
                w.WriteUInt32(m.Aircraft);
                w.WriteUInt32(m.Lease);
                w.WriteByte(m.Action);
                w.WriteUInt32(m.Target);
                w.WriteUInt32(m.ExpectedTarget);
            };
            Reader<Fs20CrewMessage>.Read = r =>
            {
                if (!r.CanReadBytes(15)) throw new FormatException("Truncated FS-20 multicrew message.");
                byte version = r.ReadByte();
                var message = new Fs20CrewMessage
                {
                    Operation = (Fs20CrewOp)r.ReadByte(),
                    Aircraft = r.ReadUInt32(),
                    Lease = r.ReadUInt32(),
                    Action = r.ReadByte(),
                    Target = r.ReadUInt32()
                };
                if (version != Protocol || !r.CanReadBytes(sizeof(uint))) message.Operation = (Fs20CrewOp)byte.MaxValue;
                else message.ExpectedTarget = r.ReadUInt32();
                return message;
            };
            Fs20WsoControls.Install(harmony);
            Fs20CrewSelector.Install(harmony);
            Fs20CameraLifetime.Install(harmony);
            Fs20WsoView.InstallMapHooks(harmony);
            InstallCrewEjection(harmony);
            InstallCrewDeathFeed(harmony);
            InstallSinglePlayerWso(harmony);
            InstallNavigation(harmony);
            harmony.Patch(AccessTools.Method(typeof(NetworkManagerNuclearOption), "OnServerAuthenticated"),
                postfix: new HarmonyMethod(typeof(Fs20Multicrew), nameof(AdvertiseCrew)));
            harmony.Patch(AccessTools.Method(typeof(NetworkManagerNuclearOption), "HandleWaitingSceneProgressMessage"),
                prefix: new HarmonyMethod(typeof(Fs20Multicrew), nameof(ReadCrewAdvertisement)));
            MessagePacker.RegisterMessage<Fs20CrewMessage>();
            Instance = this;
        }

        private static bool Connected(INetworkPlayer peer) => peer != null && peer.IsConnected && peer.IsAuthenticated;

        private static void AdvertiseCrew(INetworkPlayer __0)
        {
            // This loading-status message is understood by both stock and modded clients.
            if (Connected(__0) && !__0.IsHost)
                __0.Send(new ServerLoadingProgressMessage { LoadingMessage = CrewReadyMessage }, Channel.Reliable);
        }

        private static bool ReadCrewAdvertisement(NetworkManagerNuclearOption __instance, ServerLoadingProgressMessage __0)
        {
            if (__0.LoadingMessage != CrewReadyMessage || !Instance) return true;
            Instance.advertisedHost = __instance.Client.Player;
            return false;
        }

        private static bool PlayerFor(INetworkPlayer peer, out Player player)
        {
            player = null;
            return Connected(peer) && PlayerHelper.TryGetPlayer(peer, out player) && player && player.Owner == peer;
        }

        internal static bool Matches(AircraftDefinition definition) => VariantCode(definition) != 0;
        private static bool Tandem(Aircraft plane) => plane && plane.definition &&
            Fs20Multicrew.Matches(plane.definition);

        private static bool LiveSeat(Aircraft plane) =>
            Tandem(plane) && plane.Identity.IsSpawned && !plane.disabled && plane.cockpit && !plane.cockpit.IsDetached() && plane.pilots != null &&
            plane.pilots.Length == 2 && plane.pilots.All(pilot => pilot && !pilot.dead && !pilot.ejected);

        private static bool PilotOwns(INetworkPlayer peer, Aircraft plane) =>
            LiveSeat(plane) && PlayerFor(peer, out Player player) && player.Aircraft == plane &&
            plane.Player == player && plane.Identity.Owner == peer;

        private static bool ValidPilot(Seat seat) => seat.Ai == null ? PilotOwns(seat.Pilot, seat.Aircraft) :
            LiveSeat(seat.Aircraft) && seat.Aircraft.IsServer && seat.Aircraft.LocalSim && !seat.Aircraft.Player &&
            seat.Ai.Aircraft == seat.Aircraft;

        private static bool CanBoard(INetworkPlayer peer, Seat seat) =>
            peer != seat.Pilot && ValidPilot(seat) && PlayerFor(peer, out Player player) &&
            (seat.Ai == null || seat.Ai.Player == player) &&
            !player.Aircraft && player.HQ && player.HQ == seat.Aircraft.NetworkHQ &&
            (peer.IsHost || Observers(seat.Aircraft.Identity).Contains(peer));

        private static Aircraft FindAircraft(NetworkWorld world, uint id) =>
            id != 0 && world != null && world.TryGetIdentity(id, out NetworkIdentity identity) && identity
                ? identity.GetComponent<Aircraft>() : null;

        private static Aircraft ClientAircraft(uint id)
        {
            var manager = NetworkManagerNuclearOption.i;
            return manager ? FindAircraft(manager.Client?.World, id) : null;
        }

        private bool Send(Fs20CrewOp operation, uint aircraft = 0, uint lease = 0, byte action = 0, uint target = 0,
            uint expectedTarget = 0)
        {
            var manager = NetworkManagerNuclearOption.i;
            if (GameManager.gameState != GameState.Multiplayer || !CrewHostReady || !manager || !manager.Client.IsConnected ||
                !Connected(manager.Client.Player)) return false;
            var message = Message(operation, aircraft, lease, action, target);
            message.ExpectedTarget = expectedTarget;
            manager.Client.Send(message, Channel.Reliable);
            return true;
        }

        private static Fs20CrewMessage Message(Fs20CrewOp op, uint aircraft = 0, uint lease = 0, byte action = 0, uint target = 0) =>
            new Fs20CrewMessage { Operation = op, Aircraft = aircraft, Lease = lease, Action = action, Target = target };

        private static void Reply(INetworkPlayer peer, Fs20CrewMessage message)
        {
            if (Connected(peer)) peer.Send(message, Channel.Reliable);
        }

        internal void SetSeatOpen(bool open)
        {
            if (!GameManager.GetLocalPlayer(out Player player) || !Tandem(player.Aircraft)) return;
            if (Send(open ? Fs20CrewOp.Open : Fs20CrewOp.Close, player.Aircraft.NetId))
            {
                if (!open)
                {
                    pilotSeatOpen = false;
                    Fs20WsoControls.Release(player.Aircraft);
                }
                AwaitReply(open ? "Opening rear seat…" : "Closing rear seat…");
            }
        }

        internal void RequestSeats()
        {
            available.Clear();
            if (Send(Fs20CrewOp.List)) AwaitReply("Finding available rear seats…");
        }

        internal void Join(uint aircraftId)
        {
            if (guestAircraft == 0 && available.Contains(aircraftId) && Send(Fs20CrewOp.Join, aircraftId))
                AwaitReply("Requesting rear seat…");
        }

        internal void Leave()
        {
            if (guestAircraft == 0) return;
            Send(Fs20CrewOp.Leave, guestAircraft, guestLease);
            ClearGuest();
            notice = "Left rear seat.";
        }

        internal void ToggleJammer()
        {
            jammerRequested = !jammerRequested;
            if (jammerRequested) nextJammer = 0f;
            else RequestAction(Fs20WsoAction.JammerOff);
        }

        internal void RequestAction(Fs20WsoAction action, uint argument = 0)
        {
            if (TrySinglePlayerWsoAction(action, argument)) return;
            if (guestLease == 0 || !LiveSeat(WsoAircraft)) return;
            uint expected = action == Fs20WsoAction.Fire ? guestDesignatedTarget : 0;
            if (!Send(Fs20CrewOp.RequestAction, guestAircraft, guestLease, (byte)action, argument, expected)) return;
            if (action == Fs20WsoAction.SelectTarget) guestDesignatedTarget = argument;
            else if (action == Fs20WsoAction.ClearTarget) guestDesignatedTarget = 0;
        }

        private void AwaitReply(string label)
        {
            notice = label;
            waitingUntil = Time.unscaledTime + 4f;
        }

        private void ClearGuest()
        {
            rearRoute.Clear();
            rearHasAi = false;
            guestAircraft = guestLease = 0;
            guestRadar = RadarMode.Unknown;
            guestDesignatedTarget = 0;
            guestBoarding = false;
            jammerRequested = false;
            contacts = Array.Empty<Unit>();
            Fs20WsoView.Exit();
        }

        private uint operatorId;

        private void ClearPilot()
        {
            pilotRoute.Clear();
            operatorId = 0;
            var plane = ClientAircraft(pilotAircraft);
            if (plane) Fs20WsoControls.Release(plane);
            pilotSeatOpen = false;
            pilotAircraft = pilotLease = 0;
        }

        private void Close(uint aircraftId, Seat seat)
        {
            seats.Remove(aircraftId);
            seat.Ai?.EndControl();
            var closed = Message(Fs20CrewOp.Closed, aircraftId, seat.Lease);
            Reply(seat.Guest, closed);
            Reply(seat.Pilot, closed);
        }

        private void ReleaseGuest(uint aircraftId, Seat seat)
        {
            if (seat.Ai != null) { Close(aircraftId, seat); return; }
            var closed = Message(Fs20CrewOp.Closed, aircraftId, seat.Lease);
            var guest = seat.Guest;
            seat.Guest = null;
            seat.Lease = 0;
            seat.ResetCommands();
            Reply(guest, closed);
            Reply(seat.Pilot, Message(Fs20CrewOp.PilotSeat, aircraftId));
        }

        private void SweepSeats()
        {
            foreach (var entry in seats.ToArray())
            {
                Seat seat = entry.Value;
                if (!ValidPilot(seat)) Close(entry.Key, seat);
                else if (seat.Guest != null && !CanBoard(seat.Guest, seat)) ReleaseGuest(entry.Key, seat);
                else if (seat.Guest != null)
                {
                    AdvanceRoute(seat.Aircraft, seat.Plan, seat);
                    var mode = Fs20WsoControls.ReadRadar(seat.Aircraft);
                    if (seat.LastRadar == mode) continue;
                    seat.LastRadar = mode;
                    Reply(seat.Guest, Message(Fs20CrewOp.RadarChanged, entry.Key, seat.Lease, (byte)mode));
                }
            }
        }

        private void OnServerMessage(INetworkPlayer sender, Fs20CrewMessage msg)
        {
            if (GameManager.gameState != GameState.Multiplayer || !PlayerFor(sender, out Player player)) return;
            var server = NetworkManagerNuclearOption.i.Server;
            switch (msg.Operation)
            {
                case Fs20CrewOp.NavOrder:
                    if (seats.TryGetValue(msg.Aircraft, out var nav) && nav.Guest == sender &&
                        nav.Lease != 0 && nav.Lease == msg.Lease && CanBoard(sender, nav))
                        AcceptOrder(nav, msg);
                    break;
                case Fs20CrewOp.Open:
                    Aircraft plane = FindAircraft(server.World, msg.Aircraft);
                    if (!PilotOwns(sender, plane))
                    {
                        Reply(sender, Message(Fs20CrewOp.Refused));
                        return;
                    }
                    SweepSeats();
                    if (!seats.TryGetValue(msg.Aircraft, out Seat opened))
                    {
                        opened = new Seat { Aircraft = plane, Pilot = sender };
                        seats.Add(msg.Aircraft, opened);
                    }
                    Reply(sender, Message(Fs20CrewOp.PilotSeat, msg.Aircraft, opened.Lease));
                    break;
                case Fs20CrewOp.Close:
                    if (seats.TryGetValue(msg.Aircraft, out Seat closing) && closing.Pilot == sender) Close(msg.Aircraft, closing);
                    break;
                case Fs20CrewOp.List:
                    SweepSeats();
                    foreach (var entry in seats)
                        if (entry.Value.Guest == null && CanBoard(sender, entry.Value))
                            Reply(sender, Message(Fs20CrewOp.Available, entry.Key));
                    Reply(sender, Message(Fs20CrewOp.Listed));
                    break;
                case Fs20CrewOp.Join:
                    SweepSeats();
                    if (!seats.TryGetValue(msg.Aircraft, out Seat boarding) || boarding.Guest != null ||
                        crewQueue.ContainsKey(sender) || seats.Values.Any(seat => seat.Guest == sender) || !CanBoard(sender, boarding))
                    {
                        Reply(sender, Message(Fs20CrewOp.Refused, msg.Aircraft));
                        return;
                    }
                    GrantSeat(msg.Aircraft, boarding, sender);
                    break;
                case Fs20CrewOp.Leave:
                    if (seats.TryGetValue(msg.Aircraft, out Seat leaving) && leaving.Guest == sender && leaving.Lease == msg.Lease)
                        ReleaseGuest(msg.Aircraft, leaving);
                    break;
                case Fs20CrewOp.EjectRear:
                    if (seats.TryGetValue(msg.Aircraft, out Seat ejecting) && ejecting.Guest == sender &&
                        ejecting.Lease == msg.Lease && CanBoard(sender, ejecting))
                        EjectRearSeat(ejecting.Aircraft, player);
                    break;
                case Fs20CrewOp.RequestAction:
                    if (!seats.TryGetValue(msg.Aircraft, out Seat usingSeat) || usingSeat.Guest != sender ||
                        msg.Lease != usingSeat.Lease || !CanBoard(sender, usingSeat) ||
                        !Enum.IsDefined(typeof(Fs20WsoAction), msg.Action)) return;
                    var action = (Fs20WsoAction)msg.Action;
                    float now = Time.unscaledTime;
                    if (action == Fs20WsoAction.JammerOn)
                    {
                        if (now < usingSeat.NextJammer) return;
                        usingSeat.NextJammer = now + .25f;
                    }
                    else if (action != Fs20WsoAction.JammerOff && !usingSeat.TryCommand(action, now)) return;
                    if (usingSeat.Ai != null)
                    {
                        var aircraft = usingSeat.Aircraft;
                        bool accepted = Fs20WsoControls.Execute(aircraft, action, msg.Target, msg.ExpectedTarget);
                        if (accepted && aircraft.weaponManager) usingSeat.Ai.WsoSelection.Capture(aircraft.weaponManager);
                        if (action != Fs20WsoAction.JammerOn || !accepted)
                            Reply(sender, Message(Fs20CrewOp.GuestActionResult, msg.Aircraft, msg.Lease, msg.Action, accepted ? 1u : 0u));
                        break;
                    }
                    msg.Operation = Fs20CrewOp.RunAction;
                    Reply(usingSeat.Pilot, msg);
                    break;
                case Fs20CrewOp.PanelSample:
                    if (msg.Lease != 0 && seats.TryGetValue(msg.Aircraft, out Seat instrumentSeat) &&
                        instrumentSeat.Pilot == sender && instrumentSeat.Lease == msg.Lease &&
                        instrumentSeat.Guest != null && Time.unscaledTime >= instrumentSeat.NextPanel &&
                        PilotOwns(sender, instrumentSeat.Aircraft) && CanBoard(instrumentSeat.Guest, instrumentSeat))
                    {
                        instrumentSeat.NextPanel = Time.unscaledTime + .10f;
                        instrumentSeat.Guest.Send(msg, Channel.Unreliable);
                    }
                    break;
                case Fs20CrewOp.PilotActionResult:
                    if (seats.TryGetValue(msg.Aircraft, out Seat responding) && responding.Pilot == sender &&
                        responding.Guest != null && responding.Lease == msg.Lease && CanBoard(responding.Guest, responding))
                    {
                        msg.Operation = Fs20CrewOp.GuestActionResult;
                        Reply(responding.Guest, msg);
                    }
                    break;
                case Fs20CrewOp.QuickMatch:
                case Fs20CrewOp.Invite:
                case Fs20CrewOp.Accept:
                case Fs20CrewOp.Decline:
                    HandleCrewChoice(sender, player, msg);
                    break;
                case Fs20CrewOp.RequestAiPilot:
                    ReserveAiPilot(sender, player, msg);
                    break;
                case Fs20CrewOp.QueueCrew:
                    EnqueueCrew(sender, player, msg);
                    break;
                case Fs20CrewOp.CancelQueue:
                    if (crewQueue.TryGetValue(sender, out CrewQueueEntry leavingQueue) && leavingQueue.Request == msg.Lease)
                    {
                        DropQueueEntry(leavingQueue, CrewQueueReason.None);
                        SweepCrewQueue();
                    }
                    break;
            }
        }

        private void GrantSeat(uint aircraftId, Seat seat, INetworkPlayer guest, uint queueRequest = 0)
        {
            seat.Plan.Clear();
            seat.NavCount = 0;
            seat.Guest = guest;
            if (++nextLease == 0) ++nextLease;
            seat.Lease = nextLease;
            if (seat.Pilot != null && PlayerFor(guest, out var operatorPlayer))
                Reply(seat.Pilot, Message(Fs20CrewOp.PilotSeat, aircraftId, seat.Lease, target: operatorPlayer.NetId));
            // Cold Front only sends radar toggles to current observers. Give a
            // newly seated WSO the server state without issuing a pilot command.
            seat.LastRadar = Fs20WsoControls.ReadRadar(seat.Aircraft);
            var grant = Message(Fs20CrewOp.GuestSeat, aircraftId, seat.Lease, (byte)seat.LastRadar, queueRequest);
            grant.ExpectedTarget = seat.Ai != null ? 1u : 0u;
            Reply(guest, grant);
        }

        private void OnClientMessage(INetworkPlayer sender, Fs20CrewMessage msg)
        {
            if (sender != host || !Connected(sender)) return;
            switch (msg.Operation)
            {
                case Fs20CrewOp.NavUpdate:
                    if (msg.Lease != 0 && msg.Lease == guestLease && msg.Aircraft == guestAircraft)
                        ReceiveNav(rearRoute, msg);
                    else if (msg.Lease != 0 && msg.Lease == pilotLease && msg.Aircraft == pilotAircraft)
                        ReceiveNav(pilotRoute, msg);
                    break;
                case Fs20CrewOp.Available:
                    if (msg.Aircraft != 0) available.Add(msg.Aircraft);
                    break;
                case Fs20CrewOp.Listed:
                    waitingUntil = 0;
                    notice = available.Count == 0 ? "No rear seats open for your team." : null;
                    break;
                case Fs20CrewOp.PilotSeat:
                    if (pilotAircraft != msg.Aircraft || pilotLease != msg.Lease)
                    {
                        pilotRoute.Clear();
                        var previous = ClientAircraft(pilotAircraft);
                        if (previous) Fs20WsoControls.Release(previous);
                    }
                    pilotAircraft = msg.Aircraft;
                    pilotLease = msg.Lease;
                    operatorId = msg.Target;
                    pilotSeatOpen = true;
                    waitingUntil = 0;
                    notice = msg.Lease == 0 ? "Rear seat open to your team." : "WSO aboard.";
                    break;
                case Fs20CrewOp.RadarChanged:
                    if (guestLease != 0 && msg.Aircraft == guestAircraft && msg.Lease == guestLease)
                        ReceiveRadar(ClientAircraft(guestAircraft), msg.Action);
                    break;
                case Fs20CrewOp.GuestSeat:
                    if (msg.Target != 0 && pendingQueuedBoard != msg.Target)
                    {
                        Send(Fs20CrewOp.Leave, msg.Aircraft, msg.Lease);
                        return;
                    }
                    pendingQueuedBoard = 0;
                    queueReplyDeadline = 0;
                    if (msg.Aircraft != 0 && msg.Lease != 0 && guestAircraft == 0)
                    {
                        guestAircraft = msg.Aircraft;
                        guestLease = msg.Lease;
                        rearRoute.Clear();
                        rearHasAi = msg.ExpectedTarget == 1;
                        guestBoarding = true;
                        available.Clear();
                        waitingUntil = 0;
                        guestRadar = (RadarMode)msg.Action;
                        StartCoroutine(BoardRearSeat(msg.Aircraft, msg.Lease));
                    }
                    break;
                case Fs20CrewOp.CrewList:
                case Fs20CrewOp.Candidate:
                    ReceiveRoster(msg);
                    break;
                case Fs20CrewOp.QueueState:
                    ApplyQueueState(msg);
                    break;
                case Fs20CrewOp.RearEjectionCanopy:
                    Aircraft plane = ClientAircraft(msg.Aircraft);
                    if (Tandem(plane) && !plane.IsServer) OpenRearEjectionCanopy(plane, msg.Action == 1);
                    break;
                case Fs20CrewOp.CrewLoss:
                    ReceiveCrewLoss(msg);
                    break;
                case Fs20CrewOp.CrewKill:
                    pendingCrewKill = msg;
                    break;
                case Fs20CrewOp.CrewEjected:
                    ReceiveCrewEjection(msg);
                    break;
                case Fs20CrewOp.Closed:
                    if (msg.Aircraft == guestAircraft && msg.Lease == guestLease) ClearGuest();
                    if (msg.Aircraft == pilotAircraft && msg.Lease == pilotLease)
                        ClearPilot();
                    available.Remove(msg.Aircraft);
                    waitingUntil = 0;
                    notice = "Rear seat closed.";
                    break;
                case Fs20CrewOp.Refused:
                    available.Remove(msg.Aircraft);
                    waitingUntil = 0;
                    notice = "Rear seat unavailable or permission denied.";
                    break;
                case Fs20CrewOp.RunAction:
                    if (!pilotSeatOpen || msg.Lease == 0 || msg.Lease != pilotLease || msg.Aircraft != pilotAircraft ||
                        !GameManager.GetLocalPlayer(out Player pilot) || !pilot.Aircraft ||
                        pilot.Aircraft.NetId != msg.Aircraft || !LiveSeat(pilot.Aircraft) || !pilot.Aircraft.LocalSim) return;
                    var action = (Fs20WsoAction)msg.Action;
                    bool accepted = Fs20WsoControls.Execute(pilot.Aircraft, action, msg.Target, msg.ExpectedTarget);
                    if (action != Fs20WsoAction.JammerOn || !accepted)
                        Send(Fs20CrewOp.PilotActionResult, msg.Aircraft, msg.Lease, msg.Action, accepted ? 1u : 0u);
                    break;
                case Fs20CrewOp.PanelSample:
                    if (msg.Lease == 0 || msg.Aircraft != guestAircraft || msg.Lease != guestLease) return;
                    if (panelSample.Lease == guestLease && Time.unscaledTime < sampleExpiry)
                    {
                        int advance = (int)((msg.Target >> 24) - (panelSample.Target >> 24)) & 255;
                        if (advance == 0 || advance >= 128) return;
                    }
                    panelSample = msg;
                    sampleExpiry = Time.unscaledTime + 1.5f;
                    break;
                case Fs20CrewOp.GuestActionResult:
                    if (msg.Aircraft != guestAircraft || msg.Lease != guestLease) return;
                    if ((Fs20WsoAction)msg.Action == Fs20WsoAction.JammerOn && msg.Target == 0)
                        jammerRequested = false;
                    notice = msg.Target != 0 ? "Command sent to aircraft." : "Command blocked by aircraft systems.";
                    break;
            }
        }

        private IEnumerator BoardRearSeat(uint aircraftId, uint lease)
        {
            float deadline = Time.unscaledTime + 3f;
            while (guestAircraft == aircraftId && guestLease == lease && !ClientAircraft(aircraftId) &&
                Time.unscaledTime < deadline) yield return null;
            if (guestAircraft != aircraftId || guestLease != lease) yield break;
            var replica = ClientAircraft(aircraftId);
            if (!LiveSeat(replica))
            {
                Leave();
                notice = "The aircraft is no longer available.";
                yield break;
            }
            ReceiveRadar(replica, (byte)guestRadar);
            // The stock selector destroys its preview and restores camera settings at frame end.
            Airbase returnBase = Fs20CrewSelector.HideForBoarding();
            if (returnBase) yield return null;
            deadline = Time.unscaledTime + 3f;
            while (guestAircraft == aircraftId && guestLease == lease)
            {
                var aircraft = ClientAircraft(aircraftId);
                if (!GameManager.GetLocalPlayer(out Player wso) || wso.Aircraft || !LiveSeat(aircraft)) break;
                if (Fs20WsoView.Enter(aircraft))
                {
                    guestBoarding = false;
                    notice = "WSO aboard.";
                    SetWindow(false);
                    yield break;
                }
                if (Time.unscaledTime >= deadline) break;
                yield return null;
            }
            if (guestAircraft != aircraftId || guestLease != lease) yield break;
            Leave();
            notice = "Could not enter the rear view.";
            queueStatus = notice;
            if (returnBase && !returnBase.UnitDestroyed() && GameplayUI.i &&
                GameManager.GetLocalPlayer(out Player local) && !local.Aircraft && local.HQ == returnBase.CurrentHQ)
            {
                GameplayUI.i.SelectAirbase(returnBase);
                GameplayUI.i.SelectAircraft();
            }
            else SetWindow(true);
        }

        private Aircraft samplingPlane;
        private Turbojet[] samplingJets;
        private float nextPanel, sampleExpiry;
        private Fs20CrewMessage panelSample;
        private uint panelSequence;

        private void SendPanelSample()
        {
            nextPanel = Time.unscaledTime + .2f;
            if (!pilotSeatOpen || !CrewHostReady || GameManager.gameState != GameState.Multiplayer ||
                !GameManager.GetLocalPlayer(out Player pilot) || !pilot.Aircraft) return;
            var plane = pilot.Aircraft;
            if (plane.NetId != pilotAircraft || !plane.LocalSim || !LiveSeat(plane)) return;
            if (samplingPlane != plane)
            {
                samplingJets = Fs20WsoDisplay.FindEngines(plane);
                samplingPlane = plane;
            }
            var power = plane.GetPowerSupply();
            float charge = power ? power.GetCharge() : float.NaN;
            var msg = Message(Fs20CrewOp.PanelSample, pilotAircraft, pilotLease,
                float.IsFinite(charge) ? (byte)Mathf.RoundToInt(Mathf.Clamp01(charge)*100f) : byte.MaxValue);
            // Reuse the two fixed-width words of the crew packet. The first
            // packs two 11-bit RPM ratios (per mille), two fire flags and a
            // sequence byte. The second carries signed thrust in tenths of kN.
            msg.Target = (++panelSequence & 255u) << 24;
            for (int side = 0; side < 2; side++)
            {
                var jet = samplingJets[side];
                float rpm = jet ? jet.GetRPMRatio() : float.NaN;
                float thrust = jet ? jet.GetThrust() : float.NaN;
                uint packed = float.IsFinite(rpm) ? (uint)Mathf.Clamp(Mathf.RoundToInt(rpm*1000f),0,2046) : 2047u;
                if (jet && jet.engineFire) packed |= 2048u;
                int force = float.IsFinite(thrust) ? Mathf.Clamp(Mathf.RoundToInt(thrust*.01f),-32767,32767) : -32768;
                msg.Target |= packed << (12 * side);
                msg.ExpectedTarget |= (uint)(force & 65535) << (16 * side);
            }
            NetworkManagerNuclearOption.i.Client.Send(msg, Channel.Unreliable);
        }

        internal bool TryPanelSample(Aircraft plane, out Fs20CrewMessage sample)
        {
            sample = panelSample;
            return plane && guestLease != 0 && sample.Lease == guestLease && sample.Aircraft == plane.NetId &&
                sample.Aircraft == guestAircraft && Time.unscaledTime < sampleExpiry;
        }
        private void Update()
        {
            if (NetworkManagerNuclearOption.IsLoaded && pilotLease != 0 && Time.unscaledTime >= nextPanel) SendPanelSample();
            if (!NetworkManagerNuclearOption.IsLoaded) return;
            var manager = NetworkManagerNuclearOption.i;
            var server = manager ? manager.Server : null;
            var client = manager ? manager.Client : null;
            if (server != null && server.Active && server.MessageHandler != null && server.MessageHandler != serverHandler)
            {
                foreach (var existing in seats.Values) existing.Ai?.EndControl();
                if (GameManager.gameState == GameState.Multiplayer) aiSorties.Clear();
                seats.Clear();
                crewQueue.Clear();
                rosterDirty = false;
                serverHandler = server.MessageHandler;
                serverHandler.RegisterHandler<Fs20CrewMessage>(OnServerMessage, allowUnauthenticated: false);
            }
            if (client != null && client.IsConnected && client.MessageHandler != null && client.MessageHandler != clientHandler)
            {
                crewLosses.Clear();
                pendingCrewKill = default;
                clientHandler = client.MessageHandler;
                clientHandler.RegisterHandler<Fs20CrewMessage>(OnClientMessage, allowUnauthenticated: false);
            }
            INetworkPlayer currentHost = client != null && client.IsConnected ? client.Player : null;
            if (host != currentHost)
            {
                ClearGuest();
                ClearPilot();
                crewLosses.Clear();
                pendingCrewKill = default;
                available.Clear();
                ClearLocalQueue();
                waitingUntil = 0;
                notice = null;
                host = currentHost;
                if (currentHost == null) advertisedHost = null;
                SetWindow(false);
            }
            if (server == null || !server.Active)
            {
                foreach (var existing in seats.Values) existing.Ai?.EndControl();
                if (GameManager.gameState == GameState.Multiplayer) aiSorties.Clear();
                seats.Clear();
                crewQueue.Clear();
                rosterDirty = false;
            }
            else if (Time.unscaledTime >= nextSweep && (seats.Count > 0 || crewQueue.Count > 0 || aiSorties.Count > 0))
            {
                nextSweep = Time.unscaledTime + .2f;
                foreach (var lost in aiSorties.Keys.Where(a => !a).ToArray()) aiSorties.Remove(lost);
                SweepSeats();
                SweepCrewQueue();
            }
            if (guestAircraft != 0 && !guestBoarding && (!LiveSeat(WsoAircraft) ||
                GameManager.GetLocalPlayer(out Player local) && local.Aircraft ||
                !Fs20WsoView.KeepSeat(WsoAircraft))) Leave();
            if (jammerRequested && Time.unscaledTime >= nextJammer)
            {
                nextJammer = Time.unscaledTime + .45f;
                RequestAction(Fs20WsoAction.JammerOn);
            }
            if (waitingUntil != 0f && Time.unscaledTime >= waitingUntil)
            {
                waitingUntil = 0f;
                notice = "No reply. Check that the lobby host also has FS-20 Multicrew.";
            }
            UpdateLocalQueue();
            UpdateSinglePlayerWso();
            UpdateNavigation();
            ReadRearEjectionInput();
            bool windowAvailable = SinglePlayerWsoAircraft || GameManager.gameState == GameState.Multiplayer && CrewHostReady;
            if (windowAvailable && Input.GetKeyDown(windowKey.Value))
                SetWindow(!windowOpen);
            else if (windowOpen && !windowAvailable) SetWindow(false);
        }

        private void SetWindow(bool open)
        {
            if (windowOpen == open) return;
            windowOpen = open;
            if (open)
            {
                Fs20WsoView.ReleasePointer();
                previousCursorLock = Cursor.lockState;
                previousCursorVisible = Cursor.visible;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else
            {
                Cursor.lockState = previousCursorLock;
                Cursor.visible = previousCursorVisible;
            }
        }

        private void OnDestroy()
        {
            navigation.Dispose();
            SetWindow(false);
            if (SinglePlayerWsoAircraft) LeaveSinglePlayerWso();
            ClearGuest();
            ClearPilot();
            ClearLocalQueue();
            if (Instance == this) Instance = null;
            if (ReferenceEquals(AppDomain.CurrentDomain.GetData(ServiceKey), this))
                AppDomain.CurrentDomain.SetData(ServiceKey, null);
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused && Instance == this) Fs20WsoView.ReleasePointer();
        }

        private void OnGUI()
        {
            if (Instance == this) Fs20WsoView.DrawPointer();
            if (!windowOpen || (!SinglePlayerWsoAircraft && (GameManager.gameState != GameState.Multiplayer || !CrewHostReady))) return;
            window = GUILayout.Window(0x2020C, window, DrawWindow, "FS-20 / MULTICREW");
        }

        private void DrawWindow(int id)
        {
            if (GameManager.GetLocalPlayer(out Player player) && Tandem(player.Aircraft))
            {
                GUILayout.Label(pilotLease != 0 ? "Pilot · WSO " + CrewName(operatorId) : "Pilot");
                GUILayout.Label("Opening the rear seat delegates weapon systems to a teammate.");
                if (GUILayout.Button(pilotSeatOpen ? "Close rear seat" : "Open rear seat")) SetSeatOpen(!pilotSeatOpen);
            }
            else if (WsoAircraft)
            {
                GUILayout.Label("WSO · Pilot " + (WsoAircraft.Player ? CrewName(WsoAircraft.Player.NetId) : "AI"));
                DrawControls(WsoAircraft);
                if (GUILayout.Button("Focus MFDs")) SetWindow(false);
                if (GUILayout.Button("Eject")) RequestRearEjection();
                if (GUILayout.Button("Leave aircraft"))
                {
                    if (SinglePlayerWsoAircraft) LeaveSinglePlayerWso();
                    else Leave();
                }
            }
            else if (!player || !player.Aircraft)
            {
                if (GUILayout.Button("Find a rear seat")) RequestSeats();
                seatScroll = GUILayout.BeginScrollView(seatScroll, GUILayout.MaxHeight(170f));
                foreach (uint aircraftId in available.OrderBy(value => value))
                {
                    Aircraft plane = ClientAircraft(aircraftId);
                    if (plane && plane.Player && GUILayout.Button("Join " + CrewName(plane.Player.NetId) + " · " + plane.definition.code))
                        Join(aircraftId);
                }
                GUILayout.EndScrollView();
            }
            else GUILayout.Label("Leave your current aircraft to use a rear seat.");
            if (notice != null) GUILayout.Label(notice);
            if (GUILayout.Button("Close menu · " + windowKey.Value)) SetWindow(false);
            GUI.DragWindow(new Rect(0, 0, window.width, 24f));
        }

        private void DrawControls(Aircraft plane)
        {
            if (!plane.weaponManager || plane.weaponStations == null)
            {
                GUILayout.Label("Aircraft systems are loading.");
                return;
            }
            GUILayout.BeginHorizontal();
            ActionButton("Flares", Fs20WsoAction.Flare, Fs20WsoControls.CanUseCountermeasure(plane, Fs20WsoAction.Flare));
            ActionButton("Chaff", Fs20WsoAction.Chaff, Fs20WsoControls.CanUseCountermeasure(plane, Fs20WsoAction.Chaff));
            var mode = RearRadar(plane);
            ActionButton("Radar · " + Fs20WsoControls.RadarLabel(plane), Fs20WsoAction.ToggleRadar,
                mode == RadarMode.On || mode == RadarMode.Standby);
            bool buttons = GUI.enabled;
            GUI.enabled = buttons && (jammerRequested || Fs20WsoControls.CanUseCountermeasure(plane, Fs20WsoAction.JammerOn));
            if (GUILayout.Button(jammerRequested ? "Stop jamming" : "Start jamming"))
                ToggleJammer();
            GUI.enabled = buttons;
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            var current = plane.weaponManager.currentWeaponStation;
            GUILayout.Label("Stores");
            stationScroll = GUILayout.BeginScrollView(stationScroll, GUILayout.Height(88f));
            foreach (var station in plane.weaponStations.Where(Fs20WsoControls.CanSelectStation))
            {
                string label = $"{(station == current ? "▶ " : "")}{station.WeaponInfo.shortName}  ×{station.GetAmmoLoaded()}";
                if (GUILayout.Button(label)) RequestAction(Fs20WsoAction.SelectStation, (uint)station.Number);
            }
            GUILayout.EndScrollView();
            bool canRelease = Fs20WsoControls.CanSelectStation(current);
            ActionButton("Release selected store", Fs20WsoAction.Fire, canRelease, canRelease ? (uint)current.Number : 0);

            GUILayout.Space(6f);
            GUILayout.Label("Native sensor tracks");
            targetScroll = GUILayout.BeginScrollView(targetScroll, GUILayout.Height(98f));
            if (Event.current.type == EventType.Layout)
                contacts = Fs20WsoControls.Targets(plane).Distinct()
                    .OrderBy(target => (target.transform.position - plane.transform.position).sqrMagnitude)
                    .ThenBy(target => target.NetId).ToArray();
            if (contacts.Length == 0) GUILayout.Label("No selectable tracks.");
            var selectedTargets = plane.weaponManager.GetTargetList();
            bool sharedCrew = !SinglePlayerWsoAircraft;
            foreach (Unit target in contacts)
            {
                string name = target && target.definition ? target.definition.unitName : "Track lost";
                if (target && (sharedCrew ? target.NetId == guestDesignatedTarget : selectedTargets.Contains(target))) name = "▶ " + name;
                if (GUILayout.Button(name) && target) RequestAction(Fs20WsoAction.SelectTarget, target.NetId);
            }
            GUILayout.EndScrollView();
            ActionButton("Clear target", Fs20WsoAction.ClearTarget, sharedCrew ? guestDesignatedTarget != 0 : selectedTargets.Count > 0);
        }

        private void ActionButton(string label, Fs20WsoAction action, bool available, uint argument = 0)
        {
            bool previous = GUI.enabled;
            GUI.enabled = previous && available;
            if (GUILayout.Button(label)) RequestAction(action, argument);
            GUI.enabled = previous;
        }
    }
}
