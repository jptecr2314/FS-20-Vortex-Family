using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Vortex.Buddy;
using Object = UnityEngine.Object;

namespace JpT.NuclearOption.VortexConventional
{
    // Entirely in-game. The template stays in the game's catalog. No missile is launched.
    internal sealed class AnBay : MonoBehaviour
    {
        internal const string Key="JP_FQ20_AN", Payload="JP_FQ20_AN_250KT";
        internal const int Hash=0x6A20F702;
        internal const float Delay=5f;
        static GameObject effect, tacticalEffect, exitEffect;
        const string StrategicLabel="500 Kt Ogive";
        static float exitYield;
        bool terminal;
        Coroutine sequence;
        Aircraft plane;
        internal AnStore store;
        bool committed;
        float deadline;

        internal const string Tactical="JP_FQ20_AN_GPO10N";
        // The mission editor has no active escalation ladder. Keep both definitions
        // registered with fixed indices even when the current mission hides the aircraft.
        internal static int Level => GameManager.gameState==GameState.Editor || !MissionManager.i ? -1 :
            !MissionManager.AllowTactical() ? 0 : MissionManager.AllowStrategic() ? 2 : 1;
        internal static bool Available(AircraftDefinition def)=>!def || def.jsonKey!=Key || Level>0;

        // This filter can only remove a native permission. Both availability lists
        // and host-side loadout validation use the same stock and rank checks.
        static void LimitStore(WeaponMount __0,ref bool __result){
            if(!__result || !__0 || (__0.jsonKey!=Tactical && __0.jsonKey!=Payload))return;
            int level=Level;
            if(level>=0)__result=level==(__0.jsonKey==Tactical?1:2);
        }
        static void MatchSelection(ref WeaponMount __0,List<WeaponMount> ___getCache){
            if(!__0 || (__0.jsonKey!=Payload && __0.jsonKey!=Tactical) || Level<0)return;
            var key=Level==1?Tactical:Payload;
            __0=___getCache?.FirstOrDefault(x=>x && x.jsonKey==key);
        }

        static WeaponMount MakeStore(WeaponMount donor,Transform holder,Transform body,HardpointSet bay,bool pair)
        {
            string key=pair ? Payload : Tactical;
            var mount=Object.Instantiate(donor);
            mount.name=mount.jsonKey=key;
            mount.mountName=pair ? StrategicLabel : "10kt Ogive";
            mount.description=pair ? "Two GPO-N stores, 250 kt each. Both activate together for 500 kt. Fire starts a five-second countdown." :
                "GPO-10N. Single 10 kt tactical payload integrated into the FQ-20AN. Fire starts a five-second countdown.";
            mount.info=Object.Instantiate(donor.info);
            var info=mount.info;
            info.name=key;
            info.weaponName=pair ? StrategicLabel : "GPO-10N (10 kt)";
            info.shortName=pair ? "500KT" : "10KT";
            info.description=mount.description;
            info.fireInterval=.5f;
            info.useWeaponDoors=info.missile=info.bomb=info.glideBomb=info.hideInDisplay=info.laserGuided=false;
            info.targetRequirements=default;
            info.effectiveness=default;
            info.boresight=true;
            info.weaponPrefab=null;
            mount.ammo=pair?2:1;
            mount.missileBay=mount.colorable=mount.sortWeapons=false;
            mount.GearSafety=mount.GroundSafety=true;
            mount.emptyMass=mount.mass=donor.info.massPerRound*mount.ammo;
            mount.emptyCost=0;
            mount.drag=mount.emptyDrag=mount.RCS=mount.emptyRCS=0;
            var template=new GameObject(key);
            template.transform.SetParent(holder,false);
            var weapon=template.AddComponent<AnStore>();
            weapon.info=info;weapon.ammo=mount.ammo;weapon.Rearmable=false;
            mount.prefab=template;
            // Reference the game's visual only. No launchers, colliders, audio or
            // projectile scripts in the sealed bay. Keep the two original rail poses.
            var mesh=donor.prefab.GetComponentsInChildren<MeshFilter>(true).Single(x=>x.name=="bomb");
            var skin=mesh.GetComponent<MeshRenderer>();
            var rails=bay.hardpoints;
            if(rails.Count!=2 || !mesh.sharedMesh || !skin)throw new InvalidOperationException("Unexpected AN store geometry");
            for(int i=0;i<mount.ammo;i++){
                var visual=new GameObject(pair ? (i==0?"GPO-N L":"GPO-N R") : "GPO-10N");
                var t=visual.transform;
                t.SetParent(template.transform,false);
                var rail=rails[i].transform;
                var offset=donor.prefab.transform.InverseTransformPoint(mesh.transform.position);
                var rotation=Quaternion.Inverse(donor.prefab.transform.rotation)*mesh.transform.rotation;
                var p=body.InverseTransformPoint(rail.TransformPoint(offset));
                if(!pair)p.x=0;
                t.localPosition=p;
                t.localRotation=pair ? Quaternion.Inverse(body.rotation)*rail.rotation*rotation : rotation;
                t.localScale=mesh.transform.localScale;
                t.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh.sharedMesh;
                t.gameObject.AddComponent<MeshRenderer>().sharedMaterials=skin.sharedMaterials;
                t.gameObject.layer=mesh.gameObject.layer;
            }
            return mount;
        }

