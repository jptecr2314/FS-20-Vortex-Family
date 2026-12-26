using System.Collections.Generic;
using UnityEngine;
using JpT.NuclearOption.VortexConventional;

namespace Vortex.Buddy
{
    internal enum Command { Refuel, Request, Cancel, Extend, Retract, Disconnect, Offer, StandDown, Deploy, Reel, Clear, Breakaway, Back }

    internal static class BuddySpeed
    {
        internal static string ClosureReading(float metresPerSecond){
            bool metric=PlayerSettings.unitSystem==PlayerSettings.UnitSystem.Metric;
            float speed=metresPerSecond*(metric?3.6f:1.94384f);
            return speed.ToString("+0.0;-0.0;0.0")+(metric?" km/h":" kt");
        }
    }

    public static partial class BuddyOps
    {
        static readonly HashSet<Aircraft> manualProbes=new HashSet<Aircraft>();
        internal static bool LocalPilot(Aircraft a)=>ActiveWorld&&Live(a)&&GameManager.IsLocalAircraft(a)&&Seat(a) is Pilot seat&&!seat.dead&&!seat.ejected&&(seat.playerControlled||seat.currentState is PilotPlayerState);
        static BuddyReceiver Fitted(Aircraft a)=>a&&a.cockpit?a.cockpit.GetComponent<BuddyReceiver>():null;
        static void Stow(Aircraft a){
            manualProbes.Remove(a);
            var p=Fitted(a);
            if(p)p.Requested=false;
        }
        static BuddyHose Pod(Aircraft a){
            foreach(var h in hoses)if(h&&h.isActiveAndEnabled&&h.Donor==a)return h;
            return null;
        }
        static Sortie Job(Aircraft a){
            foreach(var s in flights)if(s.h&&(s.d==a||s.r==a))return s;
            return null;
        }
        internal static IEnumerable<Command> Options(Aircraft a){
            var h=Pod(a);
            var s=Job(a);
            var p=Fitted(a);
            bool receiving=callers.Contains(a)||s?.r==a;
            if(!h||(!h.Offering&&!h.Commanded&&h.PaidOut==0)){
                yield return receiving?(s!=null&&s.h.Flowing?Command.Disconnect:Command.Cancel):Command.Request;
                if(s==null||!s.h.Flowing)yield return p&&p.Requested?Command.Retract:Command.Extend;
            }
            if(h&&!receiving){
                yield return h.Offering?Command.StandDown:Command.Offer;
                yield return h.Commanded?Command.Reel:Command.Deploy;
                if(s!=null&&s.d==a&&s.r){
                    if(h.Commanded&&!h.Cleared)yield return Command.Clear;
                    yield return Command.Breakaway;
                }
            }
            yield return Command.Back;
        }
        internal static void ToggleStore(BuddyHose h){
            if(!h||!LocalPilot(h.Donor))return;
            Execute(h.Donor,h.Commanded?Command.Reel:Command.Deploy,null);
        }
        internal static Aircraft Client(Aircraft a){
            var s=Job(a);
            return s!=null&&s.d==a?s.r:null;
        }
        internal static void Execute(Aircraft a,Command cmd,Aircraft assigned){
            if(!LocalPilot(a)||Time.timeScale<=0)return;
            if(!Authority){SendAction(a,cmd,assigned);return;}
            Perform(a,cmd,assigned);
        }
        static void Perform(Aircraft a,Command cmd,Aircraft assigned){
            var h=Pod(a);var s=Job(a);
            // Revalidate at release. Never turn a stale cancel into a fresh request,
            // or clear the next receiver in line using an old selection.
            if(cmd==Command.Cancel||cmd==Command.Disconnect||cmd==Command.Retract){
                if(callers.Contains(a)||s?.r==a)Request(a);
                Stow(a);return;
            }
            if(cmd==Command.Request){if(!callers.Contains(a)&&s?.r!=a)Request(a);return;}
            if(cmd==Command.Extend){
                if(!Air(a)||h&&(h.Offering||h.Commanded)){Tell("CHECK GEAR / ALTITUDE / ROLE");return;}
                var p=BuddyReceiver.Find(a);
                if(p){p.Requested=true;manualProbes.Add(a);Tell("EXTENDING PROBE");}
                else Tell("PROBE UNAVAILABLE");
                return;
            }
            if(!h||callers.Contains(a)||s?.r==a)return;
            switch(cmd){
                case Command.Offer:
                case Command.Deploy:
                    if(!Air(a)||a.radarAlt<350||a.GetFuelLevel()<=BuddyHose.Reserve+.012f||hold.ContainsKey(a)){
                        Tell("CHECK ALTITUDE / GEAR / RESERVE OR WAIT");return;
                    }
                    Stow(a);h.Offering=true;
                    if(cmd==Command.Deploy)h.Trail(true);
                    Tell(cmd==Command.Deploy?"TRAILING HOSE":"ON STATION");break;
                case Command.Clear:
                    if(!assigned||s==null||s.r!=assigned||!h.Offering||!h.Commanded||h.PaidOut<1||!Air(assigned)){
                        Tell("STANDBY / CHECK HOSE AND RECEIVER");return;
                    }
                    var v=a.rb.linearVelocity;
                    if(Mathf.Abs(a.transform.right.y)>=.14f||Mathf.Abs(v.y)>=7||v.magnitude<=113||v.magnitude>=212){
                        Tell("HOLD LEVEL / "+UnitConverter.SpeedReading(160f));return;
                    }
                    h.Cleared=assigned;Tell(assigned.definition.code+" CLEARED");break;
                case Command.StandDown:
                case Command.Reel:
                case Command.Breakaway:
                    if(cmd==Command.Breakaway&&(!assigned||s==null||s.r!=assigned))return;
                    if(s!=null&&s.r)s.Clear("BREAKAWAY");
                    h.Trail(false);h.Cleared=null;
                    if(cmd==Command.StandDown)h.Offering=false;
                    Tell(!h.Offering?"OFF STATION":cmd==Command.Breakaway?"BREAKAWAY":"REELING IN");break;
            }
        }
        // Pilot correction is opposite the measured probe offset. The tactical page uses raw offsets.
        static string Correction(Vector2 tip){
            var move=-tip;
            string x=Mathf.Abs(move.x)<.05f?"L/R OK":(move.x>0?"RIGHT ":"LEFT ")+Mathf.Abs(move.x).ToString("F1")+" M";
            string y=Mathf.Abs(move.y)<.05f?"V OK":(move.y>0?"UP ":"DOWN ")+Mathf.Abs(move.y).ToString("F1")+" M";
            return $"MOVE  {x}  {y}";
        }

