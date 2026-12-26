using UnityEngine;
using HarmonyLib;

namespace Vortex.Buddy
{
    [DefaultExecutionOrder(9500)]
    public sealed class BuddyHose : MonoBehaviour
    {
        public const float Rate=12f, Reserve=.35f;
        public float PaidOut {get;private set;}
        public float Delivered {get;private set;}
        public Aircraft Receiver {get;private set;}
        public bool Flowing {get;private set;}
        public Vector3 Coupler=>basket.position;
        public Vector3 ProbeTip=>probe?probe.Tip:Vector3.zero;
        public bool Commanded {get;private set;}
        Aircraft donor;
        BuddyStore store;
        Transform basket; BuddyReceiver probe;
        Renderer band;
        BuddyTube line;
        readonly BuddyCable cable=new BuddyCable();
        Transform socket,canopy;
        readonly Transform[] ribs=new Transform[20];
        readonly Vector3[] spokes=new Vector3[20];
        float spread=-1;
        void Spread(float radius){
            if(radius==spread)return;
            spread=radius;
            // The skirt folds, while the hub and the ribs retain their size.
            float r=.501f*radius-.093f;
            float axial=Mathf.Sqrt(.651f*.651f+.408f*.408f-r*r);
            canopy.localScale=new Vector3(radius,radius,axial/.651f);
            for(int i=0;i<ribs.Length;i++)
                ribs[i].localRotation=Quaternion.LookRotation(spokes[i]*r-Vector3.forward*axial,spokes[i]);
        }
        bool entered,behind;
        Vector3 contactLoad;
        float takeUp, retry, insertion;
        internal bool Latched => connected;
        // Integrate a smooth valve opening after seating. A short frame must
        // never look like an empty donor just because the valve is still shut.
        static float ValveSeconds(float t){
            const float ramp=.4f;
            t=Mathf.Max(0,t-.1f);
            if(t>=ramp)return t-.5f*ramp;
            float u=t/ramp;
            return ramp*u*u*u*(1f-.5f*u);
        }
        static float ValveStep(float elapsed,float dt) =>
            elapsed>=.5f ? dt : ValveSeconds(elapsed+dt)-ValveSeconds(elapsed);
        public float HoseLength=>cable.Length;
        public float PathLength=>cable.Path;
        public float DragN=>cable.Pull;
        public bool InBasket=>entered;
        public float ApproachDepth,Lateral,Closing,AimCos;
        public Vector3 BasketAxis=>basket.forward;
        // One frame of reference for the HUD and tactical display. Match the
        // contact test's velocity reference at the outlet, including rotation.
        internal Vector2 MeasureTip(Aircraft r, Vector3 tip, out float gap, out float closing, out bool fast){
            var axis=BasketAxis;
            var right=Vector3.Cross(donor.transform.up,axis).normalized;
            var up=Vector3.Cross(axis,right);
            var delta=tip-Coupler;
            if(!BuddyOps.Authority&&replica.partner!=0&&replica.partner==r.NetId&&replica.hasTip)
                delta=donor.transform.TransformDirection(replica.tip);
            gap=-Vector3.Dot(delta,axis);
            var relative=r.rb.GetPointVelocity(tip)-donor.rb.GetPointVelocity(store.Outlet.position);
            closing=Vector3.Dot(relative,axis);
            fast=relative.sqrMagnitude>=9f;
            return new Vector2(Vector3.Dot(delta,right),Vector3.Dot(delta,up));
        }
        public Vector3 HoseNode(int index)=>store.Outlet.position+cable.P[index];
        const int N=BuddyCable.N;
        float last=-10,previousToggle=-10,nextSearch,settle;
        static readonly System.Collections.Generic.HashSet<Aircraft> Busy=new System.Collections.Generic.HashSet<Aircraft>();
        bool connected;
        internal Aircraft Donor=>donor;
        internal Aircraft Cleared;
        internal bool Offering;
        internal void Trail(bool active){
            if(!active)Disconnect();
            if(active && !Commanded)Delivered=0;
            Commanded=active;
        }
        static readonly AccessTools.FieldRef<FuelTank,UnitPart> Part=AccessTools.FieldRefAccess<FuelTank,UnitPart>("part");
        static readonly AccessTools.FieldRef<FuelTank,float> Leak=AccessTools.FieldRefAccess<FuelTank,float>("leakRate");
        internal void Init(Aircraft plane,BuddyStore model){
            donor=plane;store=model;BuddyOps.Track(this);
            basket=BuddyVisual.Basket(transform);
            band=basket.Find("Universal joint/Contact ring").GetComponent<Renderer>();
            line=new BuddyTube(transform);
            socket=basket.Find("Universal joint");
            canopy=basket.Find("Canopy");
            int i=0;
            foreach(Transform child in basket)if(child.name=="Rib"){
                ribs[i]=child;spokes[i++]=Vector3.ProjectOnPlane(child.localPosition,Vector3.forward).normalized;
            }
        }
        void Tell(string message){
            if(AircraftActionsReport.i && (GameManager.IsLocalAircraft(donor) || (Receiver && GameManager.IsLocalAircraft(Receiver))))
                AircraftActionsReport.i.ReportText("BUDDY / "+message,2f);
        }
        static bool Airborne(Aircraft a)=>a && !a.disabled && a.rb && (a.LocalSim||BuddyOps.Online) && !a.gearDeployed &&
            a.radarAlt>30 && a.rb.linearVelocity.sqrMagnitude>55*55 && !a.IsLanded();
        public void Toggle(){
            float now=Time.time;
            bool repeat=now-last<.58f;last=now;
            if(repeat || now-previousToggle<.9f)return;
            previousToggle=now;
            if(!Commanded && !Airborne(donor)){ Tell("AIRBORNE / GEAR UP");return;}
            BuddyOps.ToggleStore(this);
        }
        static bool Valid(FuelTank t)=>t && t.FuelCapacity>0 && Part(t) && Part(t).rb && !Part(t).IsDetached();
        static float Available(Aircraft a){
            float fuel=0,capacity=0;
            foreach(var t in a.GetFuelTanks())if(Valid(t)){
                fuel+=t.fuelMass;capacity+=t.FuelCapacity;
            }
            return Mathf.Max(0,fuel-capacity*Reserve);
        }
        static float Transfer(Aircraft from, Aircraft to, float request){
            float amount=Mathf.Min(request,Available(from));
            if(BuddyOps.Online){
                amount=BuddyOps.Limit(from,amount,true,Capacity(from));
                amount=BuddyOps.Limit(to,amount,false,Capacity(to));
            }
            if(amount<=0f)return 0;
            float sent=Credit(to,amount);
            if(sent>0){
                Debit(from,sent);
                BuddyOps.Account(from,-sent);BuddyOps.Account(to,sent);
            }
            return sent;
        }
        static float Capacity(Aircraft a){
            float total=0;
            foreach(var t in a.GetFuelTanks())if(Valid(t))total+=t.FuelCapacity;
            return total;
        }
        internal static void SyncReplica(Aircraft a,float diff){
            if(a.LocalSim)return;
            if(diff>0)Credit(a,diff);else Debit(a,-diff);
        }
        internal static void ApplyDelta(Aircraft a,float value){
            if(value>0)Credit(a,value);
            if(value<0)Debit(a,Mathf.Min(-value,Available(a)));
        }
        static float Credit(Aircraft to,float amount){
            float room=0;
            foreach(var t in to.GetFuelTanks())
                if(Valid(t)&& Leak(t)<=0)room+=Mathf.Max(0,t.FuelCapacity-t.fuelMass);
            if(room<.001f)return 0;
            float fraction=Mathf.Min(1,amount/room);
            float sent=0;
            foreach(var t in to.GetFuelTanks()){
                if(!Valid(t)|| Leak(t)>0 || t.fuelMass>=t.FuelCapacity)continue;
                float before=t.fuelMass;
                float take=Mathf.Min((t.FuelCapacity-before)*fraction,amount-sent);
                if(take<=0)continue;
                if(t.Refuel(Mathf.Clamp01((before+take)/t.FuelCapacity)))sent+=t.fuelMass-before;
                if(sent>=amount)break;
            }
            return sent;
        }
        static void Debit(Aircraft from,float sent){
            float total=0;
            foreach(var t in from.GetFuelTanks())if(Valid(t))total+=t.fuelMass;
            foreach(var t in from.GetFuelTanks())if(Valid(t)&&t.fuelMass>0)t.UseFuel(sent*(t.fuelMass/total));
        }
        bool Eligible(Aircraft a){
            if(a==donor || !Airborne(a) || !a.NetworkHQ || a.NetworkHQ!=donor.NetworkHQ)return false;
            var offset=donor.transform.InverseTransformPoint(a.transform.position+BuddyOps.TimeAlignment(donor,a));
            return offset.z< -9f && offset.z> -65f && Mathf.Abs(offset.x)<15 && Mathf.Abs(offset.y)<12 &&
              Vector3.Dot(a.transform.forward,donor.transform.forward)>.93f &&
              (a.rb.linearVelocity-donor.rb.linearVelocity).sqrMagnitude<225;
        }
        void Select(Aircraft a){
            probe=BuddyReceiver.Find(a);
            if(!probe)return;
            Busy.Add(a);Receiver=a;probe.Requested=true;
        }
        void Disconnect(){
            if(probe)probe.Requested=false;
            if(!ReferenceEquals(Receiver,null))Busy.Remove(Receiver);
            tracking=false;outOfSync=0;Receiver=null;probe=null;connected=Flowing=entered=behind=false;settle=insertion=0;
            contactLoad=Vector3.zero;
            if(band)band.sharedMaterial=BuddyVisual.Lamp(false);
        }
        internal void Stop(){
            Offering=false;Cleared=null;Disconnect();Commanded=false;PaidOut=0;
            line?.Hide();cable.Reset();
            if(basket)basket.gameObject.SetActive(false);
            enabled=false;
        }
        void OnEnable(){if(donor)BuddyOps.Track(this);}
        void OnDisable(){
            Offering=false;Cleared=null;Disconnect();Commanded=false;PaidOut=takeUp=0;
            line?.Hide();cable.Reset();
            if(basket)basket.gameObject.SetActive(false);
        }
        void OnDestroy()=>line?.Release();
        void FixedUpdate(){
            if(PaidOut>0 && Airborne(donor) && store && store.Outlet && BuddyOps.ActiveWorld)
                {
                if(donor.LocalSim)donor.rb.AddForceAtPosition(cable.Reaction,store.Outlet.position,ForceMode.Force);
                // The rotating latch transmits a small residual load after basket
                // drag and line tension cancel. No hard constraints on either body.
                if(connected && probe && probe.Ready && Airborne(Receiver) && Receiver.LocalSim)
                    Receiver.rb.AddForceAtPosition(contactLoad,probe.Tip,ForceMode.Force);
            }
        }
        void Breakaway(){
            Tell("DISCONNECT");Disconnect();retry=Time.time+1.2f;
        }
        // Mirage samples two moving bodies at different times. Track relative
        // travel between samples. Do not filter single-player or a real breakaway.
        internal Vector3 GuidanceTip=>tracking&&store&&store.Outlet?store.Outlet.position+tracked:ProbeTip;
        Vector3 tracked;
        bool tracking;
        float outOfSync;
        Vector3 TipRelative(Vector3 origin,Vector3 velocity,float dt){
            var measured=ProbeTip-origin+BuddyOps.TimeAlignment(donor,Receiver);
            if(!BuddyOps.Online||(Receiver.LocalSim&&donor.LocalSim))return measured;
            var relative=Receiver.rb.GetPointVelocity(ProbeTip)-velocity;
            var estimate=tracked+relative*dt;
            var residual=measured-estimate;
            if(!tracking||relative.sqrMagnitude>25)tracked=measured;
            else if(connected){
                // At 160 m/s a single interpolation tick can move the remote
                // transform by metres without any change in closing velocity.
                // Integrate actual motion at full rate. Only damp longitudinal
                // clock corrections, never a pull-out, lateral miss or hard jump.
                var axis=velocity.normalized;
                float offset=Vector3.Dot(residual,axis);
                var cross=residual-axis*offset;
                outOfSync=Mathf.Abs(offset)>3f?outOfSync+dt:0;
                if(cross.sqrMagnitude>9f||Mathf.Abs(offset)>6f||outOfSync>.25f)tracked=measured;
                else tracked=estimate+cross*(1-Mathf.Exp(-dt*3f))+
                     axis*Mathf.Clamp(offset*(1-Mathf.Exp(-dt*.32f)),-.10f*dt,.10f*dt);
            }
            else if(residual.sqrMagnitude>9f)tracked=measured;
            else tracked=Vector3.Lerp(estimate,measured,1-Mathf.Exp(-dt*3f));
            tracking=true;
            return tracked;
        }
        BuddyFrame replica;
        internal void Capture(ref BuddyFrame f){
            f.bits|=(byte)((Offering?4:0)|(Commanded?8:0)|(Cleared?16:0)|(Flowing?32:0)|(entered?64:0)|(connected?128:0));
            f.delivered=Delivered;f.paid=PaidOut;
            if(PaidOut<=0)return;
            var t=donor.transform;
            f.end=t.InverseTransformDirection(Coupler-store.Outlet.position);
            f.axis=t.InverseTransformDirection(BasketAxis);
            f.mid=t.InverseTransformDirection(cable.P[N/2]);
            var mate=BuddyOps.Client(donor);
            var port=mate&&mate.cockpit?mate.cockpit.GetComponent<BuddyReceiver>():null;
            if(port&&port.Ready&&port.Extension>.999f){
                f.hasTip=true;
                var location=tracking&&mate==Receiver?store.Outlet.position+tracked:port.Tip;
                f.tip=t.InverseTransformDirection(location-Coupler);
            }
            f.contact=contactLoad;f.reaction=cable.Reaction;
        }
        internal void Replicate(BuddyFrame f,Aircraft partner){
            replica=f;
            Offering=(f.bits&4)!=0;Commanded=(f.bits&8)!=0;Cleared=(f.bits&16)!=0?partner:null;
            entered=(f.bits&64)!=0;connected=(f.bits&128)!=0&&partner;
            Receiver=partner;
            probe=partner&&partner.cockpit?partner.cockpit.GetComponent<BuddyReceiver>():null;
            Flowing=(f.bits&32)!=0&&partner;PaidOut=f.paid;Delivered=f.delivered;
            cable.Reaction=f.reaction;contactLoad=f.contact;
            band.sharedMaterial=BuddyVisual.Lamp((f.bits&32)!=0);
            if(PaidOut<=0){line.Hide();basket.gameObject.SetActive(false);}
        }
        void DrawReplica(){
            if(PaidOut<=0||replica.axis.sqrMagnitude<.5f)return;
            var t=donor.transform;
            var origin=store.Outlet.position;
            if(!basket.gameObject.activeSelf)basket.gameObject.SetActive(true);
            Spread(Mathf.Lerp(.265f,1,Mathf.SmoothStep(0,1,(PaidOut-.012f)*5)));
            var axis=t.TransformDirection(replica.axis);
            var seat=origin+t.TransformDirection(replica.end);
            // Remote cockpits interpolate on their own clocks. Never stretch
            // the displayed cable to a replica many frames behind the tanker.
            basket.position=connected&&probe&&probe.Extension>=.999f&&(probe.Tip-seat).sqrMagnitude<.36f?probe.Tip:seat;
            basket.rotation=Quaternion.LookRotation(axis,t.up);
            socket.rotation=connected&&probe?Quaternion.LookRotation(probe.ProbeAxis,basket.up):basket.rotation;
            var end=basket.position-origin+axis*BuddyCable.Head;
            var curve=t.TransformDirection(replica.mid)-end*.5f;
            for(int i=0;i<=N;i++){
                float u=i/(float)N;
                cable.P[i]=end*u+curve*(4*u*(1-u));
            }
            line.Draw(origin,cable.P,t.up);
        }
        void LateUpdate(){
            if(!donor || donor.disabled || !store || !store.Outlet || !store.Reservoir ||
               !BuddyOps.ActiveWorld||!Valid(store.Reservoir)){Stop();return;}
            if(!BuddyOps.Authority){DrawReplica();return;}
            if(store.Damaged){Stop();return;}
            if(!Commanded && PaidOut==0)return;
            if(!Airborne(donor)|| Available(donor)<.01f){
                if(Commanded)Tell("AUTO RETRACT / CHECK GEAR AND FUEL");
                Offering=false;Commanded=false;
            }
            float dt=Mathf.Min(Time.deltaTime,.1f);
            if(dt<=0)return;
            float old=PaidOut;
            PaidOut=Mathf.MoveTowards(PaidOut,Commanded?1:0,dt/4);
            if(PaidOut==0){
                Disconnect();line.Hide();basket.gameObject.SetActive(false);
                cable.Reset();takeUp=0;return;
            }
            if(!basket.gameObject.activeSelf)basket.gameObject.SetActive(true);
            if(PaidOut==1 && old<1)Tell("READY");
            var origin=store.Outlet.position;
            var axis=donor.transform;
            var velocity=donor.rb.GetPointVelocity(origin);
            var wind=donor.GetWindVelocity();
            var airflow=velocity-wind;
            var forward=cable.Length>0?cable.Forward:axis.forward;
            var drop=Vector3.ProjectOnPlane(-axis.up,airflow.normalized);
            // Downwash follows the lifting plane. No clock-driven basket motion.
            var wake=drop*Mathf.Min(8,770/Mathf.Max(airflow.magnitude,60));
            var end=origin+cable.P[N]-forward*BuddyCable.Head;
            if(!Receiver && (connected || probe))Disconnect();
            if(Receiver && (!Eligible(Receiver)||PaidOut<1||!probe||!probe.Ready))Disconnect();
            if(Commanded && !Receiver && PaidOut==1 && Time.time>=nextSearch && Time.time>=retry){
                nextSearch=Time.time+.20f;
                Aircraft best=null;float near=float.MaxValue;
                foreach(var a in UnitRegistry.allAircraft){
                    if(Busy.Contains(a) || Cleared!=a || !Eligible(a) || !BuddyReceiver.Find(a) || a.GetFuelLevel()>=.99999f)continue;
                    float d=(a.transform.position-end).sqrMagnitude;
                    if(d<near){best=a;near=d;}
                }
                if(best)Select(best);
            }
            Vector3 bow=Vector3.zero,target=Vector3.zero;
            if(Receiver && probe){
                var tip=origin+TipRelative(origin,velocity,dt);
                var delta=tip-end;
                float depth=Vector3.Dot(delta,forward);
                float radial=(delta-forward*depth).magnitude;
                var speed=(Receiver.rb.GetPointVelocity(ProbeTip)-velocity).magnitude;
                bool aligned=Vector3.Dot(probe.ProbeAxis,forward)>.73f;
                ApproachDepth=depth;Lateral=radial;Closing=speed;AimCos=Vector3.Dot(probe.ProbeAxis,forward);
                target=tip-origin+forward*BuddyCable.Head;
                if(!connected){
                    // Approximate deflection by the approaching nose, using the actual
                    // receiver frame rather than the gun position or the camera.
                    var offset=end-(probe.Base+(tip-ProbeTip)-Receiver.transform.right*.6f);
                    var sideways=Vector3.ProjectOnPlane(offset,airflow.normalized);
                    bow=sideways.normalized*(Mathf.Clamp01(1-offset.magnitude/6)*Mathf.Min(3,airflow.magnitude*.016f));
                    bool ready=probe.Extension>=1 && aligned && speed<3;
                    if(!ready || depth<-.85f || depth>.16f || radial>.44f)entered=false;
                    if(!ready || depth>.16f)behind=false;
                    if(ready && depth<-.56f)behind=true;
                    if(behind && ready && depth>=-.78f && depth<=-.21f && radial<.38f)entered=true;
                    // The basket narrows from its rim toward the latch. A tip that
                    // missed the opening cannot attach from the side or the front.
                    if(entered && radial>.115f+.55f*Mathf.Clamp(-depth,0,.56f))entered=false;
                    bool seated=entered && radial<.065f && depth>=-.075f && depth<=.115f;
                    settle=seated?settle+dt:0;
                    if(settle>=.08f){
                        connected=true;Tell("CONTACT");
                    }
                }
                if(connected && (probe.Extension<1 || !aligned || speed>5 ||
                   target.magnitude>BuddyCable.Reach+.32f || target.magnitude<15.8f ||
                   Vector3.Dot(target.normalized,-airflow.normalized)<.88f ||
                   delta.magnitude>Mathf.Max(.38f,dt*6f+.12f)))Breakaway();
            }
            // Tension take-up is speed-limited. Pulling out faster than the
            // drum can pay out releases the lock before the line can stretch.
            float desired=connected?Mathf.Clamp(BuddyCable.Reach-target.magnitude-.014f,-.34f,4):0;
            takeUp=Mathf.MoveTowards(takeUp,desired,dt*(desired>takeUp?3.4f:4.5f));
            float length=PaidOut*(BuddyCable.Reach-takeUp);
            if(connected && (target.magnitude>length+.095f || length-target.magnitude>1.1f))Breakaway();
            float blend=connected?Mathf.SmoothStep(0,1,(insertion+dt)/.10f):0;
            if(connected)target=Vector3.Lerp(cable.P[N],target,blend);
            bool guide=entered && !connected;
            if(guide){
                var correction=Vector3.ProjectOnPlane(target-cable.P[N],forward);
                target=cable.P[N]+correction;
            }
            cable.Advance(dt,length,velocity,wind,donor.airDensity,wake,bow,target,guide,connected);
            if(connected){
                var tangent=(cable.P[N-1]-cable.P[N]).normalized;
                var residual=blend*cable.Pull*(tangent-airflow.normalized);
                contactLoad=Vector3.Lerp(contactLoad,Vector3.ClampMagnitude(residual,320f),1-Mathf.Exp(-dt*7));
                float interval=ValveStep(insertion,dt);
                insertion=Mathf.Min(.5f,insertion+dt);
                // Skip sub-resolution requests during the initial ramp.
                if(Rate*interval>=.002f){
                    float moved=Transfer(donor,Receiver,Rate*interval);
                    if(moved<=0){
                        Tell("TRANSFER COMPLETE");Disconnect();Commanded=false;
                    }else{
                        Delivered+=moved;
                        if(!Flowing)band.sharedMaterial=BuddyVisual.Lamp(true);
                        Flowing=true;
                    }
                }
            }
            forward=cable.Forward;
            Spread(Mathf.Lerp(.265f,1,Mathf.SmoothStep(0,1,(PaidOut-.012f)*5)));
            var joint=origin+cable.P[N];
            basket.position=joint-forward*BuddyCable.Head;
            if(connected && blend>=1)basket.position=tracking?origin+tracked:ProbeTip;
            if(connected)cable.P[N]=(basket.position-origin)+forward*BuddyCable.Head;
            basket.rotation=Quaternion.LookRotation(forward,axis.up);

            var aim=(connected||guide)?probe.ProbeAxis:forward;
            socket.rotation=Quaternion.RotateTowards(socket.rotation,Quaternion.LookRotation(aim,basket.up),dt*210);
            line.Draw(origin,cable.P,axis.up);
        }
    }
}