        internal static void Configure(Encyclopedia book, AircraftDefinition def, Aircraft ac, Transform holder)
        {
            var sets=ac.weaponManager.hardpointSets;
            if(sets[1].name!="Weapon Bays (inner)" || sets[2].name!="Weapon Bays (outer)")
                throw new InvalidOperationException("Unexpected FQ bay layout");
            var donor=Encyclopedia.WeaponLookup["nuclearBomb1_strategic_internal"];
            if(!donor.info.nuclear || !donor.info.strategic || donor.ammo!=1)throw new InvalidOperationException("Unexpected strategic store");
            var native=donor.info.weaponPrefab.GetComponent<Missile>();
            effect=Traverse.Create(native).Field("warhead").Field("airEffect").GetValue<GameObject>();
            if(!effect || !effect.GetComponentInChildren<Shockwave>(true))
                throw new InvalidOperationException("Missing native shockwave on "+donor.jsonKey);

            tacticalEffect=AnBurstVisual.TacticalTemplate(effect);
            var conventional=book.weaponMounts.Where(w=>w && w.info && !w.info.nuclear && w.info.bomb && w.info.blastDamage>0 &&
                w.info.weaponPrefab && w.info.weaponPrefab.GetComponent<Missile>())
                .OrderBy(w=>Math.Abs(w.info.blastDamage-100f)).ThenBy(w=>w.jsonKey,StringComparer.Ordinal).First();
            exitEffect=Traverse.Create(conventional.info.weaponPrefab.GetComponent<Missile>()).Field("warhead").Field("airEffect").GetValue<GameObject>();
            exitYield=conventional.info.blastDamage;
            if(!exitEffect || exitEffect.GetComponentInChildren<Shockwave>(true))
                throw new InvalidOperationException("Invalid conventional effect "+conventional.jsonKey);
            var small=Encyclopedia.WeaponLookup["nuclearBomb1_internal"];
            if(!small.info.nuclear || small.info.strategic || small.ammo!=1)throw new InvalidOperationException("Unexpected tactical donor");
            var tactical=MakeStore(small,holder,ac.transform,sets[1],false);
            var mount=MakeStore(donor,holder,ac.transform,sets[1],true);
            // Preserve station zero and the ordering of the external groups.
            var bay=sets[1];
            var point=bay.hardpoints[0];
            var opposite=bay.hardpoints.Last().part;
            var anchor=new GameObject("FQ-20AN sealed bay").transform;
            anchor.SetParent(point.part.transform,false);
            anchor.SetPositionAndRotation(ac.transform.position,ac.transform.rotation);
            anchor.gameObject.AddComponent<global::Fs20EFullBayStation>().Bind(opposite);
            point.transform=anchor;
            point.bayDoors=Array.Empty<BayDoor>();
            bay.hardpoints=new List<Hardpoint>{point};
            bay.name="Strategic bay";
            bay.weaponOptions=new List<WeaponMount>{null,tactical,mount};
            bay.precludingHardpointSets=new List<byte>();
            bay.SymmetryWithPrev=false;
            ac.weaponManager.hardpointSets=sets.Where((group,index)=>index!=2).ToArray();
            int idx=0;
            foreach(var group in ac.weaponManager.hardpointSets){
                group.precludingHardpointSets=group.precludingHardpointSets.Where(i=>i!=1 && i!=2).Select(i=>(byte)(i>2?i-1:i)).ToList();
                foreach(var p in group.hardpoints)p.HardpointIndex=idx++;
            }
            // A conventional FQ preset has two internal groups. Never reinterpret its outer bay as a wing.
            var package=new Loadout();
            foreach(var group in ac.weaponManager.hardpointSets){
                var choice=group==bay ? mount : group.name=="Internal Cannon" ?
                    group.weaponOptions.FirstOrDefault(m=>m && m.jsonKey=="gun_20mm_internal_500") : null;
                package.mounts.Add(choice ? new Loadout.Mount(choice) : Loadout.Mount.Empty);
            }
            def.aircraftParameters.DefaultPlayerLoadout=new Loadout(package.mounts.ToList());
            var light=new Loadout(package.mounts.ToList());
            light.mounts[1]=new Loadout.Mount(tactical);
            def.aircraftParameters.StandardLoadouts=new[]{
                new StandardLoadout{Name="FQ-20AN / GPO-10N",loadout=light,FuelRatio=.75f},
                new StandardLoadout{Name="FQ-20AN / "+StrategicLabel,loadout=package,FuelRatio=.75f}};
            def.description="The FQ-20AN trades the Vortex drone's twin weapon bays for a single sealed nuclear bay. At Tactical Nuclear it carries one 10 kt GPO-10N. At Strategic Nuclear it carries two 250 kt GPO-Ns that detonate together. Firing or losing the aircraft starts a five-second countdown. Ejecting destroys the drone conventionally and cancels the countdown.";
            ac.gameObject.AddComponent<AnBay>();
            foreach(var item in new[]{mount,tactical}){
                Encyclopedia.WeaponLookup.Add(item.jsonKey,item);
                book.weaponMounts.Add(item);
                ((INetworkDefinition)item).LookupIndex=book.IndexLookup.Count;
                book.IndexLookup.Add(item);
            }
            Debug.Log("[FQ-20AN] Registered strategic bay, native effect "+effect.name+" from "+donor.jsonKey);
        }

