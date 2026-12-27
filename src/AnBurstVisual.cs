using System;
using HarmonyLib;
using UnityEngine;

namespace JpT.NuclearOption.VortexConventional
{
    // Presentation only. All changed objects belong to a single instantiated effect.
    // Let the native controllers animate them, including wind, surface and water tests.
    internal static class AnBurstVisual
    {
        internal const float TacticalKt=10f, StrategicKt=500f;
        internal static float CameraRange(bool tactical)=>tactical ? 1650f : 4100f;

        internal static GameObject TacticalTemplate(GameObject fallback)
        {
            if(Encyclopedia.WeaponLookup.TryGetValue("CruiseMissile20kt_internalx2",out var donor)
                && donor && donor.info && donor.info.weaponPrefab && donor.info.weaponPrefab.TryGetComponent<Missile>(out var missile)){
                var fx=Traverse.Create(missile).Field("warhead").Field("airEffect").GetValue<GameObject>();
                if(fx && fx.GetComponent<MushroomCloud>() && fx.GetComponent<Shockwave>())return fx;
            }
            Debug.LogWarning("[FQ-20AN] Tactical artwork unavailable. Using the strategic template with tactical curves.");
            return fallback;
        }

        static object Read(object obj,string name)=>Fs20Tuning.Field(obj.GetType(),name).GetValue(obj);
        static void Write(object obj,string name,object value)=>Fs20Tuning.Field(obj.GetType(),name).SetValue(obj,value);
        static object OptionalValue(object parent,string name)=>Read(Read(parent,name),"value");

        // Optional<T> is a struct. Write back the boxed copy, retaining the enabled flag.
        static void ResizeParticles(object target,string field,float multiplier)
        {
            if(target==null)return;
            var option=Read(target,field);
            var source=Read(option,"value") as AnimationCurve;
            if(source==null || source.length==0)return;
            var keys=source.keys;
            for(int i=0;i<keys.Length;i++){
                keys[i].value*=multiplier;
                keys[i].inTangent*=multiplier;
                keys[i].outTangent*=multiplier;
            }
            Write(option,"value",new AnimationCurve(keys));
            Write(target,field,option);
        }

        // Absolute times in seconds and sizes in the same local units as the native
        // 250 kt art. Set slopes explicitly to keep expanding meshes monotonic.
        static AnimationCurve Curve(float duration,float amplitude,params float[] points){
            var keys=new Keyframe[points.Length/2];
            for(int i=0;i<keys.Length;i++){
                keys[i]=new Keyframe(points[2*i]*duration,points[2*i+1]*amplitude);
            }
            // Ease into each peak. A harmonic mean keeps the transitions smooth
            // without overshooting zero and prematurely killing a native effect.
            float Slope(int i)=>(keys[i+1].value-keys[i].value)/(keys[i+1].time-keys[i].time);
            keys[0].outTangent=Slope(0);
            for(int i=1;i<keys.Length-1;i++){
                float a=Slope(i-1),b=Slope(i);
                keys[i].inTangent=keys[i].outTangent=a*b<=0?0:2*a*b/(a+b);
            }
            return new AnimationCurve(keys);
        }

        internal static void Apply(GameObject instance,Shockwave wave,bool tactical)
        {
            if(GameManager.IsHeadless)return;
            var plume=instance.GetComponent<MushroomCloud>();
            if(!plume){Debug.LogWarning("[FQ-20AN] No cloud controller on "+instance.name);return;}
            float kt=tactical?TacticalKt:StrategicKt;
            // MushroomCloud uses the serialized game yield, Shockwave accepts kt.
            plume.@yield=kt*1000000f;
            float size=Mathf.Pow(kt/250f,1f/3f);
            float pace=tactical?.56f:1.14f;
            float glow=tactical?.42f:1.14f;
            try{
                var core=OptionalValue(plume,"fireball");
                var cap=Read(plume,"cloud");
                float sourceKt=(float)Read(plume,"effectReferenceYield")/1000000f;
                float local=sourceKt>0 ? Mathf.Pow(kt/sourceKt,1f/3f) : 1f;
                // Fast luminous core followed by a slower rolling cap. The two overlap
                // until the cap covers the core, so no blank frame at the transition.
                Write(core,"sizeOverTime",Curve(pace,size,0,0,.08f,122,.35f,324,.85f,505,1.5f,640,2.1f,700));
                Write(core,"emitOverTime",Curve(pace,glow,0,5750,.14f,5550,.65f,3420,1.4f,980,2.1f,0));
                Write(cap,"horizontalSizeOverTime",Curve(1,size,0,0,.18f*pace,157,.65f*pace,442,
                    1.45f*pace,686,3.4f*pace,770,8*pace,825,28*pace,921,120,1450,300,2000));
                Write(cap,"relativeHeightOverTime",Curve(1,1,0,.98f,1.5f*pace,1,6*pace,.91f,28*pace,.73f,300,.5f));
                Write(cap,"riseRateOverTime",Curve(1,size/pace,0,22,1.4f*pace,48,4*pace,96,18*pace,83,120,46,300,25));
                Write(cap,"emitOverTime",Curve(pace,glow,0,0,.35f,1560,1.5f,4200,3.5f,2300,8,820,14,160,20,0));
                Write(plume,"lensFlareIntensity",Curve(pace,tactical?.52f:.86f,0,.8f,.25f,1,1.3f,.67f,3.4f,.18f,6,0));
                // Keep native surface selection and particle counts. Scale only sizes
                // expressed in the donor's units, never the root or the shock radius.
                var dust=OptionalValue(plume,"baseCloud");
                ResizeParticles(dust,"radiusOverTime",local);
                ResizeParticles(dust,"startSizeOverTime",local);
                ResizeParticles(OptionalValue(plume,"stem"),"startSizeOverTime",local);
                Write(wave,"vaporCloudAlpha",Curve(pace,tactical?.62f:.91f,0,.06f,.28f,.24f,1.8f,.94f,2.5f,1,5,.54f,9,.21f,14,0));
                var lamp=instance.transform.Find("fireball/fireball_light");
                if(lamp && lamp.TryGetComponent<LightAnimation>(out var light)){
                    Write(light,"lightIntensity",tactical?300000000f:6500000000f);
                    Write(light,"intensityCurve",Curve(pace,1,0,.04f,.15f,1.28f,.58f,1.75f,1.3f,1.04f,2.8f,.39f,5,.14f,8,.032f,12,0));
                }
            }
            catch(Exception ex){
                // A later game build might change a private visual field. Never
                // interrupt the existing end-of-flight sequence for cosmetic work.
                Debug.LogError("[FQ-20AN] Cloud profile incompatible: "+ex);
            }
        }
    }
}
