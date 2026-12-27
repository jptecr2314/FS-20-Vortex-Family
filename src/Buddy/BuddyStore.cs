using System;
using System.Linq;
using System.Collections.Generic;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;
using NuclearOption.SavedMission;

namespace Vortex.Buddy
{
    public static class BuddyPlugin
    {
        public const string Key = "JP_FS20_BUDDY_PAIR";
        internal static readonly HashSet<string> Family = new HashSet<string> {
            "SmallFighter1", "JP_FS20_A", "JP_FS20_AHS", "JP_FS20_CTOL", "JP_FS20_CHS",
            "JP_FS20_T", "JP_FS20_NA", "JP_FS20_E", "JP_FS20_EX", "JP_EF20_G", "JP_FQ20_A", "JP_FQ20_AN"
        };

        internal static void Install(Harmony h,BepInEx.Configuration.ConfigFile cfg)
        {
            BuddyOps.Install(h,cfg);
            h.Patch(AccessTools.Method(typeof(Hardpoint),"SpawnMount"),
                prefix:new HarmonyMethod(typeof(BuddyPlugin),nameof(Allow)));
        }

        static bool Allow(Hardpoint __instance, Aircraft __0, Loadout.Mount __1, HardpointSet __2){
            var m=__1.WeaponMount;
            if(!m || m.jsonKey!=Key)return true;
            return (BuddyOps.ActiveWorld || GameManager.gameState == GameState.Editor) &&
               __0 && __0.definition && Family.Contains(__0.definition.jsonKey) &&
               __2!=null && __2.name=="Inner wing pylons" &&
               __2.hardpoints.Contains(__instance) && __2.weaponOptions.Contains(m);
        }

        internal static void Register(Encyclopedia __0)
        {
            if(Encyclopedia.WeaponLookup.ContainsKey(Key))return;
            var stations=new List<HardpointSet>();

            foreach(var def in __0.aircraft.Where(d=>d&&Family.Contains(d.jsonKey)))
            {
                var a=def.unitPrefab.GetComponent<Aircraft>();
                var g=a.weaponManager.hardpointSets.SingleOrDefault(x=>x.name=="Inner wing pylons" && x.hardpoints.Count==2);
                if(g==null){ Debug.LogError("[Buddy] Missing inboards "+def.jsonKey);continue; }
                stations.Add(g);
            }
            var donor=Encyclopedia.WeaponLookup["JP_EF20G_EXTERNAL_TANK_PAIR"];
            BuddyFinish.Prepare(__0.aircraft.First(d=>d&&d.jsonKey=="SmallFighter1").unitPrefab.transform);
            var holder=new GameObject("FS20 buddy templates");
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);
            var template=new GameObject(Key);
            template.transform.SetParent(holder.transform,false);
            foreach(string side in new[]{"Left","Right"}){
                var source=donor.prefab.transform.Find(side);
                var copy=Object.Instantiate(source,template.transform,false);
                copy.name=side;
                copy.gameObject.SetActive(false);
                BuddyVisual.Fit(copy,side=="Left");
            }
            var mount=Object.Instantiate(donor);
            mount.name=mount.jsonKey=Key;
            mount.mountName="Buddy refueling • 2 x 650 kg";
            mount.prefab=template;
            mount.emptyCost=.24f;
            mount.mass=BuddyStore.Dry;
            mount.drag=.014f;
            mount.RCS=.0002f;
            var info=Object.Instantiate(donor.info);
            info.name=Key+" controls";
            info.weaponName="Buddy refueling";
            info.shortName="BUDDY";
            info.description="Hold REFUEL on the radial menu. Offer fuel, deploy the left hose, then clear the receiver for contact. Hold level with the gear up. Transfer stops at 35% reserve.";
            info.fireInterval=.45f;
            info.SetMassPerRound(BuddyStore.Dry);
            mount.info=info;
            var store=template.AddComponent<BuddyStore>();
            store.info=info;store.ammo=1;store.Rearmable=false;
            Encyclopedia.WeaponLookup.Add(Key,mount);
            __0.weaponMounts.Add(mount);
            ((INetworkDefinition)mount).LookupIndex=__0.IndexLookup.Count;
            __0.IndexLookup.Add(mount);
            foreach(var g in stations)
                if(!g.weaponOptions.Contains(mount))g.weaponOptions=g.weaponOptions.Concat(new[]{mount}).ToList();