        void Awake(){plane=GetComponent<Aircraft>();}
        void OnEnable(){plane.onDisableUnit+=OnLoss;}
        void OnDisable(){ClearCue();if(plane)plane.onDisableUnit-=OnLoss;}
        bool Loaded=>store && store.ammo>0 && store.attachedUnit==plane;
        // A player can retain an "Active" pilot even after the aircraft breaks apart.
        // Ignore minor damage and ordinary abandonment. Retain the actual bay manifest
        // if Unity destroys the detached mount before the next Update.
        bool Lost {
            get {
                if(plane.unitState==Unit.UnitState.Returned)return false;
                if(plane.unitState==Unit.UnitState.Destroyed)return true;
                float detached=plane.partDamageTracker?.GetDetachedRatio()??0f;
                return detached>.5f || (plane.disabled && (plane.unitState!=Unit.UnitState.Abandoned || detached>.12f));
            }
        }
        string Package=>store ? (store.info.strategic?Payload:Tactical) :
            plane.loadout!=null && plane.loadout.mounts.Count>1 ? plane.loadout.mounts[1].WeaponMount?.jsonKey : null;
        bool HasPackage=>Loaded || (!store && (Package==Payload || Package==Tactical));
        void Consume(){
            if(!store)return;
            store.ammo=0;
            store.Station?.AccountAmmo();
        }
        float nextCheck;
        bool BrokeUp(){
            if(Time.time<nextCheck || plane.unitState==Unit.UnitState.Returned)return false;
            nextCheck=Time.time+.05f;
            // PartDamageTracker refreshes periodically. Read the live parts to avoid
            // adding a whole tracker interval to the five-second countdown.
            var parts=plane.GetAllParts();
            if(parts==null || parts.Count==0)return false;
            int lost=0;
            foreach(var part in parts)
                if(part && (part.hitPoints<=0 || part.IsDetached()))lost++;
            return lost>parts.Count/2;
        }
        const float CutLead=.75f, MapDelay=1.5f, BurstHold=5f;
        // Only the former operator owns this short camera state. Use the game's
        // world coordinates so rebasing the scene during the cut cannot move the subject.
        sealed class BurstView : CameraBaseState
        {
            readonly PersistentID owner;
            readonly Aircraft drone;
            readonly Player pilot;
            readonly Vector3 angle;
            readonly float range, start, end;
            GlobalPosition center;
            float previousFov, cutAt;
            bool entered, locked;
            internal float MapTime {get;private set;}

