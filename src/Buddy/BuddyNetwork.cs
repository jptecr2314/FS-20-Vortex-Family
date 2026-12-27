using System;
using System.Linq;
using System.Collections.Generic;
using HarmonyLib;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using JpT.NuclearOption.VortexConventional;
using UnityEngine;

namespace Vortex.Buddy
{
    // One reliable ordered stream. Clients submit pilot intent only. Fuel reports
    // can constrain the server's available fuel/room, never increase either.
    internal struct BuddyFrame {
        internal const byte Status=40, Fuel=41, Gauge=42;
        internal uint craft, partner;
        internal byte kind, bits;
        internal float value, paid, delivered, spacing, applied, travel;
        internal Vector3 end,axis,mid,reaction,contact,tip;
        internal bool hasTip;
        static void Put(NetworkWriter w,Vector3 v){w.WriteSingle(v.x);w.WriteSingle(v.y);w.WriteSingle(v.z);}
        static Vector3 Get(NetworkReader r)=>new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
        internal static void Write(NetworkWriter w,BuddyFrame f){
            w.WriteByte(f.kind);w.WriteUInt32(f.craft);w.WriteUInt32(f.partner);w.WriteSingle(f.value);
            if(f.kind==Gauge){w.WriteSingle(f.applied);if(f.partner!=0)w.WriteSingle(f.spacing);}
            if(f.kind!=Status)return;
            w.WriteByte(f.bits);w.WriteSingle(f.paid);w.WriteSingle(f.delivered);w.WriteSingle(f.travel);
            if(f.paid<=0)return;
            Put(w,f.end);Put(w,f.axis);Put(w,f.mid);Put(w,f.reaction);Put(w,f.contact);
            bool show=f.partner!=0&&f.hasTip;w.WriteByte((byte)(show?1:0));if(show)Put(w,f.tip);
        }
        internal static BuddyFrame Read(NetworkReader r){
            if(!r.CanReadBytes(13))throw new FormatException("Short refuel frame");
            var f=new BuddyFrame{kind=r.ReadByte(),craft=r.ReadUInt32(),partner=r.ReadUInt32(),value=r.ReadSingle()};
            if(f.kind==Gauge){
                if(!r.CanReadBytes(f.partner!=0?8:4))throw new FormatException("Short formation gauge");
                f.applied=r.ReadSingle();
                if(f.partner!=0)f.spacing=r.ReadSingle();
            }
            if(f.kind!=Status)return f;
            if(!r.CanReadBytes(13))throw new FormatException("Short refuel state");
            f.bits=r.ReadByte();f.paid=r.ReadSingle();f.delivered=r.ReadSingle();f.travel=r.ReadSingle();
            if(f.paid>0){
                if(!r.CanReadBytes(61))throw new FormatException("Short hose state");
                f.end=Get(r);f.axis=Get(r);f.mid=Get(r);f.reaction=Get(r);f.contact=Get(r);
                f.hasTip=r.ReadByte()==1;
                if(f.hasTip){if(!r.CanReadBytes(12))throw new FormatException("Short probe state");f.tip=Get(r);}
            }
            return f;
        }
    }

