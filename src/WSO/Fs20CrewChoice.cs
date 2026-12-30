using Vortex.StrikeCrew.Networking;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.UIStyleSystem;
using UnityEngine;

namespace Vortex.StrikeCrew
{
    public sealed partial class Fs20Multicrew
    {
        // QueueState.Target identifies the other player, never an aircraft. For a pending
        // request ExpectedTarget identifies this invitation, independent of both queue leases.
        private const byte Auto = 16, Received = 32, Denied = 64, Expired = 128, Gone = Denied | Expired;
        private const float ReplySeconds = 25f;
        private uint nextInvitation, invitationId;
        private bool rosterDirty;
        internal bool Quick { get; private set; }
        internal bool Incoming { get; private set; }
        internal uint OtherPlayer { get; private set; }
        internal bool PendingChoice => OtherPlayer != 0 && !IsMatched;
        internal bool Browsing => IsQueued && !IsMatched && !PendingChoice && !LaunchingAi &&
            aiLaunch != AiLaunch.Requested && !AiApproved && queueReplyDeadline == 0;
        internal struct Candidate
        {
            internal uint Id, Ticket;
        }
        private readonly List<Candidate> candidates = new List<Candidate>();
        internal IReadOnlyList<Candidate> Candidates => candidates;

        internal static string CrewName(uint id)
        {
            var player = FeedPlayer(id);
            string name = player ? player.GetDisplayName(PlayerNameContext.Other) : null;
            return string.IsNullOrWhiteSpace(name) ? "Player #" + id :
                name.Replace('<', '‹').Replace('>', '›').Replace('\n', ' ').Replace('\r', ' ').Trim();
        }

        private void ResetChoice()
        {
            OtherPlayer = invitationId = 0;
            Incoming = Quick = false;
            candidates.Clear();
        }

        private void ReceiveRoster(Fs20CrewMessage msg)
        {
            if (!IsQueued || msg.Lease != queueSequence || msg.Aircraft != queuedVariant) return;
            if (msg.Operation == Fs20CrewOp.CrewList) candidates.Clear();
            else if (msg.Target != 0 && !IsMatched && !PendingChoice)
                candidates.Add(new Candidate { Id = msg.Target, Ticket = msg.ExpectedTarget });
        }

        internal void ToggleQuick()
        {
            if (Browsing) Send(Fs20CrewOp.QuickMatch, queuedVariant, queueSequence, Quick ? (byte)0 : (byte)1);
        }

        internal void Invite(Candidate choice)
        {
            if (Browsing && choice.Id != 0)
                Send(Fs20CrewOp.Invite, queuedVariant, queueSequence, target: choice.Id, expectedTarget: choice.Ticket);
        }

        internal void Answer(bool accept)
        {
            if (PendingChoice && (!accept || Incoming))
                Send(accept ? Fs20CrewOp.Accept : Fs20CrewOp.Decline, queuedVariant, queueSequence,
                    target: OtherPlayer, expectedTarget: invitationId);
        }

        private static bool Available(CrewQueueEntry e) => e.Partner == null && e.Invitation == null && e.Ai == null &&
            e.Player && !e.Player.Aircraft && e.Team && e.Team == e.Player.HQ && Connected(e.Peer);

        private static bool Compatible(CrewQueueEntry a, CrewQueueEntry b) =>
            a.Team == b.Team && a.Variant == b.Variant && a.AsWso != b.AsWso && Available(a) && Available(b);

        private static void ReportQueue(CrewQueueEntry e, byte outcome = 0)
        {
            var other = e.Partner ?? e.Invitation;
            byte flags = (byte)((e.AsWso ? 1 : 0) | (e.Partner != null ? 2 : 0) |
                (e.AsWso && other == null ? (e.Ai == null ? OfferAi : ApproveAi) : 0) |
                (e.Quick ? Auto : 0) | (e.Incoming ? Received : 0) | outcome);
            var state = Message(Fs20CrewOp.QueueState, e.Variant, e.Request, flags,
                other != null && other.Player ? other.Player.NetId : 0);
            state.ExpectedTarget = e.InvitationId;
            Reply(e.Peer, state);
        }