            internal BurstView(Aircraft ac,Player player,float deadline,bool tactical){
                drone=ac; pilot=player; owner=ac.persistentID;
                center=ac.transform.GlobalPosition();
                start=Time.time;
                end=deadline;
                MapTime=end+BurstHold;
                range=AnBurstVisual.CameraRange(tactical);
                var back=Vector3.ProjectOnPlane(-ac.transform.forward,Vector3.up);
                if(back.sqrMagnitude<.01f)back=Vector3.back;
                angle=FindAngle(center.ToLocalPosition(),back.normalized,range);
            }

            static Vector3 FindAngle(Vector3 target,Vector3 back,float distance){
                // Stay above the horizon, outside the drone's own colliders.
                // Look from the opposite quarter if a ridgeline obstructs the first.
                foreach(float yaw in new[]{42f,-42f,120f,-120f}){
                    var ray=(Quaternion.AngleAxis(yaw,Vector3.up)*back+Vector3.up*.38f).normalized;
                    if(!Physics.Raycast(target+ray*18f,ray,distance-18f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                        return ray;
                }
                return (back+Vector3.up*1.6f).normalized;
            }

            internal void OnBurst(PersistentID id,GlobalPosition point){
                if(owner!=id || locked)return;
                center=point;
                locked=true;
                cutAt=Time.time;
                MapTime=cutAt+BurstHold;
            }

            public override void EnterState(CameraStateManager cam){
                previousFov=cam.mainCamera.fieldOfView;
                entered=true;
                cam.cameraVelocity=Vector3.zero;
                Apply(cam);
            }
            public override void LeaveState(CameraStateManager cam){
                if(!entered)return;
                entered=false;
                if(cam.mainCamera)cam.SetDesiredFoV(previousFov,previousFov);
            }
            public override void FixedUpdateState(CameraStateManager cam){}
            public override void ChangeState(CameraStateManager cam)=>cam.SwitchState(cam.freeState);
            public override void UpdateState(CameraStateManager cam){
                if(!pilot || pilot.Aircraft || !BuddyOps.ActiveWorld || DynamicMap.mapMaximized || Time.time>=MapTime){
                    cam.SwitchState(cam.freeState);
                    return;
                }
                Apply(cam);
            }
            void Apply(CameraStateManager cam){
                if(!locked && drone && drone.persistentID==owner && drone.gameObject.activeInHierarchy)
                    center=drone.transform.GlobalPosition();
                float pull=locked?1:Mathf.SmoothStep(0,1,Mathf.InverseLerp(start,Mathf.Max(start+.05f,end-.1f),Time.time));
                float rise=locked?Mathf.SmoothStep(0,1,(Time.time-cutAt)/BurstHold):0;
                float distance=Mathf.Lerp(90f,range,pull)*(1+.08f*rise);
                var target=center.ToLocalPosition();
                var eye=target+angle*distance;
                var aim=target+Vector3.up*distance*(.035f*pull+.045f*rise);
                cam.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(aim-eye,Vector3.up));
                cam.SetDesiredFoV(52f,52f);
            }
        }

