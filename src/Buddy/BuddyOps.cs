using System;
using System.Linq;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;
using JpT.NuclearOption.VortexConventional;

namespace Vortex.Buddy
{
    // One coordinator per authoritative world. References are never saved in mission data.
    public static partial class BuddyOps
    {
        static readonly List<BuddyHose> hoses=new List<BuddyHose>();
        static readonly List<Sortie> flights=new List<Sortie>();
        static readonly Dictionary<Aircraft,float> waiting=new Dictionary<Aircraft,float>();
        static readonly Dictionary<Aircraft,float> hold=new Dictionary<Aircraft,float>();
        static readonly Dictionary<FactionHQ,float> pending=new Dictionary<FactionHQ,float>();
        static readonly AccessTools.FieldRef<FactionHQ,List<Aircraft>> Active=AccessTools.FieldRefAccess<FactionHQ,List<Aircraft>>("activeAIAircraft");
        static readonly AccessTools.FieldRef<AIPilotCombatModes,List<Missile>> Alerts=AccessTools.FieldRefAccess<AIPilotCombatModes,List<Missile>>("missileAlerts");
        static ConfigEntry<KeyboardShortcut> shortcut;
        static ConfigEntry<bool> dispatch, receive;
        // Clear to the outside of the left hose before releasing AI back to combat.
        sealed class Departure {
            internal Vector3 vector;
            internal float until;
            internal Guide guide=new Guide();
        }
        static readonly Dictionary<Aircraft,Departure> exits=new Dictionary<Aircraft,Departure>();
        sealed class Holding {
            internal Aircraft tanker;
            internal int slot;
            internal Guide guide=new Guide();
            internal Vector3 track;
            internal float turn;
            internal void Fly(Aircraft a){
                if(Air(tanker)){
                    var v=tanker.rb.linearVelocity;
                    var f=Flat(v);
                    var offset=Vector3.Cross(Vector3.up,f)*(155+slot*95)-f*(390+slot*160)+Vector3.up*(60+slot*65);
                    var error=tanker.transform.position+offset-a.transform.position;
                    var command=v+Vector3.ClampMagnitude(error*.18f,85);
                    command.y=Mathf.Clamp(command.y,-26,26);
                    guide.Aim(a,command,false);
                }else{
                    if(Time.time>turn){turn=Time.time+46;track=-track;}
                    guide.Aim(a,track*150+Vector3.up*Mathf.Clamp((2300-a.transform.GlobalPosition().y)*.1f,-15,25),false);
                }
            }
        }
        static readonly Dictionary<Aircraft,Holding> stack=new Dictionary<Aircraft,Holding>();
        static void Sequence(){
            foreach(var a in stack.Keys.Where(a=>!a||!waiting.ContainsKey(a)).ToArray())stack.Remove(a);
            foreach(var a in waiting.Keys){
                if(!a||Human(a))continue;
                var lead=flights.FirstOrDefault(s=>s.d&&s.d.NetworkHQ==a.NetworkHQ);
                if(lead==null&&(!pending.TryGetValue(a.NetworkHQ,out float until)||until<Time.time+12)){
                    stack.Remove(a);continue;
                }
                if(!stack.TryGetValue(a,out var order)){
                    int slot=0;
                    while(stack.Values.Any(o=>o.slot==slot))slot++;
                    stack[a]=order=new Holding{slot=slot,track=Flat(a.rb.linearVelocity),turn=Time.time+45};
                }
                order.tanker=lead?.d;
            }
        }
        static float next,nextMessage;
        static readonly HashSet<Aircraft> callers=new HashSet<Aircraft>();
        internal static bool Online=>GameManager.gameState==GameState.Multiplayer&&Fs20Multiplayer.SessionActive;
        internal static bool ActiveWorld=>GameManager.gameState==GameState.SinglePlayer||Online;
        internal static bool Authority=>GameManager.gameState==GameState.SinglePlayer||(Online&&Fs20Multiplayer.BuddyHost);
        static Aircraft caller {
            get {return GameManager.GetLocalAircraft(out Aircraft a)&&a&&callers.Contains(a)?a:null;}
        }
        internal static void Install(Harmony h,ConfigFile c){
            shortcut=c.Bind("Buddy refueling","Request or cancel",KeyboardShortcut.Empty,"Request a tanker or cancel your slot.");
            BuddyWheel.Install(h);
            BuddyScope.Install(h);
            dispatch=c.Bind("Buddy refueling","AI dispatch",true,"Use an available AI launch slot and a stocked FS-20 for an allied fuel request.");
            receive=c.Bind("Buddy refueling","AI receivers",true,"Allow unengaged, low-fuel FS-20s to join a friendly hose.");
            h.Patch(AccessTools.Method(typeof(FactionHQ),"DeployAIAircraft"),prefix:new HarmonyMethod(typeof(BuddyOps),nameof(Deploy)));
            h.Patch(AccessTools.Method(typeof(AIPilotCombatModes),"ChooseCombatMode"),prefix:new HarmonyMethod(typeof(BuddyOps),nameof(NativeMode)));
            h.Patch(AccessTools.Method(typeof(AIPilotCombatModes),"FixedUpdateState"),prefix:new HarmonyMethod(typeof(BuddyOps),nameof(Steer)){priority=Priority.First});
        }
        internal static void Track(BuddyHose h){if(ActiveWorld && !hoses.Contains(h))hoses.Add(h);}
        static bool Family(Aircraft a)=>a && a.definition && BuddyPlugin.Family.Contains(a.definition.jsonKey);
        static bool Live(Aircraft a)=>Family(a)&&(a.LocalSim||Online)&&!a.disabled&&a.NetworkHQ&&a.rb&&a.cockpit&&!a.cockpit.IsDetached();
        static Pilot Seat(Aircraft a)=>a&&a.pilots!=null&&a.pilots.Length>0?a.pilots[0]:null;
        static bool Human(Aircraft a)=>a && (a.Player!=null||GameManager.IsLocalAircraft(a)||Seat(a)?.playerControlled==true);
        static bool Air(Aircraft a)=>Live(a)&&!a.gearDeployed&&a.radarAlt>120&&!a.IsLanded()&&a.rb.linearVelocity.sqrMagnitude>75*75;
        static bool Bot(Aircraft a){
            var p=Seat(a);
            return a.LocalSim&&!Human(a)&&p!=null&&!p.dead&&!p.ejected&&p.AICombatState!=null&&p.currentState==p.AICombatState&&a.autopilot;
        }
        static bool Danger(Aircraft a)=>Bot(a)&&Alerts(Seat(a).AICombatState)?.Count>0;
        static bool Free(Aircraft a)=>Bot(a)&&!Danger(a)&&!Seat(a).flightInfo.EnemyContact;
        static bool Outbound(Aircraft a){
            if(!Live(a)||!Bot(a)||a.gearDeployed||a.GetFuelLevel()<.43f||hold.ContainsKey(a)||Danger(a))return false;
            if(!pending.ContainsKey(a.NetworkHQ)&&!hoses.Any(h=>h&&h.Donor==a))return false;
            if(a.loadout?.mounts!=null)foreach(var m in a.loadout.mounts)
                if(m.WeaponMount&&m.WeaponMount.jsonKey==BuddyPlugin.Key)return true;
            return hoses.Any(h=>h&&h.Donor==a);
        }
        static bool Assigned(Aircraft a)=>a&&(exits.ContainsKey(a)||flights.Any(s=>s.r==a||s.d==a));
        static void Tell(string text){
            if(Feedback(text))return;
            if(AircraftActionsReport.i) AircraftActionsReport.i.ReportText("BUDDY / "+text,2.7f);
        }
        static void Log(string text)=>Debug.Log("[Buddy] "+text);
        public static void Request(Aircraft a){
            if(!PilotInControl(a))return;
            if(callers.Contains(a)||flights.Any(s=>s.r==a)){
                foreach(var s in flights)if(s.r==a)s.Clear("CANCELLED");
                Stow(a);waiting.Remove(a);callers.Remove(a);hold[a]=Time.time+20;Tell("REQUEST CANCELLED");return;
            }
            if(!Air(a)||a.GetFuelLevel()>.985f||hoses.Any(h=>h&&h.Donor==a&&(h.Offering||h.Commanded||h.PaidOut>0))){
                Tell("CHECK PROBE / GEAR / FUEL");return;
            }
            hold.Remove(a);callers.Add(a);waiting[a]=Time.time;Tell("REQUEST SENT");nextMessage=Time.time+3;
        }
        static bool Candidate(Aircraft a){
            if(!Air(a)||Assigned(a)||hold.ContainsKey(a)||hoses.Any(h=>h&&h.Donor==a&&(!Human(a)||h.Offering||h.Commanded||h.PaidOut>0)))return false;
            var f=a.GetFuelLevel();
            return callers.Contains(a)?f<.99f:receive.Value&&f>.16f&&f<=.38f&&Free(a);
        }
        static float Score(Aircraft a)=>a.GetFuelLevel()-(callers.Contains(a)?.16f:0f)-Mathf.Min(.25f,(Time.time-waiting[a])*.0015f);
        // Otherwise equal requests used to follow registry order, sending
        // entire formations across adjacent tanker tracks. One km costs
        // one percentage point of priority, capped below a pilot request.
        static float JoinScore(Aircraft tanker,Aircraft receiver) =>
            Score(receiver)+Mathf.Min(.04f,Vector3.Distance(tanker.transform.position,receiver.transform.position)*.00001f);
        // Only replace a native deployment opportunity. Never create aircraft directly.
        static bool Deploy(FactionHQ __instance){
            var hq=__instance;
            if(!Authority||!dispatch.Value||waiting.Count==0||!hq)return true;
            if(pending.TryGetValue(hq,out float until)&&until>Time.time)return true;
            if(hoses.Any(h=>h&&h.isActiveAndEnabled&&Live(h.Donor)&&h.Donor.NetworkHQ==hq&&
                (!Human(h.Donor)||h.Offering)&&h.Donor.GetFuelLevel()>.36f))return true;
            var needy=waiting.Keys.Where(a=>Candidate(a)&&a.NetworkHQ==hq).OrderBy(Score).FirstOrDefault();
            if(!needy)return true;
            int friends=hq.factionPlayers.Count;
            int foes=FactionRegistry.GetAllHQs().Where(x=>x!=hq).Sum(x=>x.GetPlayers(false).Count);
            int reserve=hq.reserveAirframes+friends*hq.extraReservesPerPlayer;
            if(Active(hq).Count>=hq.AIAircraftLimit+foes*hq.addAIPerEnemyPlayer-friends*hq.reduceAIPerFriendlyPlayer)return true;
            pending[hq]=Time.time+12;
            var fields=hq.GetAirbases().Where(x=>x&&x.CurrentHQ==hq).OrderBy(x=>(x.transform.position-needy.transform.position).sqrMagnitude).ToList();
            foreach(var field in fields)
            foreach(var def in Encyclopedia.i.aircraft.Where(x=>x&&BuddyPlugin.Family.Contains(x.jsonKey)&&Fs20VariantAvailability.Enabled(x)).OrderBy(x=>x.jsonKey=="JP_FS20_CTOL"?0:x.value)){
                if(!JpT.NuclearOption.SharedAirframes.SharedAirframeStock.SharedTryGet(hq.AircraftSupply,def,out var supply)||supply.Count<=reserve||!field.CanSpawnAircraft(def))continue;
                var kit=new Loadout();bool fitted=false;
                foreach(var group in def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets){
                    var item=group.weaponOptions.FirstOrDefault(w=>w&&(w.jsonKey==BuddyPlugin.Key||w.jsonKey=="gun_20mm_internal_500"));
                    fitted|=item&&item.jsonKey==BuddyPlugin.Key;
                    kit.mounts.Add(Loadout.Mount.FromWeaponMountSafe(item));
                }
                if(!fitted)continue;
                var paint=new LiveryKey(def.aircraftParameters.GetRandomLiveryForFaction(hq.faction));
                if(!field.TrySpawnAircraft(null,def,paint,kit,null,1f).Allowed)continue;
                pending[hq]=Time.time+160;
                Log("launched "+def.jsonKey+" at "+field.name);
                if(needy==caller)Tell(def.code+" / SCRAMBLE");
                return false;
            }
            return true;
        }
        internal static void Update(){
            if(!ActiveWorld){
                ResetNetwork();
                if(hoses.Count>0||flights.Count>0||waiting.Count>0||hold.Count>0||pending.Count>0){
                    foreach(var s in flights)s.Clear("END");
                    stack.Clear();exits.Clear();flights.Clear();hoses.Clear();waiting.Clear();hold.Clear();pending.Clear();
                }
                foreach(var aircraft in manualProbes.ToArray())Stow(aircraft);
                callers.Clear();manualProbes.Clear();
                next=nextMessage=0;return;
            }
            if(Time.timeScale<=0)return;
            if(Online)NetworkTick();
            if(shortcut.Value.MainKey!=KeyCode.None&&shortcut.Value.IsDown()&&GameManager.GetLocalAircraft(out Aircraft own)&&LocalPilot(own))Execute(own,callers.Contains(own)||Job(own)?.r==own?Command.Cancel:Command.Request,null);
            if(!Authority)return;
            if(Time.time<next)return;
            foreach(var a in manualProbes.Where(x=>!PilotInControl(x)||!Air(x)).ToArray())Stow(a);
            next=Time.time+.25f;
            callers.RemoveWhere(x=>!Air(x)||!PilotInControl(x));
            foreach(var a in exits.Keys.Where(a=>!a||!Air(a)||!Bot(a)||Danger(a)||exits[a].until<=Time.time).ToArray())exits.Remove(a);
            foreach(var a in hold.Keys.Where(a=>!a||hold[a]<=Time.time).ToArray())hold.Remove(a);
            foreach(var h in pending.Keys.Where(h=>!h||pending[h]<=Time.time).ToArray())pending.Remove(h);
            hoses.RemoveAll(h=>!h||!h.isActiveAndEnabled||!h.Donor);
            foreach(var a in waiting.Keys.Where(a=>!Candidate(a)||Time.time-waiting[a]>300).ToArray()){
                if(a&&Time.time-waiting[a]>300)hold[a]=Time.time+90;
                waiting.Remove(a);
                if(a&&callers.Remove(a)&&GameManager.IsLocalAircraft(a)){Tell("UNABLE / RETURN TO BASE");}
            }
            if(receive.Value)foreach(var a in UnitRegistry.allAircraft)
                if(Family(a)&&!waiting.ContainsKey(a)&&Candidate(a))waiting[a]=Time.time;
            foreach(var h in hoses){
                if(!Live(h.Donor)||flights.Any(s=>s.h==h)||hold.ContainsKey(h.Donor))continue;
                if(Human(h.Donor)?h.Offering:Bot(h.Donor)&&Air(h.Donor)&&h.Donor.radarAlt>480)flights.Add(new Sortie(h));
            }
            for(int i=flights.Count-1;i>=0;i--){
                var s=flights[i];
                if(!s.Tick()){if(s.h){s.h.Offering=false;s.h.Trail(false);}s.Clear("OFF STATION");flights.RemoveAt(i);}
            }
            Sequence();
            if(caller&&waiting.ContainsKey(caller)&&Time.time>nextMessage){
                nextMessage=Time.time+5;
                bool inbound=hoses.Any(h=>Live(h.Donor)&&h.Donor.NetworkHQ==caller.NetworkHQ&&(!Human(h.Donor)||h.Offering));
                Tell(inbound?"STANDBY / TANKER BUSY OR CLIMBING":"NO TANKER YET / MONITOR FUEL");
            }
        }
        static bool NativeMode(Aircraft ___aircraft)=>!Authority||!Family(___aircraft)||(!Assigned(___aircraft)&&!stack.ContainsKey(___aircraft)&&!Outbound(___aircraft))||!Bot(___aircraft)||Danger(___aircraft);
        static bool Steer(Pilot __0){
            if(!Authority||__0==null||(stack.Count==0&&flights.Count==0&&hoses.Count==0&&pending.Count==0&&exits.Count==0))return true;
            var a=__0.aircraft;
            if(a&&stack.TryGetValue(a,out var order)&&Seat(a)==__0&&Air(a)&&Bot(a)&&!Danger(a)){
                order.Fly(a);return false;
            }
            if(a&&exits.TryGetValue(a,out var exit)&&Seat(a)==__0&&Bot(a)&&Air(a)&&!Danger(a)){
                exit.guide.Aim(a,exit.vector,false);return false;
            }
            foreach(var s in flights){
                if(a!=s.d&&a!=s.r)continue;
                if(!Live(a)||!Bot(a)||Seat(a)!=__0||Danger(a)||!Air(a)||!s.h||!Live(s.d))return true;
                return !s.Fly(a);
            }
            // The game can delay mounting stores while a hangar launch is in low detail.
            if(Family(a)&&Seat(a)==__0&&Outbound(a)&&a.radarAlt>12){
                var goal=a.transform.GlobalPosition()+Flat(a.rb.linearVelocity)*2600+Vector3.up*(a.radarAlt<1500?480:30);
                a.autopilot.AutoAim(goal,true,false,false,.75f,25,false,220,Vector3.zero);
                a.GetInputs().throttle=Mathf.Clamp(.45f+(172-a.rb.linearVelocity.magnitude)*.03f,.1f,1);
                return false;
            }
            return true;
        }
        static Vector3 Flat(Vector3 v)=>Vector3.ProjectOnPlane(v,Vector3.up).normalized;
        static void Home(Aircraft a){
            if(!Bot(a)||Danger(a))return;
            var p=Seat(a);
            if(p.AILandingState==null)p.AILandingState=new AIPilotLandingState();
            p.SwitchState(p.AILandingState);
            Log("RTB "+a.definition.code);
        }
        // World-space station, independent of floating-origin shifts. A service
        // turn starts tangent to the existing run and keeps its handedness.
        sealed class Station
        {
            const float Radius=10500f;
            readonly Vector2 limits;
            Vector3 center;
            int side;
            float roll;
            public bool Active=>side!=0;
            public Station(){
                var map=UnityEngine.Object.FindFirstObjectByType<MapSettings>();
                if(map&&map.MapSize.x>0&&map.MapSize.y>0)limits=map.MapSize*.5f;
            }
            static Vector3 Position(Aircraft a){
                var p=a.transform.GlobalPosition();
                return new Vector3(p.x,0,p.z);
            }
            float Margin(Vector3 p)=>limits.x<=0?float.PositiveInfinity:
                Mathf.Min(limits.x-Mathf.Abs(p.x),limits.y-Mathf.Abs(p.z));
            public bool NearEdge(Aircraft a){
                var p=Position(a);
                return Margin(p+Flat(a.rb.linearVelocity)*3400)<Radius+2500;
            }
            public bool SafeJoin(Aircraft receiver)=>Margin(Position(receiver))>Radius+3000;
            public void Leave(){side=0;roll=0;}
            public void Begin(Aircraft a){
                if(Active)return;
                var f=Flat(a.rb.linearVelocity);
                if(f.sqrMagnitude<.5f)return;
                var lateral=Vector3.Cross(Vector3.up,f)*Radius;
                // Half of the roll-in distance, including the native pilot's lag.
                var p=Position(a)+f*1350;
                float right=Margin(p+lateral),left=Margin(p-lateral);
                side=right<Radius+2000 && (left>right || (left==right&&Vector3.Dot(p,lateral)>0))?-1:1;
                center=p+lateral*side;
                if(limits.x>0){
                    float x=Mathf.Max(0,limits.x-Radius-1800),z=Mathf.Max(0,limits.y-Radius-1800);
                    center.x=Mathf.Clamp(center.x,-x,x);
                    center.z=Mathf.Clamp(center.z,-z,z);
                }
            }
            public Vector3 Course(Aircraft a,Vector3 f,out float bank){
                var offset=Position(a)-center;
                float radial=offset.magnitude;
                var v=Vector3.ProjectOnPlane(a.rb.linearVelocity,Vector3.up);
                var normal=radial>1?offset/radial:-side*Vector3.Cross(Vector3.up,f);
                float outward=Vector3.Dot(v,normal);
                // Curvature feed-forward plus damping for cross-track error.
                float accel=v.sqrMagnitude/Radius+(radial-Radius)*.00085f+outward*.055f;
                float demand=Mathf.Clamp(Mathf.Atan2(accel,9.81f)*Mathf.Rad2Deg,5,18);
                roll=Mathf.MoveTowards(roll,demand,Time.fixedDeltaTime);
                bank=roll;
                return Quaternion.AngleAxis(side*roll*.15f,Vector3.up)*f;
            }
        }
        sealed class Sortie
        {
            internal readonly BuddyHose h;
            internal readonly Aircraft d;
            internal Aircraft r;
            readonly bool manual;
            Vector3 track,exitOffset,trim;
            readonly Station station;
            float altitude,started,last,assigned,clearAt;
            bool wet,final,joining;
            float lostAt;

