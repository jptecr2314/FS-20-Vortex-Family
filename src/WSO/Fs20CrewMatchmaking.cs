using Vortex.StrikeCrew.Networking;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;

namespace Vortex.StrikeCrew
{
    public sealed partial class Fs20Multicrew
    {
        private enum CrewQueueReason : uint
        {
            None,
            Unavailable,
            DeployEnded,
            AircraftReady,
            AircraftNotVisible
        }

        private sealed class CrewQueueEntry
        {
            internal INetworkPlayer Peer;
            internal Player Player;
            internal FactionHQ Team;
            internal uint Variant, Request;
            internal ulong Order;
            internal bool AsWso;
            internal CrewQueueEntry Partner, Invitation;
            internal bool Quick, Incoming;
            internal uint InvitationId;
            internal float Expires;
            internal float BoardingDeadline;
            internal AiSortie Ai;
        }

        private readonly Dictionary<INetworkPlayer, CrewQueueEntry> crewQueue = new Dictionary<INetworkPlayer, CrewQueueEntry>();
        private ulong nextQueueOrder;
        private uint queuedVariant, queueSequence, pendingQueuedBoard, boardingVariant;
        private float queueReplyDeadline;
        private string queueStatus;
        private enum AiLaunch { None, Offered, Requested, Approved, Launching }
        private AiLaunch aiLaunch;
        private const byte OfferAi = 4, ApproveAi = 8;
        internal bool CanRequestAi => IsQueued && QueuedAsWso && !IsMatched && aiLaunch == AiLaunch.Offered;
        internal bool AiApproved => aiLaunch == AiLaunch.Approved;
        internal bool LaunchingAi => aiLaunch == AiLaunch.Launching;

        internal void RequestAiPilot()
        {
            if (!CanRequestAi) return;
            aiLaunch = AiLaunch.Requested;
            queueStatus = "Requesting AI pilot…";
            queueReplyDeadline = Time.unscaledTime + 5f;
            if (!Send(Fs20CrewOp.RequestAiPilot, queuedVariant, queueSequence)) ClearLocalQueue();
        }

        internal void LaunchAiPilot()
        {
            aiLaunch = AiLaunch.Launching;
            queueReplyDeadline = Time.unscaledTime + 35f;
            queueStatus = "Waiting for the aircraft…";
        }

        internal bool IsQueued => queuedVariant != 0;
        internal bool IsSelectorBoarding => pendingQueuedBoard != 0 || guestBoarding;
        internal bool HasSelectorBooking => IsQueued || IsSelectorBoarding;
        internal bool QueuedAsWso { get; private set; }
        internal bool IsMatched { get; private set; }
        internal string QueueStatus => queueStatus;
        internal bool CrewQueueAvailable => GameManager.gameState == GameState.Multiplayer && CrewHostReady &&
            guestAircraft == 0 && GameManager.GetLocalPlayer(out Player local) && local && local.HQ && !local.Aircraft;
        internal bool IsQueuedFor(AircraftDefinition definition) => IsQueued && VariantCode(definition) == queuedVariant;
        internal bool IsSelectorBookingFor(AircraftDefinition definition) =>
            IsQueuedFor(definition) || IsSelectorBoarding && VariantCode(definition) == boardingVariant;

        private static uint VariantCode(AircraftDefinition definition)
        {
            if (!definition) return 0;
            if (definition.jsonKey == "JP_FS20_E") return 1;
            if (definition.jsonKey == "JP_FS20_EX") return 3;
            return definition.jsonKey == "JP_EF20_G" ? 2u : 0u;
        }

        internal void QueueCrew(AircraftDefinition definition, bool asWso)
        {
            uint variant = VariantCode(definition);
            if (variant == 0 || !CrewQueueAvailable || IsQueuedFor(definition) && QueuedAsWso == asWso) return;
            if (++queueSequence == 0) ++queueSequence;
            pendingQueuedBoard = 0;
            ResetChoice();
            aiLaunch = AiLaunch.None;
            queuedVariant = variant;
            QueuedAsWso = asWso;
            IsMatched = false;
            queueStatus = "Joining crew queue…";
            queueReplyDeadline = Time.unscaledTime + 4f;
            if (!Send(Fs20CrewOp.QueueCrew, variant, queueSequence, asWso ? (byte)1 : (byte)0))
                ClearLocalQueue();
        }

        internal void CancelQueue()
        {
            if (IsQueued || pendingQueuedBoard != 0) Send(Fs20CrewOp.CancelQueue, lease: queueSequence);
            ClearLocalQueue();
        }

        internal void CancelSelectorBoarding()
        {
            CancelQueue();
            if (guestBoarding) Leave();
        }

        private void ClearLocalQueue()
        {
            aiLaunch = AiLaunch.None;
            ResetChoice();
            queuedVariant = 0;
            pendingQueuedBoard = 0;
            if (!guestBoarding) boardingVariant = 0;
            QueuedAsWso = IsMatched = false;
            queueReplyDeadline = 0;
            queueStatus = null;
        }