        internal void ExitView(Player player,CameraStateManager view){
            BurstView shot=null;
            if(view && view.followingUnit==plane){
                view.SetFollowingUnit(null);
                if(committed && !terminal && deadline>Time.time && !DynamicMap.mapMaximized && view.mainCamera){
                    shot=new BurstView(plane,player,deadline,Package==Tactical);
                    view.SwitchState(shot);
                }
            }
            player.StartCoroutine(ReturnToMap(player,shot));
        }
        static System.Collections.IEnumerator ReturnToMap(Player player,BurstView shot){
            float until=Time.time+MapDelay;
            while(player && player.IsLocalPlayer && BuddyOps.ActiveWorld && !player.Aircraft &&
                  DynamicMap.i && !DynamicMap.mapMaximized){
                if(Time.time>=(shot?.MapTime??until)){
                    player.ShowMap(0f);
                    yield break;
                }
                yield return null;
            }
        }
        void OnLoss(Unit unit){
            if(Lost)Commit(true);
            if(!BuddyOps.ActiveWorld || plane.unitState==Unit.UnitState.Returned)return;
            ClearCue();
            if(!GameManager.IsHeadless && plane.TryGetComponent<Fq20Jamming>(out var link))
                link.CompleteExit(lostAn:true);
            if(plane.IsServer && plane.Player && plane.Player.Aircraft==plane)
                plane.Player.RemoveAircraft(plane);
        }
        void Update(){
            if(committed && !terminal && deadline>0 && deadline-Time.time<=CutLead && !GameManager.IsHeadless &&
                BuddyOps.ActiveWorld && GameManager.IsLocalAircraft(plane) && plane.TryGetComponent<Fq20Jamming>(out var link)){
                ClearCue();
                link.CompleteExit(lostAn:true);
            }
            if(!committed && BuddyOps.ActiveWorld && plane.IsServer && HasPackage && (Lost || BrokeUp()))Commit(true);
        }
        internal void Commit(bool loss)
        {
            if(terminal || committed || !(loss?HasPackage:Loaded) || !BuddyOps.ActiveWorld || !plane.IsServer ||
                Level<1 || (Package==Payload && Level!=2) || plane.unitState==Unit.UnitState.Returned)return;
            if(!loss && (plane.disabled || !store.IsAttached() || store.Station==null ||
                store.Station.SafetyIsOn(plane)))return;
            committed=true;
            deadline=Time.time+Delay;
            Consume();
            var owner=plane.persistentID;
            var pos=plane.transform.GlobalPosition();
            Debug.Log("[FQ-20AN] "+(loss?"loss":"manual")+" t="+Time.time+" id="+owner);
            if(BuddyOps.Online)Fs20Multiplayer.NotifyAn(new AnFrame{kind=1,id=plane.NetId});
            sequence=MissionManager.i.StartCoroutine(Countdown(this,plane,owner,pos,deadline,Package==Tactical));
        }
        internal void OperatorExit(){
            if(terminal || !plane || !plane.IsServer || !BuddyOps.ActiveWorld || plane.disabled)return;
            // Commit the exit path before applying any damage. The native callbacks can run synchronously.
            terminal=true;
            committed=true;
            deadline=0;
            if(sequence!=null)MissionManager.i.StopCoroutine(sequence);
            Consume();
            var id=plane.persistentID;
            var pos=plane.transform.GlobalPosition();
            Debug.Log("[FQ-20AN] operator exit t="+Time.time+" id="+id+" conventional");
            if(BuddyOps.Online)Fs20Multiplayer.NotifyAn(new AnFrame{kind=3,id=id.Id,point=pos});
            Conventional(pos);
            DamageEffects.BlastFrag(exitYield,pos.ToLocalPosition(),id,PersistentID.None);
            DestroyCarrier(plane,id);
        }
        static void DestroyCarrier(Aircraft plane,PersistentID id){
            if(!plane || plane.persistentID!=id || plane.disabled)return;
            // At the wave origin the expanding shell can miss the carrier altogether.
            foreach(var part in plane.GetAllParts().ToArray()){
                if(part && !part.IsDetached() && part.hitPoints>0)
                    part.TakeDamage(0f,500f,1f,0f,0f,id);
            }
            if(plane && !plane.disabled){
                plane.ChangeUnitState(Unit.UnitState.Destroyed);
                plane.DisableUnit();
            }
        }
        internal static void Conventional(GlobalPosition pos){
            var go=Object.Instantiate(exitEffect,pos.ToLocalPosition(),Quaternion.identity,Datum.origin);
            Object.Destroy(go,30f);
        }
        static System.Collections.IEnumerator Countdown(AnBay bay,Aircraft aircraft,PersistentID id,GlobalPosition pos,float end,bool tactical){
            while(true){
                if(!BuddyOps.Authority || (bay && bay.terminal))yield break;
                if(aircraft && aircraft.persistentID==id){
                    if(aircraft.unitState==Unit.UnitState.Returned)yield break;
                    if(aircraft.gameObject.activeInHierarchy)pos=aircraft.transform.GlobalPosition();
                }
                if(Time.time>=end)break;
                yield return null;
            }
            if(bay)bay.terminal=true;
            if(BuddyOps.Online)Fs20Multiplayer.NotifyAn(new AnFrame{kind=(byte)(tactical?4:2),id=id.Id,point=pos});
            Burst(id,pos,tactical);
            DestroyCarrier(aircraft,id);
        }
        internal static void Burst(PersistentID owner,GlobalPosition pos,bool tactical){
            if(!GameManager.IsHeadless && CameraStateManager.i && CameraStateManager.i.currentState is BurstView shot)
                shot.OnBurst(owner,pos);
            float YieldKt=tactical?AnBurstVisual.TacticalKt:AnBurstVisual.StrategicKt;
            var go=Object.Instantiate(tactical && tacticalEffect ? tacticalEffect : effect,pos.ToLocalPosition(),Quaternion.identity,Datum.origin);
            var wave=go.GetComponentInChildren<Shockwave>(true);
            wave.SetOwner(owner,YieldKt);
            AnBurstVisual.Apply(go,wave,tactical);
            Debug.Log("[FQ-20AN] burst t="+Time.time+" id="+owner+" kt="+YieldKt);
        }
        internal void Confirm(){
            if(committed)return;
            committed=true;deadline=Time.time+Delay;
            Consume();
        }
        internal string CardText(bool safe)=>committed ? "T-"+(Mathf.CeilToInt(Mathf.Max(0,deadline-Time.time)*10)*.1f).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture) :
            (store ? DisplayCount(store.ammo)+" " : "")+(safe ? "SAFE" : "READY");
        // Keep the native five-character weapon field, including visor clipping, theme,
        // scaling and visibility. Never write to the shared WeaponInfo or WeaponStatus.
        UnityEngine.UI.Text legacy;
        TMPro.TextMeshPro physical;
        string cue;
        int tick=-1;
        string ShortName=>Package==Tactical?"10KT":"500KT";