        internal static string Readout(Aircraft a){
            if(!LocalPilot(a)||Time.timeScale<=0)return null;
            var s=Job(a);
            var h=Pod(a);
            if(h&&(h.Offering||h.Commanded||h.PaidOut>0)){
                string status=!h.Commanded?(h.PaidOut>0?"RETRACTING":"STOWED"):h.PaidOut<1?"DEPLOYING":h.Cleared?"CLEARED":"READY";
                if(h.Latched&&!h.Flowing)return "TANKER   /   CONTACT\nHOLD STEADY";
                if(h.Flowing&&h.Receiver)return $"TANKER   /   TRANSFER   {h.Delivered:F0} KG\n{h.Receiver.definition.code}   {h.Receiver.GetFuelLevel()*100:F0}%    OWN   {a.GetFuelLevel()*100:F0}%";
                string task=s!=null&&s.r?$"{s.r.definition.code}   {Vector3.Distance(a.transform.position,s.r.transform.position):F0} M   "+(!h.Commanded?"DEPLOY HOSE":h.Cleared||h.PaidOut<1?"HOLD LEVEL":"CLEAR VIA REFUEL"):h.Offering?"AVAILABLE    HOLD "+UnitConverter.SpeedReading(160f):"OFF STATION";
                return $"TANKER   /   HOSE {status}\n{task}";
            }
            var p=Fitted(a);
            if(s==null||s.r!=a||!s.d||!s.d.rb)
                return callers.Contains(a)?"REFUEL   /   REQUESTED\nSTANDBY FOR TANKER":p&&p.Requested?(p.Extension>=1?"PROBE   /   EXTENDED":"PROBE   /   EXTENDING"):null;
            h=s.h;
            var d=s.d;
            var delta=d.transform.position-a.transform.position;
            float range=delta.magnitude;
            if(h.Latched&&!h.Flowing)return "REFUEL   /   CONTACT\nHOLD STEADY";
            if(h.Flowing){
                // Read the actual attitude of the replicated tanker on both peers.
                float bank=-Mathf.Asin(Mathf.Clamp(d.transform.right.y,-1,1))*Mathf.Rad2Deg;
                string cue=Mathf.Abs(bank)<2?"MATCH SPEED":$"BANK {(bank<0?"L":"R")} {Mathf.Abs(bank):F0}°";
                return $"REFUEL   /   CONNECTED   +{h.Delivered:F0} KG\nFUEL   {a.GetFuelLevel()*100:F1}%    {cue}";
            }
            if(range<100&&h.PaidOut==1&&h.Commanded&&p&&p.Ready&&p.Extension>=1){
                var tip=h.MeasureTip(a,p.Tip,out float gap,out float closure,out bool fast);
                return $"{Correction(tip)}  GAP {gap:F1} M\n"+(gap<-.16f?"FALL BACK":fast?(closure>=3?"SLOW DOWN":"MATCH SPEED"):"CLOSURE")+$"    {BuddySpeed.ClosureReading(closure)}";
            }
            int brg=Mathf.RoundToInt(Mathf.Repeat(Mathf.Atan2(delta.x,delta.z)*Mathf.Rad2Deg,360))%360;
            string dist=range<1000?$"{range:F0} M":$"{range/1000:F1} KM";
            return $"{d.definition.code}   BRG {brg:000}   {dist}\n{d.transform.GlobalPosition().y:F0} M   {UnitConverter.SpeedReading(d.rb.linearVelocity.magnitude)}   "+(h.PaidOut==1?"JOIN LEFT":"STANDBY");
        }
    }
}