            Debug.Log("[Buddy] Installed on "+stations.Count+" airframes");
        }
    }

    public sealed class BuddyStore : Weapon
    {
        public const float Dry=140f, Capacity=650f;
        static readonly AccessTools.FieldRef<FuelTank,float> Size=AccessTools.FieldRefAccess<FuelTank,float>("fuelCapacity");
        static readonly AccessTools.FieldRef<FuelTank,UnitPart> Part=AccessTools.FieldRefAccess<FuelTank,UnitPart>("part");
        static readonly AccessTools.FieldRef<FuelTank,Aircraft> Owner=AccessTools.FieldRefAccess<FuelTank,Aircraft>("aircraft");
        public FuelTank Reservoir {get; private set;}
        public bool Left {get; private set;}
        public Transform Outlet {get; private set;}
        Aircraft plane;
        BuddyHose reel;
        bool accounted;
        internal bool Damaged {get;private set;}
        UnitPart attachment;
        void OnDamage(UnitPart.OnApplyDamage hit){
            if(!BuddyOps.Authority||Damaged||!accounted)return;
            if(!hit.detached&&hit.hitPoints>0)return;
            Damaged=true;
            if(reel)reel.Stop();
            if(Reservoir)Reservoir.UseFuel(Reservoir.fuelMass);
        }
        public override void AttachToHardpoint(Aircraft aircraft, Hardpoint point, WeaponMount mount)
        {
            base.AttachToHardpoint(aircraft,point,mount);
            plane=aircraft;
            Left=plane.transform.InverseTransformPoint(point.transform.position).x<0f;
            var shell=transform.Find(Left?"Left":"Right");
            shell.gameObject.SetActive(true);
            // The editor needs the visible shell and fairing, never a live
            // hose, fuel cell, transfer endpoint or damage subscription.
            if(!BuddyOps.ActiveWorld)return;
            // Both the shell and its coordinate frame come from the built-in G tanks.
            // Attach the reel relative to the pylon, not to the donor's aircraft origin.
            Outlet=shell.Find("Outlet");
            if(Left)reel=gameObject.AddComponent<BuddyHose>();
            if(Left)reel.Init(plane,this);
            if(!point.part || !point.part.rb || Reservoir)return;
            var go=new GameObject("Buddy fuel cell");
            go.SetActive(false);
            go.transform.SetParent(transform,false);
            Reservoir=go.AddComponent<FuelTank>();
            Size(Reservoir)=Capacity;
            Part(Reservoir)=point.part;
            Owner(Reservoir)=plane;
            plane.RegisterFuelTank(Reservoir);
            Reservoir.Refuel(Mathf.Clamp01(plane.NetworkfuelLevel));
            plane.RecalcFuelCapacity();
            point.ModifyMass(Dry);
            point.ModifyDrag(mount.drag);
            point.ModifyRCS(mount.RCS);
            accounted=true;
            attachment=point.part;
            attachment.onApplyDamage+=OnDamage;
        }
        public override void Fire(Unit owner,Unit target,Vector3 velocity,WeaponStation station,GlobalPosition aimpoint)
        {
            if(!plane || !GameManager.IsLocalAircraft(plane) || !plane.LocalSim || !accounted)return;
            foreach(var w in station.Weapons)
                if(w is BuddyStore s && s && s.reel){s.reel.Toggle();break;}
        }
        public override int GetAmmoLoaded()=>1;
        public override int GetAmmoTotal()=>1;
        void LateUpdate(){
            if(accounted && (!plane || !hardpoint.part || hardpoint.part.IsDetached() ||
                !hardpoint.GetMount().WeaponMount || hardpoint.GetMount().WeaponMount.jsonKey!=BuddyPlugin.Key))Release();
        }
        void OnDestroy()=>Release();
        void Release(){
            if(!accounted)return;
            accounted=false;
            if(attachment)attachment.onApplyDamage-=OnDamage;
            if(reel)reel.Stop();
            if(!plane)return;
            if(!ReferenceEquals(Reservoir,null)){
                if(Reservoir && hardpoint.part && hardpoint.part.rb)Reservoir.UseFuel(Reservoir.fuelMass);
                plane.GetFuelTanks().Remove(Reservoir);
                plane.RecalcFuelCapacity();
            }
            if(hardpoint.part && hardpoint.part.rb){
                hardpoint.ModifyMass(-Dry);hardpoint.ModifyDrag(-mount.drag);hardpoint.ModifyRCS(-mount.RCS);
            }
        }
    }
}