        private void ApplyQueueState(Fs20CrewMessage state)
        {
            if (!IsQueued || state.Lease != queueSequence) return;
            queueReplyDeadline = 0;
            if (state.Aircraft == 0)
            {
                uint requestedVariant = queuedVariant;
                bool requestedWso = QueuedAsWso;
                ClearLocalQueue();
                switch ((CrewQueueReason)state.Target)
                {
                    case CrewQueueReason.Unavailable:
                        queueStatus = "Crew queue unavailable. Join a team without an assigned aircraft.";
                        break;
                    case CrewQueueReason.DeployEnded:
                        queueStatus = "Crew queue ended after deploying a different aircraft.";
                        break;
                    case CrewQueueReason.AircraftReady when requestedWso:
                        pendingQueuedBoard = state.Lease;
                        boardingVariant = requestedVariant;
                        queueReplyDeadline = Time.unscaledTime + 5f;
                        queueStatus = "Aircraft ready. Opening the rear seat…";
                        break;
                    case CrewQueueReason.AircraftNotVisible:
                        queueStatus = "The deployed aircraft could not be reached. Queue again to find a crew.";
                        break;
                }
                return;
            }
            if (state.Aircraft != queuedVariant) return;
            QueuedAsWso = (state.Action & 1) != 0;
            IsMatched = (state.Action & 2) != 0;
            Quick = (state.Action & Auto) != 0;
            Incoming = (state.Action & Received) != 0;
            OtherPlayer = state.Target;
            invitationId = state.ExpectedTarget;
            if (IsMatched || OtherPlayer != 0) candidates.Clear();
            // A match or an incoming request takes precedence over a late AI click.
            if (QueuedAsWso && !IsMatched && (state.Action & ApproveAi) != 0 && aiLaunch == AiLaunch.Requested)
            {
                aiLaunch = AiLaunch.Approved;
                queueReplyDeadline = Time.unscaledTime + 4f;
                return;
            }
            aiLaunch = (state.Action & OfferAi) != 0 ? AiLaunch.Offered : AiLaunch.None;
            queueStatus = IsMatched ? (QueuedAsWso ? "Waiting for pilot to fly" : "Crew ready")
                : OtherPlayer != 0 ? (Incoming ? (QueuedAsWso ? "Pilot invitation" : "WSO request") : "Awaiting reply")
                : (state.Action & Gone) == Gone ? "Partner unavailable"
                : (state.Action & Denied) != 0 ? "Request declined"
                : (state.Action & Expired) != 0 ? "Request expired"
                : Quick ? "Searching for crew…"
                : QueuedAsWso ? "Available pilots" : "Available WSOs";
        }

        private void UpdateLocalQueue()
        {
            if (!IsQueued && pendingQueuedBoard == 0) return;
            if (GameManager.gameState != GameState.Multiplayer)
            {
                CancelQueue();
                return;
            }
            if (queueReplyDeadline == 0 || Time.unscaledTime < queueReplyDeadline) return;
            CancelQueue();
            queueStatus = "No crew queue response. Check the host's multicrew version.";
        }

        private void EnqueueCrew(INetworkPlayer sender, Player player, Fs20CrewMessage request)
        {
            if (crewQueue.TryGetValue(sender, out CrewQueueEntry previous))
                DropQueueEntry(previous, CrewQueueReason.None, notifyEntry: false);
            if (request.Aircraft < 1 || request.Aircraft > 3 || request.Lease == 0 || request.Action > 1 ||
                !player.HQ || player.Aircraft || seats.Values.Any(seat => seat.Guest == sender))
            {
                Reply(sender, Message(Fs20CrewOp.QueueState, lease: request.Lease, target: (uint)CrewQueueReason.Unavailable));
                SweepCrewQueue();
                return;
            }

            var entry = new CrewQueueEntry
            {
                Peer = sender,
                Player = player,
                Team = player.HQ,
                Variant = request.Aircraft,
                Request = request.Lease,
                Order = ++nextQueueOrder,
                AsWso = request.Action == 1
            };
            crewQueue.Add(sender, entry);
            rosterDirty = true;
            SweepCrewQueue();
            if (entry.Partner == null) ReportQueue(entry);
        }

        private void DropQueueEntry(CrewQueueEntry entry, CrewQueueReason reason, bool notifyEntry = true)
        {
            if (!crewQueue.Remove(entry.Peer)) return;
            rosterDirty = true;
            if (entry.Invitation != null) EndInvitation(entry, Gone, false);
            if (notifyEntry)
                Reply(entry.Peer, Message(Fs20CrewOp.QueueState, lease: entry.Request, target: (uint)reason));
            if (entry.Partner == null) return;
            CrewQueueEntry waiting = entry.Partner;
            entry.Partner = waiting.Partner = null;
            waiting.BoardingDeadline = 0;
            ReportQueue(waiting, Gone);
        }

        private void MatchWaitingCrew()
        {
            var waitingPilots = crewQueue.Values.Where(entry => !entry.AsWso && entry.Quick && Available(entry))
                .OrderBy(entry => entry.Order);
            foreach (CrewQueueEntry pilot in waitingPilots)
            {
                CrewQueueEntry wso = crewQueue.Values.Where(entry => entry.AsWso && entry.Quick && Compatible(pilot, entry))
                    .OrderBy(entry => entry.Order).FirstOrDefault();
                if (wso == null) continue;
                Pair(pilot, wso);
            }
        }