    public static partial class BuddyOps
    {
        static readonly AccessTools.FieldRef<NetworkIdentity,HashSet<INetworkPlayer>> Observers=
            AccessTools.FieldRefAccess<NetworkIdentity,HashSet<INetworkPlayer>>("observers");
        static readonly Dictionary<Aircraft,float> changes=new Dictionary<Aircraft,float>();
        static readonly Dictionary<Aircraft,float> seen=new Dictionary<Aircraft,float>();
        static readonly Dictionary<Aircraft,float> applied=new Dictionary<Aircraft,float>();
        sealed class InputState {internal INetworkPlayer owner;internal float gauge,time,action,spacing,sample,accounted;internal Aircraft lead;}
        static readonly Dictionary<Aircraft,InputState> controls=new Dictionary<Aircraft,InputState>();
        static INetworkPlayer replying;
        static float broadcast,gaugeAt;
        internal static void InstallNetwork(){
            AnFrame.Install();
            int id=MessagePacker.GetId<BuddyFrame>();
            if(MessagePacker.MessageTypes.TryGetValue(id,out var other)&&other!=typeof(BuddyFrame))
                throw new InvalidOperationException("Buddy protocol collision");
            MessagePacker.RegisterMessage<BuddyFrame>();
            Writer<BuddyFrame>.Write=BuddyFrame.Write;
            Reader<BuddyFrame>.Read=BuddyFrame.Read;
        }
        internal static void RegisterNetwork(MessageHandler handler,bool server){
            AnFrame.Bind(handler,server);
            if(server)handler.RegisterHandler<BuddyFrame>(OnIntent,allowUnauthenticated:false);
            else handler.RegisterHandler<BuddyFrame>(OnStatus,allowUnauthenticated:false);
        }
        static bool RemotePilot(Aircraft a)=>Online&&Authority&&Live(a)&&!a.LocalSim&&a.Player&&a.Player.Aircraft==a&&
            a.Player.Owner is INetworkPlayer owner&&owner.IsAuthenticated&&Fs20Multiplayer.Accepted(owner)&&
            Seat(a) is Pilot p&&!p.dead&&!p.ejected;
        static bool PilotInControl(Aircraft a)=>LocalPilot(a)||RemotePilot(a);
        static bool Feedback(string message){
            if(replying==null)return false;
            Log("pilot command / "+message);
            return true;
        }
        static void SendAction(Aircraft a,Command cmd,Aircraft assigned){
            if(!Fs20Multiplayer.ClientAccepted||!a.LocalSim||!a.Identity.IsSpawned||!a.Client.IsConnected)return;
            var frame=new BuddyFrame{kind=(byte)cmd,craft=a.NetId,partner=assigned?assigned.NetId:0,value=a.GetFuelQuantity()};
            if(frame.kind==BuddyFrame.Gauge)applied.TryGetValue(a,out frame.applied);
            if(frame.kind==BuddyFrame.Gauge&&assigned)
                frame.spacing=Vector3.Dot(a.transform.position-assigned.transform.position,assigned.rb.linearVelocity.normalized);
            a.Client.Send(frame,Channel.Reliable);
        }
        static void OnIntent(INetworkPlayer peer,BuddyFrame f){
            if(!Online||!Authority||peer.IsHost||!peer.IsAuthenticated||!Fs20Multiplayer.Accepted(peer)||
                !(f.value>=0&&f.value<100000)|| (f.kind!=BuddyFrame.Gauge&&(f.kind==0||f.kind>=(byte)Command.Back)))return;
            var server=NetworkManagerNuclearOption.i.Server;
            if(!server.World.TryGetIdentity(f.craft,out var obj))return;
            var a=obj.GetComponent<Aircraft>();
            if(!RemotePilot(a)||a.Player.Owner!=peer)return;
            if(!controls.TryGetValue(a,out var state)||state.owner!=peer)controls[a]=state=new InputState{owner=peer};
            if(f.kind==BuddyFrame.Gauge){
                // A reliable fuel message can cross a gauge in flight. Synchronize
                // consumption against the acknowledged total, never pay twice.
                float inFlight=state.accounted-f.applied;
                if(!(Mathf.Abs(inFlight)<=30f))return;
                state.gauge=Mathf.Max(0,f.value+inFlight);
                state.time=Time.unscaledTime;
                float deficit=state.gauge-a.GetFuelQuantity();
                if(deficit<-.3f)BuddyHose.SyncReplica(a,Mathf.Max(-4f,deficit));
            }else if(state.time<=0){state.gauge=f.value;state.time=Time.unscaledTime;}
            if(f.kind==BuddyFrame.Gauge&&f.partner!=0&&f.spacing< -9f&&f.spacing> -105f){
                var s=Job(a);
                if(s!=null&&s.r==a&&s.d&&s.d.NetId==f.partner&&s.h.Cleared==a){
                    state.spacing=f.spacing;state.lead=s.d;state.sample=Time.time;
                }
            }
            if(f.kind==BuddyFrame.Gauge||Time.unscaledTime<state.action||Time.timeScale<=0)return;
            state.action=Time.unscaledTime+.08f;
            var target=Client(a);
            var command=(Command)f.kind;
            if((command==Command.Clear||command==Command.Breakaway)&&(!target||target.NetId!=f.partner))return;
            if(!Options(a).Contains(command))return;
            replying=peer;
            try { Perform(a,command,target); }
            finally { replying=null; }
        }
        // Match the receiver's view along the flight path within a bounded
        // interpolation window. Lateral aim, orientation, relative speed and
        // every latch condition still come from the server simulation.
        internal static Vector3 TimeAlignment(Aircraft d,Aircraft r){
            if(!Online||r.LocalSim||!controls.TryGetValue(r,out var input)||input.lead!=d)return Vector3.zero;
            float age=Time.time-input.sample;
            if(age<0||age>.35f)return Vector3.zero;
            var axis=d.rb.linearVelocity.normalized;
            float now=Vector3.Dot(r.transform.position-d.transform.position,axis);
            float shift=input.spacing+age*Vector3.Dot(r.rb.linearVelocity-d.rb.linearVelocity,axis)-now;
            float limit=Mathf.Min(44f,.275f*d.rb.linearVelocity.magnitude);
            if(!(shift>=-limit&&shift<=limit))return Vector3.zero;
            return axis*shift;
        }
        internal static float Limit(Aircraft a,float amount,bool debit,float capacity){
            if(!Online||a.LocalSim)return amount;
            if(!RemotePilot(a)||!controls.TryGetValue(a,out var state)||state.owner!=a.Player.Owner||
                Time.unscaledTime-state.time>2f)return 0;
            return Mathf.Min(amount,Mathf.Max(0,(debit?state.gauge-capacity*BuddyHose.Reserve:capacity-state.gauge)-2f));
        }
        internal static void Account(Aircraft a,float amount){
            if(!Online||!Authority||a.LocalSim||!controls.TryGetValue(a,out var state))return;
            state.gauge+=amount;state.accounted+=amount;
            changes.TryGetValue(a,out var pendingFuel);
            changes[a]=pendingFuel+amount;
        }
        static void OnStatus(INetworkPlayer peer,BuddyFrame f){
            if(!Online||Authority||!Fs20Multiplayer.ClientAccepted)return;
            var client=NetworkManagerNuclearOption.i.Client;
            if(peer!=client.Player||!client.World.TryGetIdentity(f.craft,out var obj))return;
            var a=obj.GetComponent<Aircraft>();
            if(!Family(a)||a.disabled)return;
            if(f.kind==BuddyFrame.Fuel){
                if(a.LocalSim&&GameManager.IsLocalAircraft(a)&&Mathf.Abs(f.value)<=10){
                    BuddyHose.ApplyDelta(a,f.value);
                    applied.TryGetValue(a,out float total);applied[a]=total+f.value;
                }
                return;
            }
            if(f.kind!=BuddyFrame.Status)return;
            if(!a.LocalSim&&f.value>=0&&f.value<100000){
                float diff=f.value-a.GetFuelQuantity();
                if(Mathf.Abs(diff)>.08f)BuddyHose.SyncReplica(a,diff);
            }
            seen[a]=Time.unscaledTime;
            if((f.bits&1)!=0)callers.Add(a);else callers.Remove(a);
            var p=(f.bits&2)!=0||f.travel>0?BuddyReceiver.Find(a):Fitted(a);
            if(p){p.Requested=(f.bits&2)!=0;p.RestoreTravel(f.travel);}
            var h=Pod(a);
            if(!h)return;
            Aircraft r=null;
            if(f.partner!=0&&client.World.TryGetIdentity(f.partner,out var partner))
                r=partner.GetComponent<Aircraft>();
            if(!Family(r)||r.NetworkHQ!=a.NetworkHQ)r=null;
            var s=flights.FirstOrDefault(x=>x.h==h);
            if(r){
                if(s==null){s=new Sortie(h);flights.Add(s);}
                s.r=r;
            }else if(s!=null)flights.Remove(s);
            h.Replicate(f,r);
        }
        static void ResetNetwork(){
            broadcast=gaugeAt=0;
            if(controls.Count!=0)controls.Clear();
            if(seen.Count!=0)seen.Clear();
            if(changes.Count!=0)changes.Clear();
            if(applied.Count!=0)applied.Clear();
        }
        static void NetworkTick(){
            float now=Time.unscaledTime;
            if(!Authority&&now>=gaugeAt){
                gaugeAt=now+.25f;
                if(GameManager.GetLocalAircraft(out Aircraft a)&&LocalPilot(a)&&
                    (Job(a)!=null||Pod(a)||callers.Contains(a))){
                    var s=Job(a);
                    var lead=s!=null&&s.r==a&&s.d&&s.h.PaidOut>=1?s.d:null;
                    if(lead)gaugeAt=now+.05f;
                    SendAction(a,(Command)BuddyFrame.Gauge,lead);
                }
            }
            if(now<broadcast)return;
            broadcast=now+.10f;
            if(!Authority){
                foreach(var a in applied.Keys.Where(x=>!x||!LocalPilot(x)).ToArray())applied.Remove(a);
                hoses.RemoveAll(h=>!h||!h.isActiveAndEnabled||!h.Donor);
                flights.RemoveAll(s=>!s.h||!s.d||!s.r||!s.h.isActiveAndEnabled);
                foreach(var a in seen.Keys.Where(x=>!x||now-seen[x]>3).ToArray()){
                    seen.Remove(a);callers.Remove(a);
                    if(!a)continue;
                    Stow(a);var h=Pod(a);if(h)h.Replicate(default,null);
                    flights.RemoveAll(s=>s.d==a||s.r==a);
                }
                return;
            }
            foreach(var item in changes){
                var a=item.Key;
                if(RemotePilot(a)&&controls.TryGetValue(a,out var state)&&state.owner==a.Player.Owner)
                    state.owner.Send(new BuddyFrame{kind=BuddyFrame.Fuel,craft=a.NetId,value=item.Value},Channel.Reliable);
            }
            changes.Clear();
            foreach(var a in controls.Keys.Where(x=>!x||!RemotePilot(x)||controls[x].owner!=x.Player.Owner).ToArray())controls.Remove(a);
            foreach(var a in seen.Keys.Where(x=>!x).ToArray())seen.Remove(a);
            foreach(var a in UnitRegistry.allAircraft){
                if(!Family(a)||!a.Identity||!a.Identity.IsSpawned)continue;
                var h=Pod(a);var p=Fitted(a);
                var partner=h?Client(a):null;
                bool request=callers.Contains(a);
                bool extended=p&&p.Requested;
                if(!request&&!extended&&(!p||p.Travel==0)&&!partner&&Job(a)==null&&(!h||(!h.Offering&&!h.Commanded&&h.PaidOut<=0))){
                    if(!seen.Remove(a))continue;
                }else seen[a]=now;
                var state=new BuddyFrame{kind=BuddyFrame.Status,craft=a.NetId,travel=p?p.Travel:0,value=a.GetFuelQuantity(),bits=(byte)((request?1:0)|(extended?2:0))};
                if(h)h.Capture(ref state);
                foreach(var observer in Observers(a.Identity)){
                    if(observer.IsHost||!observer.IsAuthenticated||!Fs20Multiplayer.Accepted(observer))continue;
                    state.partner=partner&&partner.Identity&&partner.Identity.IsSpawned&&Observers(partner.Identity).Contains(observer)?partner.NetId:0;
                    observer.Send(state,Channel.Reliable);
                }
            }
        }
    }
}
