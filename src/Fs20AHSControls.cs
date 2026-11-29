using System;
using System.IO;
using System.Linq;
using UnityEngine;
using HarmonyLib;

namespace Japensou.NuclearOption.VortexConventional
{
    // Native PID scheduling from measured control torque / inertia ratios.
    // Desired rates, G/AoA protection and the raw player's axes remain native.
    public sealed class Fs20AHSControls : MonoBehaviour
    {
        [Serializable] private sealed class Profile { public Sample[] samples; }
        [Serializable] private sealed class Sample { public float fuel,alpha,pitch,roll; }
        private static Profile profile;
        private static Sample[] low,high;private static float lowFuel,highFuel;
        private static readonly AccessTools.FieldRef<ControlsFilter.FlyByWire,float> P=AccessTools.FieldRefAccess<ControlsFilter.FlyByWire,float>("pFactorFast"),
            D=AccessTools.FieldRefAccess<ControlsFilter.FlyByWire,float>("dFactorFast"),I=AccessTools.FieldRefAccess<ControlsFilter.FlyByWire,float>("iFactor"),R=AccessTools.FieldRefAccess<ControlsFilter.FlyByWire,float>("rollTightness");
        private static readonly AccessTools.FieldRef<ControlsFilter.FlyByWire,float> PS=AccessTools.FieldRefAccess<ControlsFilter.FlyByWire,float>("pFactorSlow"),DS=AccessTools.FieldRefAccess<ControlsFilter.FlyByWire,float>("dFactorSlow");
        [SerializeField] private float baseP,baseD,baseI,baseRoll;
        [SerializeField] private float basePS,baseDS;
        [SerializeField] private AeroPart[] tails;
        [SerializeField] private FuelTank[] tanks;
        [SerializeField] private float intactArea;
        private float lastP,lastD,lastI,lastRoll;
        private float lastPS,lastDS;
        private bool applied;
        private ControlsFilter currentFilter;
        internal static void Configure(Transform root)
        {
            var c=root.gameObject.AddComponent<Fs20AHSControls>();var f=root.GetComponentInChildren<ControlsFilter>(true).GetFlyByWire();
            c.Capture(f);c.tails=root.GetComponentsInChildren<Fs20CHSStabilator>(true).Select(t=>t.GetComponent<AeroPart>()).ToArray();
            c.intactArea=c.tails.Sum(t=>t.GetWingArea());c.tanks=root.GetComponentsInChildren<FuelTank>(true);Read();
        }
        private static Profile Read()
        {
            if(profile!=null)return profile;
            using(var s=typeof(Fs20AHSControls).Assembly.GetManifestResourceStream("Fs20AHSControls.json"))
            using(var r=new StreamReader(s??throw new InvalidOperationException("AHS control calibration missing")))profile=Newtonsoft.Json.JsonConvert.DeserializeObject<Profile>(r.ReadToEnd());
            if(profile?.samples==null||profile.samples.Length<4||profile.samples.Any(x=>!float.IsFinite(x.pitch)||!float.IsFinite(x.roll)||x.pitch<=0||x.roll<=0))throw new InvalidDataException("Invalid AHS control calibration");
            lowFuel=profile.samples.Min(s=>s.fuel);highFuel=profile.samples.Max(s=>s.fuel);
            low=profile.samples.Where(s=>Mathf.Abs(s.fuel-lowFuel)<.001f).OrderBy(s=>s.alpha).ToArray();high=profile.samples.Where(s=>Mathf.Abs(s.fuel-highFuel)<.001f).OrderBy(s=>s.alpha).ToArray();
            return profile;
        }
        private void Capture(ControlsFilter.FlyByWire f)
        {baseP=P(f);baseD=D(f);baseI=I(f);baseRoll=R(f);basePS=PS(f);baseDS=DS(f);}
        private static Vector2 At(Sample[] rows,float alpha){
            if(alpha<=rows[0].alpha)return new Vector2(rows[0].pitch,rows[0].roll);
            for(int i=0;i<rows.Length-1;i++)if(alpha<=rows[i+1].alpha)return Vector2.Lerp(new Vector2(rows[i].pitch,rows[i].roll),new Vector2(rows[i+1].pitch,rows[i+1].roll),Mathf.InverseLerp(rows[i].alpha,rows[i+1].alpha,alpha));
            return new Vector2(rows[rows.Length-1].pitch,rows[rows.Length-1].roll);
        }
        internal static Vector2 Gains(float fuel,float alpha)
        {
            Read();return Vector2.Lerp(At(low,alpha),At(high,alpha),Mathf.InverseLerp(lowFuel,highFuel,fuel));
        }
        internal void Schedule(ControlsFilter filter,Aircraft aircraft,float alpha,bool assisted)
        {
            var f=filter.GetFlyByWire();currentFilter=filter;
            if(!applied)Capture(f);
            // Preserve a native/user settings change instead of compounding our scale.
            if(applied){if(P(f)!=lastP)baseP=P(f);if(D(f)!=lastD)baseD=D(f);if(I(f)!=lastI)baseI=I(f);if(R(f)!=lastRoll)baseRoll=R(f);if(PS(f)!=lastPS)basePS=PS(f);if(DS(f)!=lastDS)baseDS=DS(f);}
            float fuel=0,capacity=0;foreach(var tank in tanks)if(tank!=null){fuel+=tank.fuelMass;capacity+=tank.GetCapacity();}
            var gains=assisted?Gains(capacity>0?fuel/capacity:1,alpha):Vector2.one;
            float area=0;foreach(var t in tails)if(t!=null&&!t.IsDetached())area+=t.GetWingArea();
            // A damaged/missing tail blends back toward the original A controller;
            // it must never leave the low intact-tail gain after losing authority.
            gains=Vector2.Lerp(Vector2.one,gains,Mathf.Clamp01(area/Mathf.Max(.001f,intactArea)));
            lastP=baseP*gains.x;lastD=baseD*gains.x;lastI=baseI*gains.x;lastRoll=baseRoll*gains.y;
            lastPS=basePS*gains.x;lastDS=baseDS*gains.x;
            P(f)=lastP;D(f)=lastD;I(f)=lastI;R(f)=lastRoll;applied=true;
            PS(f)=lastPS;DS(f)=lastDS;
        }
        private void OnDisable()
        {
            if(!applied||currentFilter==null)return;var f=currentFilter.GetFlyByWire();
            if(P(f)==lastP)P(f)=baseP;
            if(D(f)==lastD)D(f)=baseD;
            if(I(f)==lastI)I(f)=baseI;
            if(R(f)==lastRoll)R(f)=baseRoll;
            if(PS(f)==lastPS)PS(f)=basePS;
            if(DS(f)==lastDS)DS(f)=baseDS;
            applied=false;
        }
    }
}