        private void PublishRoster()
        {
            if (!rosterDirty) return;
            rosterDirty = false;
            var waiting = crewQueue.Values.Where(Available).OrderBy(e => e.Order).ToArray();
            foreach (var viewer in waiting)
            {
                Reply(viewer.Peer, Message(Fs20CrewOp.CrewList, viewer.Variant, viewer.Request));
                foreach (var who in waiting)
                {
                    if (!Compatible(viewer, who)) continue;
                    var item = Message(Fs20CrewOp.Candidate, viewer.Variant, viewer.Request, target: who.Player.NetId);
                    item.ExpectedTarget = (uint)who.Order;
                    Reply(viewer.Peer, item);
                }
            }
        }

        private static void ClearInvitation(CrewQueueEntry a, CrewQueueEntry b)
        {
            a.Invitation = b.Invitation = null;
            a.Incoming = b.Incoming = false;
            a.InvitationId = b.InvitationId = 0;
        }

        private void EndInvitation(CrewQueueEntry a, byte outcome, bool notify = true)
        {
            var b = a.Invitation;
            ClearInvitation(a, b);
            if (notify) ReportQueue(a, outcome == Expired ? outcome : (byte)0);
            ReportQueue(b, outcome);
            rosterDirty = true;
        }

        private void Pair(CrewQueueEntry a, CrewQueueEntry b)
        {
            ClearInvitation(a, b);
            a.Quick = b.Quick = false;
            a.Partner = b;
            b.Partner = a;
            ReportQueue(a);
            ReportQueue(b);
            rosterDirty = true;
        }

        private void HandleCrewChoice(INetworkPlayer sender, Player player, Fs20CrewMessage msg)
        {
            if (!crewQueue.TryGetValue(sender, out var entry) || entry.Player != player ||
                entry.Request != msg.Lease || entry.Variant != msg.Aircraft || entry.Partner != null ||
                entry.Ai != null || player.HQ != entry.Team || player.Aircraft || player.AircraftSpawnPending) return;
            if (msg.Operation == Fs20CrewOp.QuickMatch && Available(entry))
            {
                entry.Quick = msg.Action == 1;
                ReportQueue(entry);
                MatchWaitingCrew();
            }
            else if (msg.Operation == Fs20CrewOp.Invite && Available(entry))
            {
                var to = crewQueue.Values.FirstOrDefault(e => (uint)e.Order == msg.ExpectedTarget &&
                    Compatible(entry, e) && e.Player.NetId == msg.Target && !e.Player.AircraftSpawnPending);
                if (to == null) { ReportQueue(entry, Gone); return; }
                if (++nextInvitation == 0) ++nextInvitation;
                entry.Quick = to.Quick = false;
                entry.Invitation = to;
                to.Invitation = entry;
                to.Incoming = true;
                entry.Expires = to.Expires = Time.unscaledTime + ReplySeconds;
                entry.InvitationId = to.InvitationId = nextInvitation;
                ReportQueue(entry);
                ReportQueue(to);
                rosterDirty = true;
            }
            else if (entry.Invitation != null && msg.ExpectedTarget == entry.InvitationId)
            {
                var from = entry.Invitation;
                if (!PlayerFor(from.Peer, out var other) || other != from.Player || other.HQ != entry.Team ||
                    other.Aircraft || other.AircraftSpawnPending || from.Invitation != entry)
                    EndInvitation(entry, Gone);
                else if (Time.unscaledTime >= entry.Expires) EndInvitation(entry, Expired);
                else if (msg.Target != other.NetId) return;
                else if (msg.Operation == Fs20CrewOp.Accept && entry.Incoming) Pair(entry, from);
                else if (msg.Operation == Fs20CrewOp.Decline) EndInvitation(entry, entry.Incoming ? Denied : Gone);
            }
            PublishRoster();
        }
    }
}