        private void SweepCrewQueue()
        {
            foreach (CrewQueueEntry entry in crewQueue.Values.ToArray())
            {
                if (!PlayerFor(entry.Peer, out Player player) || player != entry.Player || !player.HQ || player.HQ != entry.Team)
                {
                    DropQueueEntry(entry, CrewQueueReason.Unavailable);
                    continue;
                }
                if (entry.Invitation != null && Time.unscaledTime >= entry.Expires) EndInvitation(entry, Expired);
                Aircraft plane = player.Aircraft;
                if (plane && (entry.AsWso || entry.Partner == null || plane.disabled ||
                    plane.definition && VariantCode(plane.definition) != entry.Variant))
                    DropQueueEntry(entry, CrewQueueReason.DeployEnded);
            }
            foreach (var entry in crewQueue.Values.Where(e => e.Ai != null).ToArray())
                TryBoardAiCrew(entry);
            MatchWaitingCrew();
            foreach (CrewQueueEntry pilot in crewQueue.Values.Where(entry => !entry.AsWso && entry.Partner != null).ToArray())
                TryBoardMatchedCrew(pilot);
            PublishRoster();
        }

        private void ReserveAiPilot(INetworkPlayer peer, Player player, Fs20CrewMessage request)
        {
            if (!crewQueue.TryGetValue(peer, out var entry) || entry.Request != request.Lease ||
                entry.Variant != request.Aircraft || !entry.AsWso || entry.Player != player || entry.Ai != null) return;
            if (entry.Partner != null || entry.Invitation != null)
            {
                ReportQueue(entry);
                return;
            }
            // Reserve this queue entry before acknowledging the click. The stock launch still
            // validates the inventory, airbase and loadout. No aircraft is created by this packet.
            if (!player.Aircraft && !player.AircraftSpawnPending && player.HQ && player.HQ == entry.Team &&
                !seats.Values.Any(seat => seat.Guest == peer))
            {
                for (int i = player.OwnedAirframes.Count - 1; i >= 0; i--)
                {
                    var owned = player.OwnedAirframes[i];
                    if (!TandemDefinition(owned.Definition)) continue;
                    entry.Quick = false;
                    rosterDirty = true;
                    entry.Ai = new AiSortie
                    {
                        Player = player, Airframe = owned, Deadline = Time.unscaledTime + 30f
                    };
                    ReportQueue(entry);
                    PublishRoster();
                    return;
                }
            }
            DropQueueEntry(entry, CrewQueueReason.Unavailable);
        }

        private void TryBoardAiCrew(CrewQueueEntry entry)
        {
            var pending = entry.Ai;
            var plane = pending.Aircraft;
            if (plane)
            {
                ClearAirframeInUse(pending);
                var seat = new Seat { Aircraft = plane, Ai = pending };
                if (plane.weaponManager && CanBoard(entry.Peer, seat) && !seats.ContainsKey(plane.NetId))
                {
                    pending.BeginControl();
                    seats.Add(plane.NetId, seat);
                    DropQueueEntry(entry, CrewQueueReason.AircraftReady);
                    GrantSeat(plane.NetId, seat, entry.Peer, entry.Request);
                    return;
                }
            }
            if (Time.unscaledTime < pending.Deadline) return;
            DropQueueEntry(entry, CrewQueueReason.AircraftNotVisible);
            if (plane && plane.IsServer && !plane.Player && !plane.disabled && plane.IsLanded() &&
                plane.NetworkHQ == entry.Team) plane.ReturnToInventory();
        }

        private void TryBoardMatchedCrew(CrewQueueEntry pilot)
        {
            var plane = pilot.Player.Aircraft;
            if (!plane || VariantCode(plane.definition) != pilot.Variant || !PilotOwns(pilot.Peer, plane)) return;
            uint id = plane.NetId;
            var guest = pilot.Partner;
            if (seats.TryGetValue(id, out Seat seat) && (seat.Guest != null || seat.Pilot != pilot.Peer))
            {
                DropQueueEntry(pilot, CrewQueueReason.Unavailable);
                return;
            }
            if (seat == null) seat = new Seat { Aircraft = plane, Pilot = pilot.Peer };
            if (!CanBoard(guest.Peer, seat))
            {
                if (pilot.BoardingDeadline == 0) pilot.BoardingDeadline = Time.unscaledTime + 8f;
                if (Time.unscaledTime >= pilot.BoardingDeadline) DropQueueEntry(pilot, CrewQueueReason.AircraftNotVisible);
                return;
            }

            seats[id] = seat;
            pilot.Partner = guest.Partner = null;
            DropQueueEntry(pilot, CrewQueueReason.AircraftReady);
            DropQueueEntry(guest, CrewQueueReason.AircraftReady);
            GrantSeat(id, seat, guest.Peer, guest.Request);
        }
    }
}
