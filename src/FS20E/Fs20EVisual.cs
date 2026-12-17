using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

public static class Fs20EVisual
{
    const string SourceHash = "d59088aabb13454493c4330cc28ffa1681b415619bde9dccd56a593b3afa4510";
    static readonly FieldInfo Damage = AccessTools.Field(typeof(UnitPart), "damageMaterial");

    static string Label(BinaryReader r)
    {
        int length = r.ReadInt32();
        if (length < 0 || length > 2048) throw new InvalidDataException("FS-20E label length");
        return Encoding.UTF8.GetString(r.ReadBytes(length));
    }
    static Vector3 Vector(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
    static int Count(BinaryReader r, int max)
    {
        int n = r.ReadInt32();
        if (n < 0 || n > max) throw new InvalidDataException("Invalid FS-20E payload size");
        return n;
    }
    static string Clean(string name) => name.Replace(" (Instance)", "").Trim();
    static Transform Child(Transform parent, string name)
    {
        var go = new GameObject(name);
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        return go.transform;
    }
    static Transform Anchor(Transform parent, Transform root, string name, Vector3 position)
    {
        var tr = Child(parent,name);
        tr.position = root.TransformPoint(position);
        tr.rotation = root.rotation;
        return tr;
    }
    static Transform Nearest(Transform root, string path)
    {
        while (path.Length != 0)
        {
            var candidate = root.Find(path);
            if (candidate) return candidate;
            int last = path.LastIndexOf('/');
            path = last < 0 ? "" : path.Substring(0, last);
        }
        return root;
    }
    static Transform Bay(Transform root, string side, Vector3 position)
    {
        var parent = root.Find("weaponBay_"+side);
        var door = parent.GetComponentsInChildren<BayDoor>(true).Single(d=>d.name=="FS20 continuous bay door");
        var frame = door.transform.parent;
        frame.position = root.TransformPoint(position);
        frame.rotation = root.rotation;
        door.transform.localPosition = Vector3.zero;
        door.transform.localRotation = Quaternion.identity;
        AccessTools.Field(typeof(BayDoor),"hingeAngle").SetValue(door,side=="L" ? -90f : 90f);
        return door.transform;
    }

    static Transform Owner(Transform root, string name, string rig, Vector3 pivot, out bool useExact)
    {
        useExact = false;
        if (rig.Contains("pivo externo da baia"))
            return Bay(root,name.EndsWith("L") ? "L" : "R",pivot);
        if (rig.Contains("canard pivo"))
        {
            var side=name.EndsWith("L") ? "L" : "R";
            var tr=Anchor(Nearest(root,"liftFan/wingRoot_"+side),root,rig,pivot);
            tr.gameObject.AddComponent<Fs20ECanardVisual>().Configure(root.GetComponent<Aircraft>(),side=="L"?-1:1);
            return tr;
        }
        if (name.StartsWith("FS-20E Engine "))
        {
            string engine = name.StartsWith("FS-20E Engine L") ? "engine" : "engine_R";
            string part = name.Split('|')[1].Trim();
            var owner=root.Find(engine);
            if (!owner) throw new InvalidDataException("Missing E engine "+engine);
            if(part=="afterburner_nozzle")
            {
                var nozzle=owner.GetComponentInChildren<JetNozzle>(true);
                var effects=(Array)AccessTools.Field(typeof(JetNozzle),"afterburners").GetValue(nozzle);
                var glows=new HashSet<Renderer>();
                foreach(var effect in effects)
                {
                    glows.Add((Renderer)AccessTools.Field(effect.GetType(),"nozzleGlowRenderer").GetValue(effect));
                    var flame=(Renderer)AccessTools.Field(effect.GetType(),"flameRenderer").GetValue(effect);
                    flame.enabled=false;
                }
                var glow=glows.Single();
                if(!glow || !glow.transform.IsChildOf(owner)) throw new InvalidDataException("Invalid native glow on "+engine);
                useExact=true;
                return glow.transform;
            }
            if (rig.Contains("pivo vetoracao"))
            {
                string suffix=part.EndsWith("upper")?"U":"L";
                var hinge=owner.GetComponentsInChildren<Transform>(true).FirstOrDefault(v=>v.name=="vaneHinge_"+suffix);
                var vane=hinge ? hinge.Find(part) : null;
                var driven=(Transform[])AccessTools.Field(typeof(Turbojet),"vectoringTransforms")
                    .GetValue(owner.GetComponent<Turbojet>());
                if (!vane || !driven.Contains(vane))
                    throw new InvalidDataException("Missing driven FS-20E vane "+rig);
                // Turbojet rotates the mesh child, not vaneHinge. Align the
                // fixed bearing with the modeled pivot and reuse the driven mesh.
                hinge.position=root.TransformPoint(pivot);
                useExact=true;
                return vane;
            }
            return owner.GetComponentsInChildren<Transform>(true).FirstOrDefault(v=>v.name==part) ?? owner;
        }
        if (name=="Object") { useExact=true; return root; }
        if (name.StartsWith("/"))
        {
            string path=name.Substring(1);
            // Remaining skin along the stock door opening is fixed on the E.
            if (path.EndsWith("weaponDoor_LL") || path.EndsWith("weaponDoor_RR"))
                return Nearest(root,path.Split('/')[0]);
            var tr=root.Find(path);
            useExact=tr!=null;
            return tr ?? Nearest(root,path);
        }
        if (name.Contains("rear ejection seat"))
            return Nearest(root,"liftFan/cockpit/pilot_rear/EjectionSeat");
        if (name.Contains("canopy bow"))
            return Nearest(root,"liftFan/cockpit/canopyHinge/canopyFrame");
        if (name.Contains("seat") || name.Contains("rear ") || name.Contains("pilot ") || name.Contains("cockpit") || name.Contains("warning lenses"))
            return Nearest(root,"liftFan/cockpit");
        if (name.Contains("trem principal"))
            return Nearest(root,"gearBay_"+(name.EndsWith("L")?"L":"R"));
        if (name.Contains("canard"))
            return Nearest(root,"liftFan/wingRoot_"+(name.EndsWith("L")?"L":"R"));
        if (name.Contains("poco original") || name.Contains("tomada") || name.Contains("duto integrado"))
            return Nearest(root,"liftFan/cockpit/intake");
        return root;
    }

    static MeshRenderer Assign(Transform target, string name, bool exact, out MeshFilter filter)
    {
        var renderer = exact ? target.GetComponent<MeshRenderer>() : null;
        filter = renderer ? target.GetComponent<MeshFilter>() : null;
        if (filter) return renderer;
        var node=Child(target,"FS-20E mesh "+name);
        filter=node.gameObject.AddComponent<MeshFilter>();
        renderer=node.gameObject.AddComponent<MeshRenderer>();
        var part=target.GetComponentInParent<UnitPart>(true);
        // Keep the exhaust finish outside the fuselage paint list. The
        // exhaust renderers still follow their original engine owner.
        if(part && Damage!=null && !name.Contains(" | nozzle_vane_") && !name.Contains(" | swivelDuct3"))
        {
            var state=(DamageMaterial)Damage.GetValue(part);
            if(state==null)return renderer;
            var list=new List<Renderer>(state.renderers ?? new List<Renderer>());
            if(list.Count==0 && part.GetComponent<Renderer>()) list.Add(part.GetComponent<Renderer>());
            list.Add(renderer); state.renderers=list;
            var indices=state.indices ?? new byte[0];
            Array.Resize(ref indices,list.Count); state.indices=indices;
            Damage.SetValue(part,state);
        }
        return renderer;
    }
    static Dictionary<string,Material> Materials(BinaryReader r, Transform root)
    {
        int n=Count(r,128); var textures=new Texture2D[n];
        for(int i=0;i<n;i++)
        {
            string label=Label(r); bool linear=Count(r,1)!=0; int size=Count(r,33554432);
            var tex=new Texture2D(2,2,TextureFormat.RGBA32,true,linear) { name=label, anisoLevel=4, wrapMode=TextureWrapMode.Repeat };
            if(!ImageConversion.LoadImage(tex,r.ReadBytes(size),true)) throw new InvalidDataException("Bad FS-20E image "+label);
            textures[i]=tex;
        }
        var bank=new Dictionary<string,Material>(StringComparer.OrdinalIgnoreCase);
        foreach(var mat in root.GetComponentsInChildren<Renderer>(true).SelectMany(o=>o.sharedMaterials)
                    .Concat(Resources.FindObjectsOfTypeAll<Material>()))
            if(mat && !bank.ContainsKey(Clean(mat.name))) bank.Add(Clean(mat.name),mat);
        // The authored cockpit uses the pre-0.35 material key. Bind it to
        // the donor's actual inner glass before the generic opaque fallback.
        var innerGlass = root.GetComponentsInChildren<MeshRenderer>(true)
            .FirstOrDefault(m => m.name == "canopy_int");
        if (!innerGlass || !innerGlass.sharedMaterial)
            throw new InvalidDataException("Missing Vortex interior canopy glass");
        bank["smallFighter1_canopy_int"] = innerGlass.sharedMaterial;
        var result=new Dictionary<string,Material>();
        int count=Count(r,256);
        for(int i=0;i<count;i++)
        {
            string label=Label(r), alias=Label(r);
            int image=r.ReadInt32();
            var tint=new Color(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
            bool localFinish=Count(r,1)!=0;
            Material native;
            if(!bank.TryGetValue(alias,out native) && !bank.TryGetValue("FS20 CTOL paint "+alias,out native))
            {
                native=bank.Values.FirstOrDefault(m=>Clean(m.name).EndsWith(alias,StringComparison.OrdinalIgnoreCase));
                if(!native && !bank.TryGetValue("aircraft_structure",out native))
                    throw new InvalidDataException("No native material for "+label);
            }
            if(label=="FS20E | stock upper vane" || label=="FS20E | stock lower vane" || label=="FS20E | stock exhaust lip")
            {
                // Bind the actual stock Vortex material and its atlas, even if
                // another FS-20 variant has its own copy of the same shader.
                if (!Encyclopedia.Lookup.TryGetValue("SmallFighter1", out var definition) ||
                    !(definition is AircraftDefinition stock) || !stock.unitPrefab)
                    throw new InvalidDataException("Missing stock FS-20 exhaust donor");
                var part = label=="FS20E | stock exhaust lip" ? "swivelDuct3" :
                    (label.Contains("upper") ? "nozzle_vane_upper" : "nozzle_vane_lower");
                var finish = stock.unitPrefab.GetComponentsInChildren<MeshRenderer>(true).Single(v => v.name==part).sharedMaterial;
                native = new Material(finish) { name=label };
            }
            else if(label=="Fighter1_nozzle_glow")
            {
                // The hangar does not step JetNozzle.Thrust. Start the native
                // emission cold on the E before the first live throttle update.
                native=new Material(native) { name=label+" FS-20E" };
                native.SetColor("_EmissionColor",Color.black);
            }
            else if(image>=0 || tint!=Color.white || localFinish)
            {
                native=new Material(native) { name="FS-20E "+label };
                if(image>=0)
                {
                    if(image>=textures.Length) throw new InvalidDataException(label);
                    foreach(string key in new[]{"_Basecolor","_BaseMap","_MainTex","_Livery"})
                        if(native.HasProperty(key)) native.SetTexture(key,textures[image]);
                }
                foreach(string key in new[]{"_BaseColor","_Color"})
                    if(native.HasProperty(key)) native.SetColor(key,tint);
                if(localFinish)
                {
                    if(native.shader.name!="Universal Render Pipeline/Lit") throw new InvalidDataException("Unexpected finish shader: "+label);
                    if(image<0) {native.SetTexture("_BaseMap",null);native.SetTexture("_MainTex",null);}
                    // The Blender charts have their own finish maps. Donor atlas
                    // relief and alpha cutout must never be sampled in tile UVs.
                    ReadFinishMap(r,textures,native,"_BumpMap","_NORMALMAP");
                    ReadFinishMap(r,textures,native,"_MetallicGlossMap","_METALLICSPECGLOSSMAP");
                    ReadFinishMap(r,textures,native,"_OcclusionMap","_OCCLUSIONMAP");
                    native.SetFloat("_BumpScale",r.ReadSingle());
                    native.SetFloat("_Metallic",r.ReadSingle());
                    native.SetFloat("_Smoothness",r.ReadSingle());
                    native.SetFloat("_OcclusionStrength",r.ReadSingle());
                    native.SetFloat("_AlphaClip",0); native.DisableKeyword("_ALPHATEST_ON");
                    native.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
                    native.SetOverrideTag("RenderType","Opaque"); native.renderQueue=(int)RenderQueue.Geometry;
                }
            }
            result.Add(label,native);
        }
        return result;
    }

    static void ReadFinishMap(BinaryReader reader,Texture2D[] textures,Material material,string property,string keyword)
    {
        int index=reader.ReadInt32();
        if(index < -1 || index>=textures.Length) throw new InvalidDataException("FS-20E surface map "+property);
        material.SetTexture(property,index>=0?textures[index]:null);
        if(index>=0) material.EnableKeyword(keyword);
        else material.DisableKeyword(keyword);
    }

    static bool DonorMesh(MeshFilter filter, Transform root)
    {
        string name=filter.name;
        if(name.StartsWith("FS20 ") || name.StartsWith("Native skin ") || name.StartsWith("FS-20A ")) return true;
        if(name=="liftFan_blades" || name=="cockpit_int" || name=="cockpit_int_simple" || name=="warningLights" ||
           name=="canopy_int" || name=="canopyFrame_int" || name=="nozzle_vane_upper" || name=="nozzle_vane_lower" ||
           name=="tail_L" || name=="tail_R" || name=="swivelDuct1" || name=="swivelDuct2" ||
           name=="swivelDuct3" || name=="afterburner_nozzle" || name=="weaponDoor_R" || name=="weaponDoor_L" ||
           name=="weaponDoor_RR" || name=="weaponDoor_LL") return true;
        if(name.IndexOf("LOD1",StringComparison.OrdinalIgnoreCase)>=0 || name.IndexOf("LOD2",StringComparison.OrdinalIgnoreCase)>=0) return true;
        // The engine-cloning step can leave both donor engine casings.
        if(name=="engine_R" || ((name=="nozzle" || name=="nozzle_retractPanel") &&
            root.Find("engine_R") && filter.transform.IsChildOf(root.Find("engine_R"))) ||
            name=="EjectionSeat" && filter.transform.IsChildOf(Nearest(root,"liftFan/cockpit/pilot_rear"))) return true;
        return false;
    }

    static void ReadMesh(BinaryReader r, Transform root, string name, MeshFilter filter,
                         MeshRenderer renderer, Dictionary<string,Material> materials, Material finRootFinish)
    {
        Matrix4x4 map=filter.transform.worldToLocalMatrix*root.localToWorldMatrix;
        var normalMap=map.inverse.transpose;
        int nv=Count(r,500000);
        var vert=new Vector3[nv];var normal=new Vector3[nv];var uv=new Vector2[nv];var colors=new Color32[nv];
        for(int k=0;k<nv;k++)
        {
            vert[k]=map.MultiplyPoint3x4(Vector(r)); normal[k]=normalMap.MultiplyVector(Vector(r)).normalized;
            uv[k]=new Vector2(r.ReadSingle(),r.ReadSingle()); colors[k]=new Color32(255,255,255,255);
        }
        var mesh=new Mesh { name="FS-20E "+name,indexFormat=nv>65535?IndexFormat.UInt32:IndexFormat.UInt16 };
        mesh.vertices=vert;mesh.normals=normal;mesh.uv=uv;mesh.colors32=colors;
        int sm=Count(r,64);mesh.subMeshCount=sm;var mats=new Material[sm];
        for(int j=0;j<sm;j++)
        {
            var label=Label(r);
            mats[j]=finRootFinish && label=="honeycomb" ? finRootFinish : materials[label];
            int ni=Count(r,3000000);var tri=new int[ni];
            for(int k=0;k<ni;k++)tri[k]=r.ReadInt32();
            mesh.SetTriangles(tri,j,false);
        }
        mesh.RecalculateTangents();mesh.RecalculateBounds();
        filter.sharedMesh=mesh;renderer.sharedMaterials=mats;
    }

    static void FitExhaustFlame(Transform root, MeshFilter glow)
    {
        var nozzle = glow.GetComponentInParent<JetNozzle>(true);
        var stages = (Array)AccessTools.Field(typeof(JetNozzle), "afterburners").GetValue(nozzle);
        var flames = stages.Cast<object>().Select(stage => (Renderer)AccessTools.Field(stage.GetType(), "flameRenderer")
            .GetValue(stage)).Distinct();
        var glowPoints = glow.sharedMesh.vertices.Select(p=>root.InverseTransformPoint(glow.transform.TransformPoint(p))).ToArray();
        var throat = new Bounds(glowPoints[0], Vector3.zero);
        foreach (var point in glowPoints) throat.Encapsulate(point);
        foreach (var flame in flames)
        {
            var parent = flame.transform.parent;
            if (Vector3.Dot(root.forward,parent.forward) < .999f ||
                Vector3.Dot(root.up,parent.up) < .999f ||
                Vector3.Dot(root.forward,flame.transform.forward) < .999f)
                throw new InvalidDataException("FS-20E flame rest orientation");
            var bounds = flame.localBounds;
            float front = root.InverseTransformPoint(flame.transform.TransformPoint(bounds.max)).z;
            float aft = root.InverseTransformPoint(flame.transform.TransformPoint(bounds.min)).z;
            float join = throat.min.z + .10f;
            if (join <= aft || front <= join) throw new InvalidDataException("FS-20E flame rest geometry");
            float length = (join-aft)/(front-aft);
            const float width = .64f;
            var offset = new Vector3(throat.center.x*(1f-width), throat.center.y*(1f-width), aft*(1f-length));
            var scale = new Vector3(width,width,length);
            // JetNozzle animates the renderer's local scale, so the fit lives
            // on a visual parent that travels with the native thrust pivot.
            var pivot = root.InverseTransformPoint(parent.position);
            var fit = Child(parent,"FS-20E fitted plume");
            fit.localPosition = parent.InverseTransformPoint(root.TransformPoint(Vector3.Scale(pivot,scale)+offset));
            fit.localScale = scale;
            flame.transform.SetParent(fit,false);
        }
    }

    static bool SharedVisibleRenderer(string name)
    {
        // The game switches these exact renderers for the hardpoints and MFD.
        // Separate far meshes would ignore the current native visibility state.
        string part = name.Substring(name.LastIndexOf('/') + 1);
        return part == "pylon_L" || part == "pylon_R" || part == "pylon_LL" || part == "pylon_RR" ||
            name.EndsWith(" | rear display faces", StringComparison.Ordinal) ||
            name.StartsWith("FS-20E | apoio fixo trem principal", StringComparison.Ordinal) ||
            name.StartsWith("FS-20E | eixo fixo trem principal", StringComparison.Ordinal) ||
            name == "FS-20E | compartimento weapons bay" || name == "FS-20A | poco original do nariz" ||
            name == "FS-20E | vedacao fixa tomada-baia";
    }

    static bool TandemCabin(string name)
    {
        return name.Contains("tandem cockpit") || name.Contains("panel and controls") ||
            name.Contains("warning lenses") || name.Contains("rear display faces") ||
            name.Contains("rear stick") || name.Contains("rear throttle") || name.Contains("seat runner") ||
            name.Contains("intermediate canopy bow");
    }

    static Renderer CabinLayer(string name, MeshFilter source, ICollection<Renderer> interior, ICollection<Renderer> exterior,
                           Transform nativeDeck)
    {
        var owner=Child(source.transform,"FS-20E cockpit camera "+name);
        owner.gameObject.layer=nativeDeck.gameObject.layer;
        owner.gameObject.AddComponent<MeshFilter>().sharedMesh=source.sharedMesh;
        var worldRenderer=source.GetComponent<MeshRenderer>();
        var cameraRenderer=owner.gameObject.AddComponent<MeshRenderer>();
        cameraRenderer.sharedMaterials=worldRenderer.sharedMaterials;
        cameraRenderer.shadowCastingMode=ShadowCastingMode.Off;
        cameraRenderer.receiveShadows=false;
        cameraRenderer.enabled=false;
        interior.Add(cameraRenderer);
        exterior.Add(worldRenderer);
        return cameraRenderer;
    }

    static Material ShelteredIntakeFinish(Material source, string name, Color tint)
    {
        var material = new Material(source) { name = name };
        // The sky reflection makes the recessed ducts look illuminated. Use
        // dark oxide on the lining and keep the native normal and shadow maps.
        material.SetColor("_BaseColor", tint);
        material.SetColor("_Color", tint);
        material.SetTexture("_MetallicGlossMap", null);
        material.DisableKeyword("_METALLICSPECGLOSSMAP");
        material.SetFloat("_Metallic", 0f);
        material.SetFloat("_Smoothness", .05f);
        material.SetFloat("_EnvironmentReflections", 0f);
        material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        material.SetFloat("_SpecularHighlights", 0f);
        material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
        material.SetColor("_EmissionColor", Color.black);
        material.DisableKeyword("_EMISSION");
        material.SetFloat("_ReceiveShadows", 1f);
        material.DisableKeyword("_RECEIVE_SHADOWS_OFF");
        material.SetShaderPassEnabled("ShadowCaster", true);
        return material;
    }

    static void BindIntakeShadows(string name, MeshRenderer renderer, Material ductFinish, Material returnFinish)
    {
        if (name == "FS-20E | duto integrado L" || name == "FS-20E | duto integrado R")
            renderer.sharedMaterial = ductFinish;
        else if (name == "FS-20E | retorno dos dutos da tomada")
            renderer.sharedMaterial = returnFinish;
        else if (name != "/liftFan/cockpit/intake" && name != "FS-20E | pele externa da tomada")
            return;
        // The lining and lip are single-surface meshes. Keep their visible
        // winding and let both sides block light through the closed duct wall.
        renderer.shadowCastingMode = ShadowCastingMode.TwoSided;
        renderer.receiveShadows = true;
    }

    public static void Apply(GameObject aircraft)
    {
        var root=aircraft.transform;
        var original=root.GetComponentsInChildren<MeshFilter>(true);
        var applied=new HashSet<MeshFilter>();
        var gearNodes=new Dictionary<string,Transform>();
        var draws=new Dictionary<Transform,List<Renderer>[]>();
        var craft=aircraft.GetComponent<Aircraft>();
        var innerField=AccessTools.Field(typeof(Aircraft),"cockpitRenderers");
        var outerField=AccessTools.Field(typeof(Aircraft),"exteriorRenderers");
        var inner=new HashSet<Renderer>((Renderer[])innerField.GetValue(craft));
        var outer=new HashSet<Renderer>((Renderer[])outerField.GetValue(craft));
        var warningLenses = new List<Renderer>();
        var nativeDeck=root.Find("liftFan/cockpit/cockpit_int");
        using(var stream=typeof(Fs20EVisual).Assembly.GetManifestResourceStream("Fs20EVisual.bin"))
        using(var r=new BinaryReader(stream ?? throw new FileNotFoundException("Fs20EVisual.bin")))
        {
            if(Encoding.ASCII.GetString(r.ReadBytes(4))!="F20E" || r.ReadInt32()!=3 || Label(r)!=SourceHash)
                throw new InvalidDataException("FS-20E visual revision");
            var materials=Materials(r,root);
            var ductFinish = ShelteredIntakeFinish(materials["FS20E | revestimento interno dos dutos"], "FS-20E shaded internal duct", new Color(.27f, .23f, .18f, 1f));
            materials["FS20E | revestimento interno dos dutos"] = ductFinish;
            var returnFinish = ShelteredIntakeFinish(materials["FS20E | acabamento dutos | UV Native paint atlas"],
                "FS-20E upper intake return", new Color(.42f, .4f, .34f, 1f));
            // The cap at each fin root remains visible above the exhaust.
            // Keep its native honeycomb detail without the glossy light patch.
            var finRootFinish=new Material(materials["honeycomb"]) { name="FS20E | matte fin root" };
            finRootFinish.SetFloat("_SmoothnessFactor",.12f);
            finRootFinish.SetFloat("_MetallicFactor",.15f);
            const string colorMultiplier="_ColorMult";
            var multiplierType=finRootFinish.shader.GetPropertyType(finRootFinish.shader.FindPropertyIndex(colorMultiplier));
            if(multiplierType==ShaderPropertyType.Color || multiplierType==ShaderPropertyType.Vector)
            {
                var color=finRootFinish.GetVector(colorMultiplier);
                finRootFinish.SetVector(colorMultiplier,new Vector4(color.x*.38f,color.y*.38f,color.z*.38f,color.w));
            }
            else finRootFinish.SetFloat(colorMultiplier,finRootFinish.GetFloat(colorMultiplier)*.38f);
            int count=Count(r,512);
            for(int i=0;i<count;i++)
            {
                string name=Label(r), rig=Label(r);
                Vector3 pivot=Vector(r);
                bool exact;
                var owner=Owner(root,name,rig,pivot,out exact);
                if(name.Contains("/gearHinge_") || name.Contains("/gearDoorHinge_"))
                {
                    var source=exact?owner.GetComponent<MeshFilter>():null;
                    if(source) source.sharedMesh=null;
                    var fixedPart=Nearest(root,name.StartsWith("/gearBay_")?name.Split('/')[1]:"liftFan/cockpit/intake");
                    owner=Anchor(fixedPart,root,"FS-20E gear track "+name,Vector3.zero);
                    exact=false; gearNodes.Add(name,owner);
                }
                MeshFilter filter;
                var renderer=Assign(owner,name,exact,out filter);
                var primary=renderer;
                applied.Add(filter);
                int levelCount=Count(r,3);
                if(levelCount<1)throw new InvalidDataException("Empty FS-20E LOD for "+name);
                var damageOwner=owner.GetComponentInParent<UnitPart>(true);
                var lodOwner=damageOwner ? damageOwner.transform : root;
                bool finRoot=name=="/engine/tail_L/vstab_L" || name=="/engine/tail_R/vstab_R";
                if(!draws.TryGetValue(lodOwner,out var levels))
                {
                    levels=new[]{new List<Renderer>(),new List<Renderer>(),new List<Renderer>()};
                    draws.Add(lodOwner,levels);
                }
                for(int level=0;level<levelCount;level++)
                {
                    if(level>0)
                    {
                        renderer=Assign(owner,name+" LOD"+level,false,out filter);
                        applied.Add(filter);
                    }
                    ReadMesh(r,root,name+(level==0?"":" LOD"+level),filter,renderer,materials,finRoot ? finRootFinish : null);
                    BindIntakeShadows(name, renderer, ductFinish, returnFinish);
                    levels[level].Add(renderer);
                    // The native controller updates exactly one glow renderer
                    // per jet. Reuse that renderer at all three draw distances.
                    if(name.EndsWith("| afterburner_nozzle",StringComparison.Ordinal))
                    {
                        if(levelCount!=1) throw new InvalidDataException("Unexpected duplicate E glow geometry");
                        FitExhaustFlame(root,filter);
                        levels[1].Add(renderer);levels[2].Add(renderer);
                    }
                    if (levelCount == 1 && SharedVisibleRenderer(name))
                    {
                        levels[1].Add(renderer);
                        levels[2].Add(renderer);
                    }
                    if (level == 0 && TandemCabin(name))
                    {
                        var cameraRenderer = CabinLayer(name, filter, inner, outer, nativeDeck);
                        if (name.EndsWith("warning lenses", StringComparison.Ordinal))
                        {
                            warningLenses.Add(cameraRenderer);
                            warningLenses.Add(renderer);
                        }
                    }
                    if(level>0 && outer.Contains(primary))outer.Add(renderer);
                    if(level>0 && inner.Contains(primary))inner.Add(renderer);
                }
            }
            var tracks=aircraft.AddComponent<Fs20EGearVisual>();
            int total=Count(r,32); var nodes=new Transform[total];
            var positions=new Vector3[total*41];var rotations=new Quaternion[total*41];
            for(int i=0;i<total;i++)
            {
                nodes[i]=gearNodes[Label(r)];
                if(Count(r,64)!=41)throw new InvalidDataException("FS-20E gear sample count");
                var node=nodes[i]; var frame=node.parent;
                for(int k=0;k<41;k++)
                {
                    positions[i*41+k]=frame.InverseTransformPoint(root.TransformPoint(Vector(r)));
                    var rotation=new Quaternion(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                    rotations[i*41+k]=Quaternion.Inverse(frame.rotation)*root.rotation*rotation;
                }
            }
            tracks.Configure(aircraft.GetComponent<Aircraft>(),nodes,positions,rotations);
            if(stream.Position!=stream.Length)throw new InvalidDataException("Extra FS-20E visual data");
        }
        var nativeWarning = root.GetComponentInChildren<CockpitWarningLights>(true);
        var nativeLamps = (Renderer[])AccessTools.Field(typeof(CockpitWarningLights), "lightRenderers").GetValue(nativeWarning);
        foreach (var lamp in nativeLamps)
        {
            inner.Remove(lamp);
            outer.Remove(lamp);
            lamp.enabled = false;
        }
        aircraft.AddComponent<Fs20EWarningLenses>().Bind(nativeWarning, nativeLamps, warningLenses.ToArray());
        innerField.SetValue(craft,inner.ToArray());outerField.SetValue(craft,outer.ToArray());
        foreach(var filter in original)
            if(filter && !applied.Contains(filter) && DonorMesh(filter,root)) filter.sharedMesh=null;
        var rendered=new HashSet<Renderer>(applied.Select(filter=>filter.GetComponent<MeshRenderer>()));
        foreach(var group in root.GetComponentsInChildren<LODGroup>(true))
        {
            var levels=group.GetLODs();
            for(int i=0;i<levels.Length;i++)
                levels[i].renderers=levels[i].renderers.Where(v=>v && !rendered.Contains(v) &&
                    (!v.GetComponent<MeshFilter>() || v.GetComponent<MeshFilter>().sharedMesh)).ToArray();
            group.SetLODs(levels);
        }
        // One distance decision per native part follows it after damage/detach.
        // Close-only internal systems are not drawn at middle/far LOD.
        foreach(var entry in draws)
        {
            var group=Child(entry.Key,"FS-20E visual levels").gameObject.AddComponent<LODGroup>();
            group.SetLODs(new[]{new LOD(.2f,entry.Value[0].ToArray()),
                new LOD(.055f,entry.Value[1].ToArray()),new LOD(.0015f,entry.Value[2].ToArray())});
            group.localReferencePoint=group.transform.InverseTransformPoint(root.TransformPoint(Vector3.zero));
            group.size=15f;
        }
        Debug.Log("[FS-20E] Bound "+applied.Count+" LOD renderers, "+gearNodes.Count+" gear tracks and two native BayDoors.");
    }
}

public sealed class Fs20ECanardVisual : MonoBehaviour
{
    [SerializeField] Aircraft aircraft;
    [SerializeField] int side;
    [SerializeField] Quaternion rest;
    public void Configure(Aircraft craft,int sign) { aircraft=craft;side=sign;rest=transform.localRotation; }
    void LateUpdate()
    {
        if(!aircraft)return;
        var inputs=aircraft.GetInputs();
        if(inputs==null)return;
        float angle=Mathf.Clamp(15f*inputs.pitch+6f*side*inputs.roll,-15f,15f);
        transform.localRotation=rest*Quaternion.AngleAxis(-angle,Vector3.right);
    }
}

public sealed class Fs20EGearVisual : MonoBehaviour
{
    static readonly AccessTools.FieldRef<LandingGear,float> Fold = AccessTools.FieldRefAccess<LandingGear,float>("foldAmount");
    static readonly AccessTools.FieldRef<LandingGear,float> Compression = AccessTools.FieldRefAccess<LandingGear,float>("compressionDistance");
    static readonly AccessTools.FieldRef<LandingGear,float> Steering = AccessTools.FieldRefAccess<LandingGear,float>("steeringAngle");
    static readonly AccessTools.FieldRef<LandingGear,Transform[]> NativeWheels = AccessTools.FieldRefAccess<LandingGear,Transform[]>("wheels");
    static readonly AccessTools.FieldRef<LandingGear,GameObject> NativeUnsprung = AccessTools.FieldRefAccess<LandingGear,GameObject>("unsprung");
    static readonly FieldInfo Doors = AccessTools.Field(typeof(LandingGear),"gearDoors");
    static readonly FieldInfo Cast = AccessTools.Field(typeof(LandingGear),"castPoint");
    static readonly FieldInfo BumpStop = AccessTools.Field(typeof(LandingGear),"bumpStop");
    [SerializeField] Aircraft aircraft;
    [SerializeField] Transform[] nodes;
    [SerializeField] Vector3[] positions;
    [SerializeField] Quaternion[] rotations;
    [SerializeField] LandingGear[] legs;
    [SerializeField] Transform[] suspensionAxes;
    [SerializeField] Transform[] doorHinges;
    [SerializeField] Quaternion[] closedAngles;
    [SerializeField] float[] doorArcs;
    [SerializeField] bool[] unsprung;

    [SerializeField] Transform[] wheelRotors;
    [SerializeField] LandingGear[] wheelLegs;
    [SerializeField] Quaternion[] inverseWheelRest;
    [SerializeField] bool[] reverseWheelSpin;
    [SerializeField] LandingGear noseGear;
    [SerializeField] Transform noseForkSteering, noseWheelSteering;

    public void Configure(Aircraft craft,Transform[] n,Vector3[] p,Quaternion[] q)
    {
        aircraft=craft; nodes=n; positions=p; rotations=q;
        var gears=craft.GetComponentsInChildren<LandingGear>(true).ToDictionary(g=>g.name);
        legs=new LandingGear[n.Length]; suspensionAxes=new Transform[n.Length]; unsprung=new bool[n.Length];
        doorHinges=new Transform[n.Length]; closedAngles=new Quaternion[n.Length]; doorArcs=new float[n.Length];
        for(int i=0;i<n.Length;i++)
        {
            string path=n[i].name;
            var leg=legs[i]=gears[path.Contains("/gearBay_L/")?"gear_L_sprung":
                path.Contains("/gearBay_R/")?"gear_R_sprung":"gear_F"];
            unsprung[i]=path.Contains("_unsprung");
            suspensionAxes[i]=(Transform)Cast.GetValue(leg) ?? ((GameObject)BumpStop.GetValue(leg)).transform;
            if(!path.Contains("/gearDoorHinge_"))continue;
            string suffix=path.Substring(path.LastIndexOf('_'));
            var doors=(List<LandingGear.GearDoor>)Doors.GetValue(leg);
            var door=doors.Single(d=>d.transform && d.transform.name.EndsWith(suffix,StringComparison.Ordinal));
            doorHinges[i]=door.transform;
            closedAngles[i]=Quaternion.Euler(door.closedAngle);
            doorArcs[i]=Quaternion.Angle(closedAngles[i],Quaternion.Euler(door.openAngle));
            if(doorArcs[i]<.01f) throw new InvalidDataException("FS-20E native door has no travel: "+path);
        }
        ConfigureWheels(gears);
    }

    void ConfigureWheels(Dictionary<string,LandingGear> gears)
    {
        noseGear = gears["gear_F"];
        wheelRotors = new Transform[3];
        wheelLegs = new LandingGear[3];
        inverseWheelRest = new Quaternion[3];
        reverseWheelSpin = new bool[3];
        for (int i = 0; i < wheelRotors.Length; i++)
        {
            char side = "FLR"[i];
            var leg = gears[side=='F' ? "gear_F" : $"gear_{side}_sprung"];
            var source = NativeWheels(leg).Single();
            string suffix = $"/wheel_{side}";
            var track = nodes.Single(n => n.name.EndsWith(suffix,StringComparison.Ordinal));
            var mesh = track.GetComponentsInChildren<MeshFilter>(true)
                .Single(f => f.sharedMesh.name.EndsWith(suffix,StringComparison.Ordinal));
            Vector3 center = mesh.transform.TransformPoint(mesh.sharedMesh.bounds.center);
            var parent = track;
            if (leg == noseGear)
            {
                // Carry the native steering-axis offset into the authored tire's frame.
                Vector3 steeringCenter = center + NativeUnsprung(leg).transform.position - source.position;
                noseWheelSteering = WrapRenderers(track,"FS-20E nose wheel steering",steeringCenter);
                var fork = nodes.Single(n => n.name.EndsWith("/gear_F_unsprung",StringComparison.Ordinal));
                noseForkSteering = WrapRenderers(fork,"FS-20E nose fork steering",steeringCenter);
                parent = noseWheelSteering;
            }
            wheelRotors[i] = WrapRenderers(parent,$"FS-20E wheel axle {side}",center);
            wheelLegs[i] = leg;
            inverseWheelRest[i] = Quaternion.Inverse(source.localRotation);
            reverseWheelSpin[i] = Vector3.Dot(source.right,track.right) < 0f;
        }
    }

    static Transform WrapRenderers(Transform parent, string name, Vector3 position)
    {
        var children = Enumerable.Range(0,parent.childCount).Select(parent.GetChild).ToArray();
        var pivot = new GameObject(name).transform;
        pivot.gameObject.layer = parent.gameObject.layer;
        pivot.SetParent(parent,false);
        pivot.position = position;
        foreach (var child in children) child.SetParent(pivot,true);
        return pivot;
    }

    void LateUpdate()
    {
        if(!aircraft || nodes==null)return;
        // SpawnPreview calls SetGear(LockedExtended) directly. A network command
        // bit is not the current pose, even on a live leg during a transition.
        var state=aircraft.gearState;
        for(int i=0;i<nodes.Length;i++)
        {
            var node=nodes[i]; var leg=legs[i];
            if(!node || !leg)continue;
            float frame=0f;
            if(state==LandingGear.GearState.LockedRetracted)frame=40f;
            else if(state==LandingGear.GearState.Extending || state==LandingGear.GearState.Retracting)
            {
                // Authored tracks move the leg on samples 10..30, then close
                // the doors on 30..40. The native hinges supply both phases.
                if(doorHinges[i])
                {
                    float open=Quaternion.Angle(closedAngles[i],doorHinges[i].localRotation)/doorArcs[i];
                    frame=40f-10f*Mathf.Clamp01(open);
                }
                else frame=10f+20f*Mathf.Clamp01(Fold(leg));
            }
            int a=Mathf.FloorToInt(frame), b=Mathf.Min(40,a+1), offset=i*41;
            node.localPosition=Vector3.Lerp(positions[offset+a],positions[offset+b],frame-a);
            node.localRotation=Quaternion.Slerp(rotations[offset+a],rotations[offset+b],frame-a);
            if(unsprung[i] && state==LandingGear.GearState.LockedExtended)
                node.position+=suspensionAxes[i].up*Compression(leg);
        }
        if (noseGear)
        {
            // Center the caster by the point where the native gear stops checking tire contact.
            float steeringWeight = state==LandingGear.GearState.LockedExtended ? 1f : 1f-Mathf.Clamp01(Fold(noseGear)/.2f);
            var steering = Quaternion.AngleAxis(steeringWeight * Steering(noseGear),Vector3.up);
            noseWheelSteering.localRotation = steering;
            noseForkSteering.localRotation = steering;
        }
        for (int i = 0; i < wheelRotors.Length; i++)
        {
            var rotor = wheelRotors[i];
            var leg = wheelLegs[i];
            if (!rotor || !leg) continue;
            // Read the wheel on this aircraft's cloned leg.
            var source = NativeWheels(leg)[0];
            if (!source) continue;
            Quaternion spin = inverseWheelRest[i] * source.localRotation;
            rotor.localRotation = reverseWheelSpin[i] ? Quaternion.Inverse(spin) : spin;
        }
    }
}

public sealed class Fs20EWarningLenses : MonoBehaviour
{
    [SerializeField] CockpitWarningLights warning;
    [SerializeField] Renderer[] nativeLamps;
    [SerializeField] Renderer[] lenses;

    internal void Bind(CockpitWarningLights source, Renderer[] lamps, Renderer[] copies)
    {
        warning = source;
        nativeLamps = lamps;
        lenses = copies;
        LateUpdate();
    }

    void LateUpdate()
    {
        bool lit = false;
        if (warning && warning.isActiveAndEnabled)
            foreach (var lamp in nativeLamps)
                lit |= lamp && lamp.enabled;
        // The camera still owns Renderer.enabled. This gate controls only the lamp.
        foreach (var lens in lenses)
            if (lens) lens.forceRenderingOff = !lit;
    }
}