        internal static void BindHud(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(WeaponChecker),"MountAllowedNuclear"),
                postfix:new HarmonyMethod(typeof(AnBay),nameof(LimitStore)));
            harmony.Patch(AccessTools.Method(typeof(WeaponSelector),"SetValue"),
                prefix:new HarmonyMethod(typeof(AnBay),nameof(MatchSelection)));
            harmony.Patch(AccessTools.Method(typeof(WeaponIndicator),"Initialize"),
                postfix:new HarmonyMethod(typeof(AnBay),nameof(BindLegacy)));
            harmony.Patch(AccessTools.Method(typeof(global::NuclearOption.PhysicalHUD.PhysicalWeaponIndicator),"Initialize"),
                postfix:new HarmonyMethod(typeof(AnBay),nameof(BindPhysical)));
            harmony.Patch(AccessTools.Method(typeof(WeaponStation),"GetAmmoReadout"),
                postfix:new HarmonyMethod(typeof(AnBay),nameof(StationCount)));
            harmony.Patch(AccessTools.Method(typeof(WeaponIndicator),"Refresh"),
                postfix:new HarmonyMethod(typeof(AnBay),nameof(LegacyCount)));
            harmony.Patch(AccessTools.Method(typeof(global::NuclearOption.PhysicalHUD.PhysicalWeaponIndicator),"RefreshAmmoOrCharge"),
                postfix:new HarmonyMethod(typeof(AnBay),nameof(PhysicalCount)));
        }
        // Supply, mass and the host still count both stores. Only the crew-facing
        // quantity counts complete salvos. No mutation of a shared station or asset.
        static int DisplayCount(int rounds)=>rounds>0?1:0;
        static bool IsAn(WeaponStation station)=>station!=null && station.Weapons!=null &&
            station.Weapons.Count==1 && station.Weapons[0] is AnStore;
        static void StationCount(WeaponStation __instance,ref string __result){
            if(IsAn(__instance))__result=DisplayCount(__instance.Ammo)==1?"1":"0";
        }
        static void LegacyCount(Aircraft ___aircraft,UnityEngine.UI.Text ___weaponAmmo){
            if(!___aircraft || !___aircraft.weaponManager || !___weaponAmmo)return;
            var s=___aircraft.weaponManager.currentWeaponStation;
            if(IsAn(s) && s.Ammo>1 && ___weaponAmmo.text=="2")___weaponAmmo.text="1";
        }
        static void PhysicalCount(WeaponStation __0,TMPro.TextMeshPro ___weaponAmmoText){
            if(___weaponAmmoText && IsAn(__0) && __0.Ammo>1)
                ___weaponAmmoText.SetText("{0}",(float)DisplayCount(__0.Ammo));
        }
        static void BindLegacy(Aircraft __0,UnityEngine.UI.Text ___weaponName)
        {
            if(__0 && __0.TryGetComponent<AnBay>(out var bay))bay.legacy=___weaponName;
        }
        static void BindPhysical(Aircraft __0,TMPro.TextMeshPro ___weaponNameText)
        {
            if(__0 && __0.TryGetComponent<AnBay>(out var bay))bay.physical=___weaponNameText;
        }
        void ClearCue()
        {
            if(cue==null)return;
            if(legacy && legacy.text==cue)legacy.text=ShortName;
            if(physical && physical.text==cue)physical.text=ShortName;
            cue=null;
            tick=-1;
        }
        void LateUpdate()
        {
            if(!committed)return;
            var view=CameraStateManager.i;
            if(terminal || deadline<=Time.time || !plane || plane.disabled || !BuddyOps.ActiveWorld ||
                !GameManager.IsLocalAircraft(plane) || !view || view.currentState!=view.cockpitState ||
                view.followingUnit!=plane || !store || store.Station==null || !plane.weaponManager ||
                plane.weaponManager.currentWeaponStation!=store.Station)
            {
                ClearCue();
                return;
            }

            int next=Mathf.CeilToInt((deadline-Time.time)*10);
            string previous=cue;
            if(previous!=null){
                if(legacy && !legacy.isActiveAndEnabled && legacy.text==previous)legacy.text=ShortName;
                if(physical && !physical.isActiveAndEnabled && physical.text==previous)physical.text=ShortName;
            }
            if(next!=tick)
            {
                tick=next;
                cue="T-"+(tick/10)+"."+(tick%10);
            }
            if(legacy && legacy.isActiveAndEnabled && legacy.text!=cue &&
                (legacy.text==ShortName || (previous!=null && legacy.text==previous)))legacy.text=cue;
            if(physical && physical.isActiveAndEnabled && physical.text!=cue &&
                (physical.text==ShortName || (previous!=null && physical.text==previous)))physical.text=cue;
        }
    }

    public sealed class AnStore : Weapon
    {
        public override void AttachToHardpoint(Aircraft ac,Hardpoint point,WeaponMount m){
            base.AttachToHardpoint(ac,point,m);
            if(ac && ac.TryGetComponent<AnBay>(out var bay))bay.store=this;
            else ammo=0;
        }
        internal WeaponStation Station=>weaponStation;
        public override int GetFullAmmo()=>info.strategic?2:1;
        public override int GetAmmoLoaded()=>ammo;
        public override int GetAmmoTotal()=>ammo;
        public override void Fire(Unit owner,Unit target,Vector3 velocity,WeaponStation station,GlobalPosition aimpoint){
            if(ammo<=0 || !(owner is Aircraft a) || !BuddyOps.LocalPilot(a) ||
                station!=a.weaponManager.currentWeaponStation || station.SafetyIsOn(a))return;
            if(a.IsServer)a.GetComponent<AnBay>().Commit(false);
            else if(BuddyOps.Online && Fs20Multiplayer.ClientAccepted && a.Client.IsConnected)
                a.Client.Send(new AnFrame{id=a.NetId},Channel.Reliable);
        }
    }

    internal struct AnFrame
    {
        // Only the owning player can request arming. The host supplies all timing and world coordinates.
        internal byte kind;
        internal uint id;
        internal GlobalPosition point;
        internal static void Install(){
            if(MessagePacker.MessageTypes.TryGetValue(MessagePacker.GetId<AnFrame>(),out var other)&&other!=typeof(AnFrame))
                throw new InvalidOperationException("FQ-20AN message id conflict");
            MessagePacker.RegisterMessage<AnFrame>();
            Writer<AnFrame>.Write=(w,f)=>{
                w.WriteByte(f.kind);w.WriteUInt32(f.id);
                if(f.kind==2 || f.kind==3 || f.kind==4){w.WriteSingle(f.point.x);w.WriteSingle(f.point.y);w.WriteSingle(f.point.z);}
            };
            Reader<AnFrame>.Read=r=>{
                var f=new AnFrame{kind=r.ReadByte(),id=r.ReadUInt32()};
                if(f.kind==2 || f.kind==3 || f.kind==4)f.point=new GlobalPosition(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                return f;
            };
        }
        internal static void Bind(MessageHandler handler,bool server){
            if(server)handler.RegisterHandler<AnFrame>(Request,allowUnauthenticated:false);
            else handler.RegisterHandler<AnFrame>(Receive,allowUnauthenticated:false);
        }
        static void Request(INetworkPlayer peer,AnFrame frame){
            if(frame.kind!=0 || !BuddyOps.Online || !BuddyOps.Authority || peer.IsHost || !peer.IsAuthenticated ||
                !Fs20Multiplayer.Accepted(peer) || !NetworkManagerNuclearOption.i.Server.World.TryGetIdentity(frame.id,out var net))return;
            var ac=net.GetComponent<Aircraft>();
            if(!ac || !ac.Player || ac.Player.Owner!=peer || ac.Player.Aircraft!=ac || ac.LocalSim ||
                ac.pilots.Length==0 || !ac.pilots[0] || ac.pilots[0].dead || ac.pilots[0].ejected ||
                !ac.TryGetComponent<AnBay>(out var bay))return;
            bay.Commit(false);
        }
        static void Receive(INetworkPlayer peer,AnFrame frame){
            if(!BuddyOps.Online || BuddyOps.Authority || !Fs20Multiplayer.ClientAccepted)return;
            if(frame.kind==3)AnBay.Conventional(frame.point);
            else if(frame.kind==2 || frame.kind==4) AnBay.Burst(new PersistentID{Id=frame.id},frame.point,frame.kind==4);
            else if(frame.kind==1 && NetworkManagerNuclearOption.i.Client.World.TryGetIdentity(frame.id,out var obj) &&
                obj.TryGetComponent<AnBay>(out var bay))bay.Confirm();
        }
    }
}
