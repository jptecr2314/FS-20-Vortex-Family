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
            internal CrewQueueEntry Partner;
            internal float BoardingDeadline;
        }

        private readonly Dictionary<INetworkPlayer, CrewQueueEntry> crewQueue = new Dictionary<INetworkPlayer, CrewQueueEntry>();
        private ulong nextQueueOrder;
        private uint queuedVariant, queueSequence, pendingQueuedBoard, boardingVariant;
        private float queueReplyDeadline;
        private string queueStatus;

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
            queueStatus = IsMatched
                ? (QueuedAsWso ? "Pilot found. Waiting for them to fly." : "WSO found. Select your loadout and fly.")
                : (QueuedAsWso ? "Waiting for a pilot on your team…" : "Waiting for a WSO on your team…");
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
            SweepCrewQueue();
            if (entry.Partner == null) ReportQueue(entry);
        }

        private static void ReportQueue(CrewQueueEntry entry)
        {
            byte state = (byte)((entry.AsWso ? 1 : 0) | (entry.Partner != null ? 2 : 0));
            Reply(entry.Peer, Message(Fs20CrewOp.QueueState, entry.Variant, entry.Request, state));
        }

        private void DropQueueEntry(CrewQueueEntry entry, CrewQueueReason reason, bool notifyEntry = true)
        {
            if (!crewQueue.Remove(entry.Peer)) return;
            if (notifyEntry)
                Reply(entry.Peer, Message(Fs20CrewOp.QueueState, lease: entry.Request, target: (uint)reason));
            if (entry.Partner == null) return;
            CrewQueueEntry waiting = entry.Partner;
            entry.Partner = waiting.Partner = null;
            ReportQueue(waiting);
        }

        private void MatchWaitingCrew()
        {
            var waitingPilots = crewQueue.Values.Where(entry => !entry.AsWso && entry.Partner == null && !entry.Player.Aircraft)
                .OrderBy(entry => entry.Order);
            foreach (CrewQueueEntry pilot in waitingPilots)
            {
                CrewQueueEntry wso = crewQueue.Values.Where(entry => entry.AsWso && entry.Partner == null &&
                    entry.Variant == pilot.Variant && entry.Team == pilot.Team && !entry.Player.Aircraft)
                    .OrderBy(entry => entry.Order).FirstOrDefault();
                if (wso == null) continue;
                pilot.Partner = wso;
                wso.Partner = pilot;
                ReportQueue(pilot);
                ReportQueue(wso);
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
                Aircraft plane = player.Aircraft;
                if (plane && (entry.AsWso || entry.Partner == null || plane.disabled ||
                    plane.definition && VariantCode(plane.definition) != entry.Variant))
                    DropQueueEntry(entry, CrewQueueReason.DeployEnded);
            }
            MatchWaitingCrew();
            foreach (CrewQueueEntry pilot in crewQueue.Values.Where(entry => !entry.AsWso && entry.Partner != null).ToArray())
                TryBoardMatchedCrew(pilot);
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
