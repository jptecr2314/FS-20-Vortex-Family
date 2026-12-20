using UnityEngine;

namespace Vortex.Buddy
{
    // Independent starboard equipment. The stock gun and its doors are untouched.
    public sealed class BuddyReceiver : MonoBehaviour
    {
        Aircraft craft;
        Transform tube, seat, tip, collar;
        readonly Transform[] sliding=new Transform[5];
        BuddyPortWell well;
        Vector3 basePoint,normal;
        float travel,appliedRcs;
        public float Extension {get;private set;}
        public float Door {get;private set;}
        public bool Requested {get;set;}
        public Vector3 Tip=>tip.TransformPoint(Vector3.forward*.402f);
        public Vector3 ProbeAxis=>tip.forward;
        public Vector3 Base=>tube.position;
        bool failed;
        void Damaged(UnitPart.OnApplyDamage hit){
            if(!BuddyOps.Authority||(!hit.detached&&hit.hitPoints>0))return;
            failed=true;Requested=false;
        }
        public bool Ready=>!failed && craft && !craft.disabled && craft.cockpit && !craft.cockpit.IsDetached() &&
            well!=null && isActiveAndEnabled;

        public static BuddyReceiver Find(Aircraft plane){
            if(!plane || !plane.definition || !BuddyPlugin.Family.Contains(plane.definition.jsonKey) ||
               !plane.cockpit || plane.disabled || plane.cockpit.IsDetached() ||
               !BuddyOps.ActiveWorld)return null;
            var cockpit=plane.cockpit.transform;
            var probe=cockpit.GetComponent<BuddyReceiver>();
            if(!probe){
                probe=cockpit.gameObject.AddComponent<BuddyReceiver>();
                probe.Fit(plane);
            }
            return probe.Ready?probe:null;
        }
        void Fit(Aircraft owner){
            craft=owner;
            craft.cockpit.onApplyDamage+=Damaged;
            string id=owner.definition.jsonKey;
            bool tandem=id=="JP_FS20_E" || id=="JP_FS20_EX" || id=="JP_EF20_G";
            well=BuddyPortWell.Build(transform,tandem);
            if(well==null){enabled=false;return;}
            normal=new Vector3(.84f,.50f,.26f).normalized;
            basePoint=well.Origin+new Vector3(.609f,-.008f,5.699f);
            seat=BuddyVisual.Seat(transform);
            collar=seat.Find("Hydraulic collar");
            tube=BuddyVisual.Probe(transform);
            tip=tube;
            for(int i=0;i<sliding.Length;i++){
                tip=tip.Find("Stage "+(i+1));
                sliding[i]=tip;
            }
            Pose(0);
        }
        void Pose(float t){
            Door=Mathf.SmoothStep(0,1,t/.21f);
            var swing=Mathf.SmoothStep(0,1,(t-.21f)/.21f);
            Extension=Mathf.Clamp01((t-.42f)/.58f);
            well.Pose(Door);
            bool visible=Door>0;
            if(seat.gameObject.activeSelf!=visible)seat.gameObject.SetActive(visible);
            if(tube.gameObject.activeSelf!=visible)tube.gameObject.SetActive(visible);
            // The short nested barrel turns clear of the lip before telescoping.
            seat.localRotation=Quaternion.LookRotation(normal);
            seat.localPosition=basePoint-normal*.092f;
            tube.localPosition=basePoint+normal*Mathf.Lerp(-.074f,.042f,swing);
            tube.localRotation=Quaternion.Slerp(Quaternion.Euler(-2,-12,0),Quaternion.Euler(-14,23,0),swing);
            collar.localScale=new Vector3(1,1,Mathf.Lerp(1f,4.4f,swing));
            for(int i=0;i<sliding.Length;i++)
                sliding[i].localPosition=Vector3.forward*(.006f+.312f*Mathf.SmoothStep(0,1,(Extension-i*.085f)/.66f));
            // Gameplay increment only. Do not overwrite loadout or damage changes.
            SetSignature(.00016f*Door+.00034f*Extension);
        }
        void SetSignature(float amount){
            if(craft && appliedRcs!=amount)craft.ModifyRCS(amount-appliedRcs);
            appliedRcs=amount;
        }
        internal float Travel=>travel;
        internal void RestoreTravel(float position){
            if(BuddyOps.Authority||!Ready||!(position>=0&&position<=1))return;
            if(position==travel)return;
            // New observers resume at the host's mechanical phase. Between
            // reports use the same continuous animation as the local aircraft.
            if(position==1||position==0||Mathf.Abs(position-travel)>.075f){
                travel=position;Pose(travel);
            }
        }
        void Update(){
            if(well==null || (!Requested && travel==0))return;
            bool deploy=Requested && Ready && !craft.gearDeployed;
            float next=Mathf.MoveTowards(travel,deploy?1:0,Time.deltaTime/2.2f);
            if(next!=travel){travel=next;Pose(travel);}
        }
        void OnDisable(){
            Requested=false;travel=Door=Extension=0;
            SetSignature(0);
            if(tube)tube.gameObject.SetActive(false);
            if(seat)seat.gameObject.SetActive(false);
            well?.Pose(0);
        }
        void OnDestroy(){if(craft&&craft.cockpit)craft.cockpit.onApplyDamage-=Damaged;well?.Release();}
    }
}