            BuddyReceiver probe;
            readonly Guide lead=new Guide(),wing=new Guide();
            internal Sortie(BuddyHose reel){
                h=reel;d=h.Donor;manual=Human(d);
                track=Flat(d.rb.linearVelocity);
                altitude=Mathf.Max(2100,d.transform.GlobalPosition().y);
                started=last=Time.time;
                if(!manual&&Authority)station=new Station();
                Log("on station "+d.definition.code);
            }
            internal void Clear(string reason){
                if(h){h.Cleared=null;if(!manual||h.Receiver)h.Trail(false);}
                if(probe)probe.Requested=false;
                if(r){
                    Stow(r);
                    callers.Remove(r);
                    hold[r]=Time.time+(wet?90:25);
                    if(GameManager.IsLocalAircraft(r)||GameManager.IsLocalAircraft(d))Tell(reason);
                    Log(reason+" "+r.definition.code);
                    if(Air(r)&&Bot(r)&&!Danger(r)&&Authority){
                        if(r.GetFuelLevel()<=.22f)Home(r);
                        else if(d&&d.rb&&(r.transform.position-d.transform.position).sqrMagnitude<180*180){
                            var forward=Flat(d.rb.linearVelocity);
                            exits[r]=new Departure{vector=forward*145-Vector3.Cross(Vector3.up,forward)*42-Vector3.up*4,until=Time.time+9};
                        }
                    }
                }
                probe=null;r=null;trim=exitOffset=Vector3.zero;wet=joining=final=false;lostAt=0;last=Time.time;clearAt=last+10;wing.Reset();
            }
            internal bool Tick(){
                float now=Time.time;
                if(!h||!h.isActiveAndEnabled||!Air(d)||Human(d)!=manual||(!manual&&!Bot(d)))return false;
                if(Danger(d)||d.radarAlt<350||d.GetFuelLevel()<=BuddyHose.Reserve+.012f||
                   (!manual&&(now-started>850||(!r&&now-last>120)))){
                    h.Trail(false);hold[d]=now+35;
                    if(!manual)Home(d);
                    return false;
                }
                if(manual&&(!h.Offering||!PilotInControl(d)))return false;
                if(!manual&&r&&!callers.Contains(r)&&Human(r)&&Vector3.Distance(d.transform.position,r.transform.position)>1250){Clear("RECEIVER LEFT");return true;}
                var v=d.rb.linearVelocity;
                // Only a managed AI turn has a wider bank envelope. Retain
                // the normal roll, speed, altitude and hose breakaway checks.
                bool circling=station!=null&&station.Active;
                bool steady=Mathf.Abs(d.transform.right.y)<(circling?.39f:.14f)&&
                    (!circling||Mathf.Abs(Vector3.Dot(d.rb.angularVelocity,d.transform.forward))<.12f)&&
                    Mathf.Abs(v.y)<7&&v.magnitude>113&&v.magnitude<212;
                if(!r&&!ReferenceEquals(r,null)){Clear("RECEIVER LOST");return true;}
                if(!r&&now>=clearAt){
                    var pick=h.Receiver;
                    if(!pick)pick=waiting.Keys.Where(a=>a!=d&&Candidate(a)&&a.NetworkHQ==d.NetworkHQ&&
                        Vector3.Distance(d.transform.position,a.transform.position)<50000).OrderBy(a=>JoinScore(d,a)).FirstOrDefault();
                    if(!pick&&!Online&&!manual&&GameManager.GetLocalAircraft(out Aircraft near)&&near&&near!=d&&Air(near)&&LocalPilot(near)&&
                       near.NetworkHQ==d.NetworkHQ&&!hold.ContainsKey(near)&&!Assigned(near)&&near.GetFuelLevel()<.99f&&
                       Vector3.Distance(near.transform.position,d.transform.position)<170)pick=near;
                    if(pick){
                        r=pick;waiting.Remove(r);assigned=now;h.Cleared=manual?null:r;
                        if(station!=null&&(!circling||station.SafeJoin(r))&&(r.transform.position-d.transform.position).sqrMagnitude>6000*6000){
                            // Offset intercept, then roll out along the receiver's course.
                            station.Leave();
                            joining=true;
                            altitude=Mathf.Clamp(r.transform.GlobalPosition().y,2100,5000);
                        }
                        Log("assigned "+r.definition.code+" to "+d.definition.code);
                        if(GameManager.IsLocalAircraft(d))Tell(r.definition.code+" JOINING / HOLD "+UnitConverter.SpeedReading(160f));
                    }
                }
                if(station!=null&&!station.Active){
                    // Intercept a distant in-bounds receiver first. Do not
                    // chase one off the chart or roll abruptly in the basket.
                    bool edge=station.NearEdge(d);
                    if(joining&&edge&&r&&!station.SafeJoin(r))joining=false;
                    bool longWait=now-(r?assigned:last)>65;
                    if(!joining&&(h.Flowing||edge||longWait))station.Begin(d);
                }
                if(!r){if(!manual&&h.Commanded)h.Trail(false);return true;}
                if(!Air(r)||(Human(r)&&!PilotInControl(r))||r.NetworkHQ!=d.NetworkHQ||Danger(r)||(!Human(r)&&(!Bot(r)||!receive.Value))||
                   (!wet&&now-assigned>280)||now-assigned>570||(!Human(r)&&!wet&&r.GetFuelLevel()<.13f)){
                    Clear("BREAKAWAY");return true;
                }
                var distance=Vector3.Distance(r.transform.position,d.transform.position);
                if(joining){
                    var delta=r.transform.position-d.transform.position;
                    var direction=Flat(r.rb.linearVelocity);
                    if(distance>5500)track=Flat(delta+direction*1800+Vector3.Cross(Vector3.up,direction)*1200);
                    else {track=direction;joining=false;}
                }
                if(h.Flowing&&!wet){wet=true;Log("contact "+r.definition.code);}
                if(r.GetFuelLevel()>=(Human(r)?.998f:.82f)||(wet&&!h.Flowing)){
                    Clear(h.Flowing?"TRANSFER COMPLETE":"DISCONNECT");return true;
                }
                if(!steady&&distance<1500&&(manual||distance<200)){
                    if(lostAt==0)lostAt=now;
                    if(now-lostAt>35){Clear("UNSTABLE / RESET");return true;}
                }else lostAt=0;
                if(distance<90&&!steady){Clear("BREAKAWAY / HOLD LEVEL");return true;}
                if(!manual&&distance<1100&&steady&&!h.Commanded)h.Trail(true);
                if(!manual&&!steady&&distance>110&&!wet&&h.Commanded)h.Trail(false);
                if(distance<130&&h.Commanded&&h.Cleared==r){
                    probe=BuddyReceiver.Find(r);
                    if(!probe){Clear("PROBE UNAVAILABLE");return true;}
                    probe.Requested=true;
                }
                return true;
            }
            internal bool Fly(Aircraft a){
                var origin=d.transform.position;
                var v=d.rb.linearVelocity;
                var f=Flat(v);
                if(a==d){
                    if(manual)return false;
                    var climb=Mathf.Clamp((altitude-d.transform.GlobalPosition().y)*.16f,-12,25);
                    if(d.radarAlt<650)climb=30;
                    float bank=55;
                    var course=station!=null&&station.Active?station.Course(d,f,out bank):track;
                    lead.Aim(d,course*(joining?210:160)+Vector3.up*climb,false,bank);
                    return true;
                }
                if(!r||!Air(d)||Danger(d)||!h.isActiveAndEnabled||(manual&&!h.Offering))return false;
                var right=Vector3.Cross(Vector3.up,f);
                var dif=origin-r.transform.position;
                float range=dif.magnitude;
                float behind=Vector3.Dot(dif,f);
                var err=dif-f*105-right*8-Vector3.up*6;
                if(behind<23&&range>100)err-=right*90;
                if(!h.Commanded&&!manual&&!final)err-=f*135;
                if(!final&&h.Cleared==r&&h.Commanded&&h.PaidOut==1&&probe&&probe.Extension>=1&&behind>36&&err.magnitude<64&&
                    (r.rb.linearVelocity-v).magnitude<12)final=true;
                if(final&&(h.Cleared!=r||!probe||!h.Commanded||range>170))final=false;
                Vector3 want;
                if(final){
                    var axis=h.BasketAxis;
                    var tip=h.Receiver==r&&Authority?h.GuidanceTip:probe.Tip;
                    var gap=h.Coupler-tip;
                    float axial=Vector3.Dot(gap,axis);
                    var cross=gap-axis*axial;
                    if(h.Flowing){
                        if(exitOffset==Vector3.zero)exitOffset=d.transform.InverseTransformDirection(h.Coupler-origin);
                        gap=d.transform.TransformDirection(exitOffset+Vector3.forward*.85f)+origin-tip;
                        if(station!=null&&station.Active)trim=Vector3.MoveTowards(trim,Vector3.zero,Time.fixedDeltaTime*.35f);
                        want=v+Vector3.ClampMagnitude(gap*.85f,1.3f)+Vector3.ProjectOnPlane(trim,axis);
                    }else{
                        float close=Mathf.Clamp((axial+.045f)*.76f,-2,Mathf.Clamp(axial*.22f,.38f,8));
                        if(cross.magnitude>.125f&&axial<2)close=Mathf.Clamp(axial-1.25f,-1,.3f);
                        if(axial<6&&cross.magnitude<2){
                            var aimError=cross+axis*Mathf.Clamp(axial-(cross.magnitude>.125f?1.25f:-.035f),-.3f,.3f);
                            trim=Vector3.ClampMagnitude(trim+aimError*Time.fixedDeltaTime*.6f,1.9f);
                        }
                        if(axial<-.15f)close=-1.1f;
                        want=v+Vector3.ClampMagnitude(cross*1.35f,5)+axis*close+trim;
                    }
                }else{
                    var delta=Vector3.ClampMagnitude(err*.16f,Mathf.Min(125,8+Mathf.Sqrt(err.magnitude*4)));
                    want=v+delta;
                    if(range>1400&&behind<100)want=Vector3.ClampMagnitude(dif.normalized*205+v*.35f,280);
                    want.y=Mathf.Clamp(want.y,-45,45);
                }
                bool closeFormation=range<360&&behind>15;
                float matchBank=0;
                var centripetal=Vector3.zero;
                if(closeFormation&&station!=null&&station.Active){
                    // A station aft of the tanker has a different velocity
                    // in a turn. Match it even before the probe is seated.
                    var omega=Vector3.up*d.rb.angularVelocity.y;
                    want+=Vector3.Cross(omega,-dif);
                    centripetal=Vector3.Cross(omega,v);
                    matchBank=-Mathf.Asin(Mathf.Clamp(d.transform.right.y,-1,1))*Mathf.Rad2Deg;
                }
                wing.Aim(a,want,closeFormation,matchBank:matchBank,feedForward:centripetal);
                return true;
            }
        }
        sealed class Guide
        {
            float power=.45f;
            Vector3 compensation,previous;
            bool valid;
            readonly HashSet<Rigidbody> bodies=new HashSet<Rigidbody>();
            public void Reset(){power=.45f;valid=false;compensation=Vector3.zero;}
            public void Aim(Aircraft a,Vector3 want,bool close,float bank=55,float matchBank=0,Vector3 feedForward=default){
                var v=a.rb.linearVelocity;
                var speed=v.magnitude;
                var error=want-v;
                float dv=want.magnitude-speed;
                var direction=want.normalized;
                if(close){
                    bank=Mathf.Clamp(Mathf.Abs(matchBank)*1.14f,3,19);
                    // Lead along the banked wing plane so the turn cue
                    // doesn't become an unintended pitch-up command.
                    direction=Quaternion.AngleAxis(matchBank*.18f,a.transform.up)*direction;
                }
                var goal=a.transform.GlobalPosition()+direction*2500;
                a.autopilot.AutoAim(goal,true,close,false,.65f,bank,false,300,Vector3.zero);
                float dt=Time.fixedDeltaTime;
                power=Mathf.Clamp(power+Mathf.Clamp(dv,-10,10)*dt*.012f,.02f,1);
                var input=a.GetInputs();
                input.throttle=Mathf.Clamp01(power+dv*.085f);
                input.brake=Mathf.Clamp01((-dv-3)*.09f);
                // Limited formation assist. Oppose measured acceleration disturbances;
                // never move a transform, overwrite velocity or skip the latch test.
                if(close&&valid&&Vector3.Dot(v.normalized,direction)>.97f){
                    var accel=(v-previous)/dt;
                    var desired=Vector3.ClampMagnitude(error*3.6f+feedForward,5);
                    compensation=Vector3.ClampMagnitude(compensation+(desired-accel)*Mathf.Clamp01(dt*16),6);
                    bodies.Clear();
                    bodies.Add(a.rb);
                    foreach(var part in a.GetAllParts())if(part&&part.rb&&!part.IsDetached())bodies.Add(part.rb);
                    foreach(var rb in bodies)if(!rb.isKinematic)rb.AddForce(compensation,ForceMode.Acceleration);
                    power=Mathf.Clamp(power+dt*.04f*Vector3.Dot(compensation,direction),.02f,1);
                }else compensation=Vector3.zero;
                previous=v;valid=true;
            }
        }
    }
}
