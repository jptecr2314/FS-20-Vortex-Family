using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Mirage;
using NuclearOption.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace Japensou.NuclearOption.VortexConventional
{
    // A delta on the fully configured C, including its native stores and systems.
    internal static class Fs20CHSAirframe
    {
        internal const string Key = "JP_FS20_CHS";
        internal const int Hash = 0x6A20D701;
        internal static AircraftDefinition Register(Encyclopedia encyclopedia, AircraftDefinition donor)
        {
            if (Encyclopedia.Lookup.TryGetValue(Key, out var old)) return old as AircraftDefinition ?? throw new InvalidOperationException("CHS key occupied");
            if (donor == null || donor.jsonKey != "JP_FS20_CTOL") throw new InvalidOperationException("CHS requires the completed C template");
            if (encyclopedia.IndexLookup.OfType<UnitDefinition>().Any(d => d != null && d.unitPrefab != null && d.unitPrefab.TryGetComponent<NetworkIdentity>(out var n) && n.PrefabHash == Hash))
                throw new InvalidOperationException("CHS network hash occupied");
            var holder = new GameObject("FS-20CHS templates"); holder.SetActive(false);
            if (Application.isPlaying) UnityEngine.Object.DontDestroyOnLoad(holder);
            AircraftDefinition definition = null; AircraftParameters parameters = null;
            try
            {
                var prefab = UnityEngine.Object.Instantiate(donor.unitPrefab, holder.transform, false); prefab.name = Key;
                var aircraft = prefab.GetComponent<Aircraft>();
                if (aircraft == null || prefab.GetComponent<SwivelDuctSystem>() != null) throw new InvalidOperationException("CHS donor must be conventional C");
                Fs20ExteriorPaint.PreserveSelection(prefab.transform);
                float extra = Fs20CHSGeometry.Apply(prefab.transform);
                try { Fs20TVapor.AddStabilators(prefab.transform,Key,Fs20VaporDriver.CKey); }
                catch(Exception ex) { Debug.LogWarning("FS20 stabilator mist unavailable: "+ex); }
                parameters = UnityEngine.Object.Instantiate(donor.aircraftParameters);
                parameters.airfoils = donor.aircraftParameters.airfoils; // native runtime chart IDs
                parameters.aircraftName = "FS-20CHS Vortex";
                // Do not use the C's precomputed takeoff-force grid for different geometry.
                prefab.GetComponent<Fs20TakeoffPlanner>().Variant = "CHS";
                definition = UnityEngine.Object.Instantiate(donor);
                definition.name = definition.jsonKey = Key; definition.code = "FS-20CHS"; definition.unitName = "FS-20CHS Vortex";
                definition.aircraftParameters = parameters; definition.unitPrefab = prefab;
                definition.aircraftInfo = new AircraftInfo { emptyWeight = donor.aircraftInfo.emptyWeight + extra,
                    maxSpeed = donor.aircraftInfo.maxSpeed, stallSpeed = donor.aircraftInfo.stallSpeed,
                    maxWeight = donor.aircraftInfo.maxWeight, maneuverability = donor.aircraftInfo.maneuverability };
                definition.description = "FS-20C-derived conventional Vortex with directly integrated, all-moving horizontal stabilators. Native C engine, carrier equipment, stores and 11 G flight assistance; independently damageable and detachable tails.";
                definition.mass = prefab.GetComponentsInChildren<UnitPart>(true).Sum(p => p.GetMass());
                Fs20VariantPricing.Apply(definition);
                ((Unit)aircraft).definition = definition; prefab.GetComponent<NetworkIdentity>().PrefabHash = Hash;
                prefab.SetActive(true);
                encyclopedia.aircraft.Add(definition); Encyclopedia.Lookup.Add(Key, definition);
                ((INetworkDefinition)definition).LookupIndex = encyclopedia.IndexLookup.Count; encyclopedia.IndexLookup.Add(definition);
                VortexConventionalPlugin.ReportAssetState("FS-20CHS registered: C-derived, price " + definition.value + " million; added structure " + extra.ToString("F3") + " kg; two bounded stabilators, native damage/joints and three LODs.");
                return definition;
            }
            catch
            {
                if (definition != null) { encyclopedia.aircraft.Remove(definition); encyclopedia.IndexLookup.Remove(definition); Encyclopedia.Lookup.Remove(Key); UnityEngine.Object.Destroy(definition); }
                if (parameters != null) UnityEngine.Object.Destroy(parameters);
                UnityEngine.Object.Destroy(holder); throw;
            }
        }
    }

    public sealed class Fs20CHSStabilator : MonoBehaviour
    {
        [SerializeField] internal float Side;
        internal static float Angle(float pitch, float roll, float side) =>
            (-22f * pitch + side * 8f * roll) / Mathf.Max(1f, Mathf.Abs(pitch) + 8f / 22f * Mathf.Abs(roll));
        [HarmonyPatch(typeof(ControlSurface), "UpdateJobFields")]
        internal static class Job
        {
            private static void Postfix(ControlSurface __instance, ref PtrAllocation<ControlSurfaceFields> ___JobFields)
            {
                var marker = __instance.GetComponent<Fs20CHSStabilator>();
                if (marker == null || !___JobFields.IsCreated) return;
                ref ControlSurfaceFields f = ref ___JobFields.Ref(); if (f.IsDetached) return;
                float angle = Angle(f.controlInputs.pitch, f.controlInputs.roll, marker.Side);
                f.pitchRange = 22f; f.rollRange = f.yawRange = f.currentRoll = f.currentYaw = 0f; f.flap = false;
                f.controlInputs.pitch = angle / 22f;
            }
        }
    }

    // Reuse the native Workshop/local livery gate. Only the aircraft match gains
    // donor aliases; faction checks, catalog loading and network keys stay native.
    [HarmonyPatch(typeof(LiveryMetaData),"CheckAircraft")]
    internal static class Fs20HSLiveryCompatibility
    {
        private static void Postfix(LiveryMetaData __instance,AircraftDefinition __0,ref bool __result)
        {
            if(__result||__0==null)return;
            string donor=__0.jsonKey==Fs20AHSAirframe.Key?Fs20AirframeA.Key:
                __0.jsonKey==Fs20CHSAirframe.Key?"JP_FS20_CTOL":null;
            if(donor==null)return;
            if(Encyclopedia.Lookup.TryGetValue(donor,out var parent)&&parent is AircraftDefinition parentAircraft&&__instance.CheckAircraft(parentAircraft))
                __result=true;
            else if(Encyclopedia.Lookup.TryGetValue("SmallFighter1",out var native)&&native is AircraftDefinition nativeAircraft&&__instance.CheckAircraft(nativeAircraft))
                __result=true;
        }
    }

    internal static class Fs20CHSGeometry
    {
        [Serializable] private sealed class Asset { public string sourceSha256; public int nativeDamageSchema; public Piece[] pieces; }
        [Serializable] private sealed class Piece { public string name, role, side; public Vector3 pivot; public State[] states; }
        [Serializable] private sealed class State { public float area, volume; public Vector3 volumeCenter; public Shape[] lods, interior; public Shape hull; }
        [Serializable] private sealed class Shape { public Vector3[] vertices, normals; public Vector2[] uv; public int[] triangles, slots; }
        private sealed class PaintMap
        {
            internal Vector3[] Points; internal Vector2[] Uv; internal int[] Indices, Slots;
            internal Bounds Bounds;
            internal PaintMap(Transform root, MeshFilter filter, bool skinOnly=false)
            {
                var mesh = Fs20Geometry.ReadableCopy(filter.sharedMesh);
                try {
                    Points = mesh.vertices.Select(v => root.InverseTransformPoint(filter.transform.TransformPoint(v))).ToArray(); Uv = mesh.uv;
                    var all=new List<int>();var slots=new List<int>();
                    for(int i=0;i<(skinOnly?1:mesh.subMeshCount);i++){var indices=mesh.GetTriangles(i);all.AddRange(indices);slots.AddRange(Enumerable.Repeat(i,indices.Length/3));}
                    Indices=all.ToArray();Slots=slots.ToArray();
                }
                finally { UnityEngine.Object.DestroyImmediate(mesh); }
                if (Uv.Length != Points.Length || Indices.Length == 0) throw new InvalidOperationException("CHS donor UVs unavailable: " + filter.name);
                Bounds = new Bounds(Points[0], Vector3.zero); foreach (var v in Points) Bounds.Encapsulate(v);
            }
            internal Vector2 Sample(Vector3 p)
            {
                float best = float.PositiveInfinity; Vector2 result = Vector2.zero;
                for (int i = 0; i < Indices.Length; i += 3)
                {
                    int a=Indices[i], b=Indices[i+1], c=Indices[i+2];
                    Vector3 w = ClosestBarycentric(p,Points[a],Points[b],Points[c]);
                    float d=(Points[a]*w.x+Points[b]*w.y+Points[c]*w.z-p).sqrMagnitude;
                    if(d<best){best=d;result=Uv[a]*w.x+Uv[b]*w.y+Uv[c]*w.z;}
                }
                return result;
            }
            internal int Slot(Vector3 p)
            {
                float best=float.PositiveInfinity;int result=0;
                for(int i=0;i<Indices.Length;i+=3){int a=Indices[i],b=Indices[i+1],c=Indices[i+2];var w=ClosestBarycentric(p,Points[a],Points[b],Points[c]);float d=(Points[a]*w.x+Points[b]*w.y+Points[c]*w.z-p).sqrMagnitude;if(d<best){best=d;result=Slots[i/3];}}
                return result;
            }
        }
        // Closest point in triangle, with the barycentric weights retained for UVs.
        private static Vector3 ClosestBarycentric(Vector3 p,Vector3 a,Vector3 b,Vector3 c)
        {
            var ab=b-a;var ac=c-a;var ap=p-a;float d1=Vector3.Dot(ab,ap),d2=Vector3.Dot(ac,ap);
            if(d1<=0&&d2<=0)return new Vector3(1,0,0);
            var bp=p-b;float d3=Vector3.Dot(ab,bp),d4=Vector3.Dot(ac,bp);if(d3>=0&&d4<=d3)return new Vector3(0,1,0);
            float vc=d1*d4-d3*d2;if(vc<=0&&d1>=0&&d3<=0){float v=d1/(d1-d3);return new Vector3(1-v,v,0);}
            var cp=p-c;float d5=Vector3.Dot(ab,cp),d6=Vector3.Dot(ac,cp);if(d6>=0&&d5<=d6)return new Vector3(0,0,1);
            float vb=d5*d2-d1*d6;if(vb<=0&&d2>=0&&d6<=0){float w=d2/(d2-d6);return new Vector3(1-w,0,w);}
            float va=d3*d6-d5*d4;if(va<=0&&(d4-d3)>=0&&(d5-d6)>=0){float w=(d4-d3)/((d4-d3)+(d5-d6));return new Vector3(0,1-w,w);}
            float total=va+vb+vc;if(Mathf.Abs(total)<1e-12f)return new Vector3(1,0,0);
            return new Vector3(va,vb,vc)/total;
        }
        private static Transform Child(string name,Transform parent)
        { var g=new GameObject(name){layer=parent.gameObject.layer};g.transform.SetParent(parent,false);return g.transform; }
        private static void Disintegrate(UnitPart owner,GameObject obj)
        {
            var old=(GameObject[])Fs20Tuning.Field(typeof(UnitPart),"disintegrateObjects").GetValue(owner);
            Fs20Tuning.Set(owner,"disintegrateObjects",(old??Array.Empty<GameObject>()).Concat(new[]{obj}).ToArray());
            owner.GetComponent<Fs20HSNativeDamageVisual>()?.Include(obj);
        }
        private static Mesh MeshFor(Shape shape,Transform root,Transform frame,PaintMap paint,Bounds? from=null)
        {
            var map=frame.worldToLocalMatrix*root.localToWorldMatrix;var nm=map.inverse.transpose;
            var m=new Mesh{name="FS20CHS reviewed r8",indexFormat=IndexFormat.UInt32};
            m.vertices=shape.vertices.Select(map.MultiplyPoint3x4).ToArray();
            if(paint!=null && !from.HasValue && (shape.slots==null || shape.slots.Length!=shape.triangles.Length/3))
                shape.slots=Enumerable.Range(0,shape.triangles.Length/3).Select(i=>paint.Slot((shape.vertices[shape.triangles[i*3]]+shape.vertices[shape.triangles[i*3+1]]+shape.vertices[shape.triangles[i*3+2]])/3f)).ToArray();
            if(shape.slots==null || shape.slots.Length==0)m.triangles=shape.triangles;
            else{
                m.subMeshCount=shape.slots.Max()+1;
                for(int slot=0;slot<m.subMeshCount;slot++)m.SetTriangles(Enumerable.Range(0,shape.slots.Length).Where(i=>shape.slots[i]==slot).SelectMany(i=>shape.triangles.Skip(i*3).Take(3)).ToArray(),slot);
            }
            if(shape.normals!=null && shape.normals.Length==shape.vertices.Length)m.normals=shape.normals.Select(n=>nm.MultiplyVector(n).normalized).ToArray();else m.RecalculateNormals();
            if(shape.uv!=null && shape.uv.Length==shape.vertices.Length) {m.uv=shape.uv;m.RecalculateTangents();}
            else if(paint!=null)
            {
                m.uv=shape.vertices.Select(v=>{
                    if(from.HasValue){var a=from.Value;var b=paint.Bounds;v=new Vector3(
                        b.min.x+Mathf.InverseLerp(a.min.x,a.max.x,v.x)*b.size.x,
                        b.min.y+Mathf.InverseLerp(a.min.y,a.max.y,v.y)*b.size.y,
                        b.min.z+Mathf.InverseLerp(a.min.z,a.max.z,v.z)*b.size.z);}
                    return paint.Sample(v);
                }).ToArray();shape.uv=m.uv;m.RecalculateTangents();
            }
            var colors=Enumerable.Repeat(new Color32(255,255,255,255),m.vertexCount).ToArray();m.colors32=colors;m.RecalculateBounds();return m;
        }
        private static MeshRenderer Visual(State state,Transform root,Transform target,Material[] materials,PaintMap paint,Bounds? from,UnitPart owner,bool bindPaint=false)
        {
            var renderers=new Renderer[3];
            for(int i=0;i<3;i++)
            {
                var t=Child("LOD"+i,target);t.gameObject.AddComponent<MeshFilter>().sharedMesh=MeshFor(state.lods[i],root,t,paint,from);
                var r=t.gameObject.AddComponent<MeshRenderer>();int count=t.GetComponent<MeshFilter>().sharedMesh.subMeshCount;
                r.sharedMaterials=Enumerable.Range(0,count).Select(slot=>materials[Mathf.Min(slot,materials.Length-1)]).ToArray();renderers[i]=r;
                var damage=(DamageMaterial)Fs20Tuning.Field(typeof(UnitPart),"damageMaterial").GetValue(owner);
                if((paint!=null||bindPaint)&&damage!=null){damage.renderers.Add(r);var indices=damage.indices??Array.Empty<byte>();Array.Resize(ref indices,damage.renderers.Count);damage.indices=indices;}
            }
            var group=target.gameObject.AddComponent<LODGroup>();group.SetLODs(new[]{new LOD(.1f,new[]{renderers[0]}),new LOD(.035f,new[]{renderers[1]}),new LOD(.003f,new[]{renderers[2]})});group.RecalculateBounds();
            Disintegrate(owner,target.gameObject);foreach(var renderer in renderers)Disintegrate(owner,renderer.gameObject);return (MeshRenderer)renderers[0];
        }
        // Only embedded streams and plain structs on a worker. Scene construction stays on Unity.
        private static System.Threading.Tasks.Task<Asset> chs, ahs;
        internal static void PrepareGeometry()
        {
            chs=System.Threading.Tasks.Task.Run(()=>ReadGeometry("Fs20CHS.json"));
            ahs=System.Threading.Tasks.Task.Run(()=>ReadGeometry("Fs20AHS.json"));
        }
        private static Asset ReadGeometry(string resource)
        {
            using(var s=typeof(Fs20CHSGeometry).Assembly.GetManifestResourceStream(resource))
            using(var r=new StreamReader(s??throw new InvalidOperationException("Missing horizontal stabilator geometry: "+resource)))
            using(var json=new Newtonsoft.Json.JsonTextReader(r))
                return Newtonsoft.Json.JsonSerializer.CreateDefault().Deserialize<Asset>(json);
        }
        internal static float Apply(Transform root, string resource="Fs20CHS.json", string tag="CHS")
        {
            var pending=resource=="Fs20CHS.json"?System.Threading.Interlocked.Exchange(ref chs,null):
                resource=="Fs20AHS.json"?System.Threading.Interlocked.Exchange(ref ahs,null):null;
            var asset=pending==null?ReadGeometry(resource):pending.GetAwaiter().GetResult();
            if(asset.pieces==null||asset.pieces.Length!=10||asset.sourceSha256!="41be7954e8780c3bc89525da7e9d700a96447e08509e55dd3d3007380ce09749")throw new InvalidOperationException("Unreviewed HS geometry "+resource+": pieces="+(asset.pieces==null?"null":asset.pieces.Length.ToString())+", source="+asset.sourceSha256);
            if(asset.nativeDamageSchema!=1||asset.pieces.Any(p=>p.states.Length!=1))throw new InvalidOperationException("Native HS skin resource required");
            var donor=root.GetComponentsInChildren<AeroPart>(true).First(p=>p.name=="elevator_L");
            var donors=root.GetComponentsInChildren<MeshRenderer>(true);
            var skin=donors.SelectMany(r=>r.sharedMaterials).First(m=>m!=null&&m.name.Contains("SmallFighter1_skin"));
            var metal=donors.SelectMany(r=>r.sharedMaterials).FirstOrDefault(m=>m!=null&&m.name.StartsWith("aircraft_structure",StringComparison.Ordinal))??skin;
            float total=0;
            foreach(var body in asset.pieces.Where(p=>p.role=="body"))
            {
                var target=root.Find("engine/tail_"+body.side);var owner=target.GetComponent<AeroPart>();
                var filter=target.GetComponent<MeshFilter>()??throw new InvalidOperationException("CHS body skin missing");
                var renderer=filter.GetComponent<MeshRenderer>();
                var needsProjection=body.states[0].lods.Any(l=>l.uv==null||l.uv.Length!=l.vertices.Length||l.slots==null||l.slots.Length!=l.triangles.Length/3);
                var paint=needsProjection?new PaintMap(root,filter):null;
                // Native material masks own damage; suppress overlapping donor skins only.
                var replaced=target.GetComponentsInChildren<MeshRenderer>(true).Where(r=>r.GetComponentInParent<UnitPart>(true)==owner).Cast<Renderer>().ToArray();
                filter.sharedMesh=MeshFor(body.states[0].lods[0],root,target,paint);
                foreach(var g in root.GetComponentsInChildren<LODGroup>(true))
                {
                    var ls=g.GetLODs();bool found=false;
                    for(int i=0;i<ls.Length;i++)if(ls[i].renderers.Contains(renderer)){found=true;}
                    if(!found)continue;
                    for(int i=0;i<ls.Length;i++)ls[i].renderers=ls[i].renderers.Where(r=>r==null||r.GetComponentInParent<UnitPart>(true)!=owner||r==renderer).Where(r=>r!=renderer).ToArray();
                    g.SetLODs(ls);
                }
                renderer.enabled=false;
                foreach(var legacy in target.GetComponentsInChildren<MeshRenderer>(true).Where(r=>r.GetComponentInParent<UnitPart>(true)==owner && r.name.IndexOf("LOD",StringComparison.OrdinalIgnoreCase)>=0))legacy.enabled=false;
                var shell=Child(tag+" native body skin",target);Visual(body.states[0],root,shell,renderer.sharedMaterials,paint,null,owner,true);
                var frame=Child(tag+" internal root frame",target);Visual(new State{lods=body.states[0].interior},root,frame,new[]{metal},null,null,owner);
                target.gameObject.AddComponent<Fs20HSNativeDamageVisual>().Configure(owner,root.GetComponent<Aircraft>(),new[]{shell.gameObject,frame.gameObject},shell.GetComponentsInChildren<Renderer>(true),replaced);
            }
            foreach(string side in new[]{"L","R"})
            {
                var panel=asset.pieces.Single(p=>p.role=="panel"&&p.side==side);var fixedPart=root.Find("engine/tail_"+side).GetComponent<AeroPart>();
                var ownerT=Child(tag+" stabilator "+side,fixedPart.transform);ownerT.position=root.TransformPoint(panel.pivot);ownerT.rotation=root.rotation;
                var owner=ownerT.gameObject.AddComponent<AeroPart>();owner.parentUnit=root.GetComponent<Aircraft>();
                foreach(string f in new[]{"airfoil","streamlining","wingEffectiveness","airflowChanneling","buoyancy","simplePhysics"})Fs20Tuning.Set(owner,f,Fs20Tuning.Field(typeof(AeroPart),f).GetValue(donor));
                foreach(string f in new[]{"armorProperties","hitSound","disintegrationEffects","structuralThreshold","integrityThreshold"})Fs20Tuning.Set(owner,f,Fs20Tuning.Field(typeof(UnitPart),f).GetValue(donor));
                var effects=(List<DamageEffect>)Fs20Tuning.Field(typeof(UnitPart),"damageEffects").GetValue(donor);Fs20Tuning.Set(owner,"damageEffects",effects==null?new List<DamageEffect>():new List<DamageEffect>(effects));
                var dm=(DamageMaterial)Fs20Tuning.Field(typeof(UnitPart),"damageMaterial").GetValue(donor);
                Fs20Tuning.Set(owner,"damageMaterial",new DamageMaterial{threshold=dm?.threshold??0,renderers=new List<Renderer>(),indices=Array.Empty<byte>()});
                var anchor=Child("Internal structural anchor",ownerT);anchor.position=root.TransformPoint(new Vector3(side=="L"?-1.05f:1.05f,panel.pivot.y,panel.pivot.z));
                var dj=donor.Joints.First();owner.Joints=new[]{new PartJoint{connectedPart=fixedPart,anchor=anchor,breakForce=dj.breakForce,breakTorque=dj.breakTorque,breakSound=dj.breakSound,solverIterations=12}};
                var hinge=Child("Internal hinge",ownerT);Fs20Tuning.Set(owner,"liftNormal",hinge);
                float ratio=panel.states[0].area/donor.GetWingArea();owner.mass=donor.mass*ratio;owner.SetWingArea(panel.states[0].area);owner.dragArea=donor.dragArea*ratio;
                var centroid=panel.states[0].hull.vertices.Aggregate(Vector3.zero,(a,b)=>a+b)/panel.states[0].hull.vertices.Length;
                var bounds=new Bounds(panel.states[0].hull.vertices[0],Vector3.zero);foreach(var v in panel.states[0].hull.vertices)bounds.Encapsulate(v);
                // HS paint charts are reviewed and baked offline for each surface/side.
                // Never rebuild a donor lookup or stretch another panel at spawn.
                if(panel.states.SelectMany(s=>s.lods).Any(l=>l.uv==null||l.uv.Length!=l.vertices.Length||l.uv.Any(u=>float.IsNaN(u.x)||float.IsNaN(u.y)||float.IsInfinity(u.x)||float.IsInfinity(u.y))))
                    throw new InvalidOperationException("Missing reviewed HS paint charts: "+tag+" "+side);
                PaintMap paint=null;
                var state=panel.states[0];var shell=Child("Native damage skin",hinge);
                Visual(state,root,shell,new[]{skin},null,bounds,owner,true);
                var frame=Child("Internal spar and ribs",hinge);
                Visual(new State{lods=state.interior},root,frame,new[]{metal},null,null,owner);
                var collision=Child("Native convex cell",hinge);collision.gameObject.AddComponent<Fs20TDamageProxy>().Owner=owner;
                var collider=collision.gameObject.AddComponent<MeshCollider>();collider.convex=true;collider.sharedMesh=MeshFor(state.hull,root,collision,null);
                Disintegrate(owner,collision.gameObject);
                Vector3 massMoment=centroid*owner.mass;
                foreach(var hardware in asset.pieces.Where(p=>p.side==side&&p.role!="panel"&&p.role!="body"))
                {
                    var part=hardware.role=="shaft"?owner:fixedPart;var parent=hardware.role=="shaft"?hinge:fixedPart.transform;
                    Visual(hardware.states[0],root,Child(hardware.name.Replace("FS20D","CHS"),parent),new[]{metal},null,null,part);
                    float mass=hardware.states[0].volume*7850f;
                    if(part==owner)massMoment+=hardware.states[0].volumeCenter*mass;
                    else
                    {
                        var old=(Transform)Fs20Tuning.Field(typeof(UnitPart),"centerOfMass").GetValue(part);
                        Vector3 center=old==null?part.transform.position:old.position;
                        var cg=Child("CHS bearing mass center",part.transform);
                        cg.position=(center*part.mass+root.TransformPoint(hardware.states[0].volumeCenter)*mass)/(part.mass+mass);
                        Fs20Tuning.Set(part,"centerOfMass",cg);
                    }
                    part.mass+=mass;Fs20Tuning.Set(part,"baseMass",part.mass);total+=mass;
                }
                Fs20Tuning.Set(owner,"baseMass",owner.mass);total+=donor.mass*ratio;
                var physics=Fs20TPartPhysics.Configure(owner,root.TransformPoint(massMoment/owner.mass),root.TransformPoint(centroid));
                var localBounds=new Bounds(ownerT.InverseTransformPoint(root.TransformPoint(bounds.center)),bounds.size);physics.StoreCollisionBounds(localBounds);
                ownerT.gameObject.AddComponent<Fs20HSNativeDamageVisual>().Configure(owner,root.GetComponent<Aircraft>(),new[]{hinge.gameObject},shell.GetComponentsInChildren<Renderer>(true),Array.Empty<Renderer>());
                var control=ownerT.gameObject.AddComponent<ControlSurface>();Fs20Tuning.Set(control,"attachedSurface",owner);Fs20Tuning.Set(control,"visibleMesh",hinge.gameObject);
                Fs20Tuning.Set(control,"pitchRange",-22f);Fs20Tuning.Set(control,"rollRange",side=="L"?-8f:8f);Fs20Tuning.Set(control,"servoSpeed",60f);Fs20Tuning.Set(control,"flap",false);
                ownerT.gameObject.AddComponent<Fs20CHSStabilator>().Side=side=="L"?-1f:1f;
            }
            Fs20TNativeContacts.Configure(root);
            // Private authoring bench can bake the verified native atlas projection.
            // Normal clients only consume these UVs and never write resources.
            string bake=Environment.GetEnvironmentVariable(tag=="AHS"?"FS20AHS_BAKE_ASSET":"FS20CHS_BAKE_ASSET");
            if(!Application.isPlaying && !string.IsNullOrEmpty(bake))File.WriteAllText(bake,JsonUtility.ToJson(asset));
            return total;
        }
    }
}
