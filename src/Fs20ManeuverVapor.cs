using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Japensou.NuclearOption.VortexConventional
{
    public sealed class Fs20ManeuverVapor : MonoBehaviour
    {
        [SerializeField]
        internal ParticleSystem[] Clouds;
        [SerializeField]
        internal UnitPart[] Owners;
        [SerializeField]
        internal bool[] LeftSide;
        [SerializeField]
        private AnimationCurve onset;
        internal AnimationCurve WingOnset => onset;
        [SerializeField] private AeroPart[] panels;
        [SerializeField] private Material mist;
        private static Fs20VaporSheet.Shape[][] maps;
        private Fs20TVapor.Layer[] bands;
        private Fs20TVaporEnvelope.WaterTable pressureTable;
        private Vector3 phase;
        private float elapsed,checkCamera;
        private Camera view;
        private static readonly float[] weights=Enumerable.Range(0,16).Select(i=>Fs20TVaporEnvelope.ChordWeight((i+.5f)/16f)).ToArray();
        private bool configured;
        private bool distributed;
        private Aircraft aircraft;
        private readonly Fs20VaporEnvelope envelope = new Fs20VaporEnvelope();
        private static readonly FieldInfo Wind = Fs20Tuning.Field(typeof(Aircraft), "windVelocity");
        internal static void Install(Transform root)
        {
            // AHS and FQ inherit the A geometry. Keep the old path as a
            // fallback for donors with missing or incompatible moving meshes.
            try {
                var hinges=root.GetComponentsInChildren<Transform>(true)
                    .Where(t=>t.name.StartsWith("slatHinge_",StringComparison.Ordinal)).ToArray();
                if(hinges.Length!=4)throw new InvalidOperationException("Incomplete A slat geometry.");
                Fs20TVapor.InstallConventionalSurfaces(root,Fs20AirframeA.Key,hinges);
                return;
            } catch(Exception error) {
                Debug.LogWarning("FS20A regional mist fallback: "+error);
            }
            var native = root.GetComponent<VaporEffect>();
            if (native == null)
                throw new InvalidOperationException("Native FS-20 vapor effect unavailable.");
            var field = Fs20Tuning.Field(typeof(VaporEffect), "emitters");
            var emitters = (VaporEmitter[])field.GetValue(native);
            var sheets = emitters.Where(e => e.particles != null &&
                e.particles.name.StartsWith("wingVapor_", StringComparison.Ordinal)).ToArray();
            if (sheets.Length != 2 || !sheets.Any(e => e.particles.name == "wingVapor_L") ||
                !sheets.Any(e => e.particles.name == "wingVapor_R"))
                throw new InvalidOperationException("Expected a native sheet on each wing.");

            // Keep the donor anchors, material, launch speed, cone and lifetime gradient.
            // E conversions take these same two particle systems back during registration.
            var clouds = sheets.Select(e => e.particles).ToArray();
            var owners = clouds.Select(ps => ps.GetComponentInParent<UnitPart>(true)).ToArray();
            if (owners.Any(part => part == null))
                throw new InvalidOperationException("Wing vapor has no structural owner.");
            var controller = root.gameObject.AddComponent<Fs20ManeuverVapor>();
            controller.Clouds = clouds;
            controller.Owners = owners;
            controller.LeftSide = clouds.Select(ps => ps.name == "wingVapor_L").ToArray();
            controller.onset = sheets[0].alphaThresholdVelocity;
            // Bake once on the A template. Derivatives still get the original
            // two donors for their own effects, never a second set of clouds.
            try { controller.BakePanels(root); }
            catch(Exception ex) { Debug.LogWarning("FS20A vapor using donor fallback: "+ex.Message); }
            foreach (var ps in clouds)
            {
                var main = ps.main;
                main.stopAction = ParticleSystemStopAction.None;
                ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                main.loop = true;
                main.playOnAwake = false;
                main.prewarm = false;
                main.startDelay = 0f;
                main.maxParticles = Math.Min(main.maxParticles, 20);
                main.startLifetime = new ParticleSystem.MinMaxCurve(.10f, .18f);
                main.startSize = new ParticleSystem.MinMaxCurve(1.5f, 3f);
                var size = ps.sizeOverLifetime;
                size.enabled = false;
                var emission = ps.emission;
                emission.enabled = true;
                emission.rateOverTime = 0f;
                emission.rateOverDistance = 0f;
                var renderer = ps.GetComponent<ParticleSystemRenderer>();
                if (renderer != null) renderer.enabled = true;
            }
            // Preserve the native transonic cone and wingtip vortices.
            field.SetValue(native, emitters.Except(sheets).ToArray());
        }

        private void Awake()
        {
            aircraft = GetComponent<Aircraft>();
        }

        private void BakePanels(Transform root)
        {
            var list=new List<Fs20TVapor.Layer>(6);
            try {
                foreach(string side in new[]{"L","R"})
                    foreach(string path in new[]{"liftFan/wingRoot_"+side,"wing1a_"+side,"wing1a_"+side+"/wing2a_"+side}){
                        var frame=root.Find(path);
                        var owner=frame.GetComponent<AeroPart>();
                        if(!owner)throw new InvalidOperationException(path);
                        var mesh=Fs20Geometry.ReadableCopy(frame.GetComponent<MeshFilter>().sharedMesh);
                        try{
                            var skin=Fs20TVapor.Skin(mesh.vertices,mesh.GetTriangles(0),frame.localToWorldMatrix,frame,root);
                            var item=new Fs20TVapor.Layer{Frame=frame,Owner=owner,Role="wing",Surfaces=new[]{skin}};
                            list.Add(item);
                            item.SheetShapes=new[]{Fs20VaporSheet.PanelSkin(skin,frame,root)};
                        }finally{Release(mesh);}
                    }
                Fs20TVapor.FitWingChords(root,list,true);
                foreach(var part in list){
                    part.SheetShapes[0].Length=part.FlowLength;
                    part.SheetShapes[0].VolumeSkin.Apply(false,true);
                }
                mist=new Material(Clouds[0].GetComponent<ParticleSystemRenderer>().sharedMaterial){name="FS20A conformal mist"};
                Fs20TVapor.SetContactFade(mist);
                maps=list.Select(item=>item.SheetShapes).ToArray();
                panels=list.Select(item=>item.Owner).ToArray();
            }finally{
                foreach(var item in list){
                    Release(item.Surfaces[0]);
                    if(panels==null && item.SheetShapes!=null){
                        Release(item.SheetShapes[0].VolumeSkin);
                        Release(item.SheetShapes[0].FlowSkin);
                    }
                }
            }
        }

        private static void Release(UnityEngine.Object value)
        {
            if(Application.isPlaying)Destroy(value);else DestroyImmediate(value);
        }

        private void ConfigureInstance()
        {
            if(aircraft==null || aircraft.definition==null)return;
            configured=true;
            distributed=aircraft.definition.jsonKey==Fs20AirframeA.Key && mist && panels!=null && maps!=null &&
                panels.Length==6 && maps.Length==panels.Length && panels.All(p=>p!=null);
            if(!distributed)return;
            pressureTable=new Fs20TVaporEnvelope.WaterTable();
            bands=new Fs20TVapor.Layer[panels.Length];
            for(int i=0;i<bands.Length;i++){
                var part=panels[i];
                var band=bands[i]=new Fs20TVapor.Layer{Key=part.name,Owner=part,SourceOwner=part,Frame=part.transform,
                    Role="wing",SheetShapes=maps[i],Left=i<3};
                Fs20TVapor.ConfigureRegion(band);
                band.Sheet=new Fs20VaporSheet(band,mist);
                Fs20VaporDriver.Register(band);
            }
            for(int i=0;i<Clouds.Length;i++){
                var ps=Clouds[i];
                if(!ps)continue;
                int index=LeftSide[i]?1:4;
                var material=ps.GetComponent<ParticleSystemRenderer>().sharedMaterial;
                bands[index].Sheet.BindPlume(ps,material,true);
                bands[index+1].Sheet.BindPlume(ps,material,false);
            }
        }

        private static void ResetBand(Fs20TVapor.Layer band)
        {
            band.CollectLoads=false;
            band.PlumeDrive=0f;
            band.LoadTime=float.NegativeInfinity;
            if(!band.Emitting && band.Strength==0f && band.RenderStrength==0f)return;
            band.Strength=band.RenderStrength=0f;
            band.Emitting=false;
            Array.Clear(band.Profile,0,16);
            Array.Clear(band.RenderProfile,0,16);
            band.Sheet.Hide();
        }

        private void RenderPanels(Rigidbody body,Vector3 airflow,Vector3 local,float alpha,float reference)
        {
            if(Time.unscaledTime>=checkCamera){view=Camera.main;checkCamera=Time.unscaledTime+.5f;}
            float distance=view ? Vector3.Distance(view.transform.position,body.position) : 0f;
            float quality=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(180f,850f,distance));
            if(quality<=.001f || aircraft.displayDetail<=.4f || !enabled){
                foreach(var band in bands)ResetBand(band);
                return;
            }
            float dt=Mathf.Min(Time.deltaTime,.1f);
            if(dt<=0f)return;
            elapsed+=dt;
            bool sample=elapsed>=1f/30f;
            float blend=1f-Mathf.Exp(-dt/.05f);
            phase=Fs20VaporSheet.Advect(phase,local,dt);
            var stream=Fs20VaporSheet.StreamFrame(transform);
            var air=sample && envelope.Strength>0f ?
                Fs20TVaporEnvelope.Ambient(aircraft.airDensity,body.transform.GlobalPosition().y,VortexConventionalPlugin.VaporHumidity) : default;
            if(sample)pressureTable.Begin(air);
            for(int j=0;j<bands.Length;j++){
                var band=bands[j];
                if(!band.Frame || !band.Sheet.Renderer)continue;
                if(sample){
                    if(!Fs20TVapor.HasPanel(band.Owner) || (j%3==2 && !Fs20TVapor.HasPanel(panels[j-1]))){
                        ResetBand(band);
                        continue;
                    }
                    band.CollectLoads=true;
                    float drive=(band.Left?envelope.Left:envelope.Right)*Fs20TVaporEnvelope.Region(alpha,reference,band.StartFactor);
                    bool loaded=drive>0f && band.Area>.001f && band.Lift>0f && Time.fixedTime-band.LoadTime<=.15f;
                    float pressure=loaded ? .5f*band.Lift/band.Area : 0f;
                    band.PlumeDrive=loaded?drive:0f;
                    float peak=0f;
                    if(loaded || band.Strength>0f){
                        float water=0f;
                        float retention=loaded?Mathf.Exp(-band.SheetShapes[0].Length/(15f*Mathf.Max(1f,local.z)*.028f)):0f;
                        for(int i=0;i<16;i++){
                            float chord=i/15f;
                            water=loaded?Mathf.Max(water*retention,pressureTable.Read(pressure*weights[i]).Water):0f;
                            float target=Fs20TVaporEnvelope.FlowCloud(water,chord,drive,(j%3==0?.89f:1.28f)*band.MidGain);
                            float a=loaded ? Fs20TVaporEnvelope.Approach(band.Profile[i],target,elapsed*1.65f) :
                                Fs20TVaporEnvelope.Dissolve(band.Profile[i],elapsed,chord);
                            band.Profile[i]=a<.001f?0f:a;
                            peak=Mathf.Max(peak,band.Profile[i]);
                        }
                    }
                    band.Strength=peak;
                }
                if(band.Strength==0f && band.RenderStrength==0f)continue;
                band.RenderStrength=Mathf.Lerp(band.RenderStrength,band.Strength,blend);
                float strength=band.RenderStrength*quality;
                for(int i=0;i<16;i++)band.RenderProfile[i]=Mathf.Lerp(band.RenderProfile[i],band.Profile[i],blend);
                if(strength<(band.Emitting?.055f:.08f)){
                    if(band.Emitting)band.Sheet.Hide();
                    band.Emitting=false;
                    if(band.Strength==0f)band.RenderStrength=0f;
                    continue;
                }
                band.NoiseTransform=stream;
                band.Emitting=true;
                band.Sheet.Render(band.RenderProfile,airflow,strength,quality,dt,0,view,phase,transform);
            }
            if(sample)elapsed=0f;
        }

        private void LateUpdate()
        {
            if (Clouds == null)
                return;
            var body = Fs20TVapor.VaporBody(aircraft);
            if (body == null)
            {
                StopClouds();
                return;
            }

            if(!configured)ConfigureInstance();
            var airflow = body.velocity - (Vector3)Wind.GetValue(aircraft);
            var inverse = Quaternion.Inverse(body.rotation);
            var local = inverse * airflow;
            float alpha = -Mathf.Atan2(local.y, Mathf.Max(1, local.z)) * Mathf.Rad2Deg;
            float normalG = Vector3.Dot(aircraft.accel - Physics.gravity / 9.81f, body.rotation * Vector3.up);
            float roll = (inverse * body.angularVelocity).z;
            // The stock curve is keyed by total airspeed. Forward flow still
            // determines whether the wing is in the effective flight envelope.
            float threshold = onset != null && onset.length > 0 ? onset.Evaluate(airflow.magnitude) : 10f;
            envelope.Step(local.z, aircraft.airDensity, alpha, normalG, aircraft.radarAlt,
                aircraft.displayDetail, roll, Time.deltaTime, threshold);
            float humidity = Mathf.Clamp01(VortexConventionalPlugin.VaporHumidity / .85f);
            if(distributed){
                RenderPanels(body,airflow,local,alpha,threshold);
                return;
            }
            for (int i = 0; i < Clouds.Length; i++)
            {
                var ps = Clouds[i];
                if (ps == null)
                    continue;
                bool alive = Owners[i] != null && !Owners[i].IsDetached();
                if (!alive)
                {
                    if (ps.isPlaying || ps.particleCount != 0)
                        ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                    continue;
                }
                float strength = humidity * (LeftSide[i] ? envelope.Left : envelope.Right);
                if (strength > .015f)
                {
                    var emission = ps.emission;
                    emission.rateOverTime = strength * 80f;
                    var main = ps.main;
                    main.startColor = new Color(1, 1, 1, strength * .23f);
                    if (airflow.sqrMagnitude > 1)
                        ps.transform.rotation = Quaternion.LookRotation(-airflow, aircraft.transform.up);
                    if (!ps.gameObject.activeSelf) ps.gameObject.SetActive(true);
                    if (!ps.isPlaying)
                        ps.Play(false);
                }
                else if (ps.isPlaying)
                    ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }
        }

        private void OnDestroy()
        {
            if(bands==null)return;
            foreach(var band in bands){
                Fs20VaporDriver.Unregister(band);
                band.Sheet?.Dispose();
            }
        }

        private void OnDisable()
        {
            StopClouds();
        }

        private void StopClouds()
        {
            envelope.Reset();
            if(bands!=null)foreach(var band in bands)ResetBand(band);
            if (Clouds == null)
                return;
            foreach (var ps in Clouds)
                if (ps != null)
                    ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }
}
