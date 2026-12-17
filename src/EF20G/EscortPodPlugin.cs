using NativeMount = global::NuclearOption.SavedMission.Loadout.Mount;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using HarmonyLib;
using Japensou.NuclearOption.VortexConventional;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Japensou.NuclearOption.Fs20EEscort
{
    // The higher version supersedes the legacy stand-alone add-on at load time.
    [BepInPlugin("japensou.fs20e.escortpod", "FS-20 Vortex Family (E/F-20G compatibility)", VortexConventionalPlugin.ReleaseVersion)]
    [BepInDependency("fs20vortexfamily", VortexConventionalPlugin.ReleaseVersion)]
    public sealed class EscortPodPlugin : BaseUnityPlugin
    {
        public const string MountKey = "JP_FS20E_ESCORT_ECM";
        public const string GroupName = "Outer wing pylons";
        internal const string PairKey = "JP_EF20G_ESCORT_ECM_PAIR";
        const string PodName = "MJP-67";
        const int ChannelCount = 4;
        const float JammingStrength = .55f;
        const float JammingRangeMeters = 100000f;
        static readonly AccessTools.FieldRef<JammingPod, AnimationCurve> RangeFalloff =
            AccessTools.FieldRefAccess<JammingPod, AnimationCurve>("rangeFalloff");
        static readonly AccessTools.FieldRef<JammingPod, float> Power =
            AccessTools.FieldRefAccess<JammingPod,float>("power");
        static readonly AccessTools.FieldRef<JammingPod, Transform> Direction =
            AccessTools.FieldRefAccess<JammingPod,Transform>("directionTransform");
        static readonly AccessTools.FieldRef<Weapon, WeaponInfo> WeaponInfoRef =
            AccessTools.FieldRefAccess<Weapon,WeaponInfo>("info");
        static readonly AccessTools.FieldRef<Weapon, Unit> Owner =
            AccessTools.FieldRefAccess<Weapon,Unit>("attachedUnit");
        static readonly AccessTools.FieldRef<Unit, TargetDetector> Radar =
            AccessTools.FieldRefAccess<Unit,TargetDetector>("radar");
        static BepInEx.Logging.ManualLogSource log;

        internal static void Install(Harmony harmony, BepInEx.Logging.ManualLogSource logger)
        {
            log = logger;
            harmony.Patch(AccessTools.Method(typeof(JammingPod),nameof(JammingPod.Fire)),
                prefix: new HarmonyMethod(typeof(EscortPodPlugin),nameof(AllowChannel)));
            harmony.Patch(AccessTools.Method(typeof(JammingPod),nameof(JammingPod.AttachToUnit)),
                postfix: new HarmonyMethod(typeof(EscortPodPlugin),nameof(BindAircraft)));
            harmony.Patch(AccessTools.Method(typeof(Hardpoint),nameof(Hardpoint.SpawnMount)),
                prefix:new HarmonyMethod(typeof(EscortPodPlugin),nameof(AllowMount)));
            harmony.Patch(AccessTools.Method(typeof(HardpointSet),nameof(HardpointSet.SpawnMounts)),
                prefix:new HarmonyMethod(typeof(EscortPodPlugin),nameof(SpawnEscortOnRight)));
            harmony.Patch(AccessTools.Method(typeof(WeaponManager),"GetCurrentMass"),
                postfix:new HarmonyMethod(typeof(EscortPodPlugin),nameof(CorrectPayloadMass)));
            harmony.Patch(AccessTools.Method(typeof(WeaponManager),"GetCurrentValue"),
                postfix:new HarmonyMethod(typeof(EscortPodPlugin),nameof(CorrectMountedValue)));
            harmony.Patch(AccessTools.Method(typeof(WeaponChecker),"GetLoadoutFullValue"),
                postfix:new HarmonyMethod(typeof(EscortPodPlugin),nameof(CorrectLoadoutValue)));
            harmony.Patch(AccessTools.Method(typeof(WeaponChecker),nameof(WeaponChecker.GetMountCost)),
                postfix:new HarmonyMethod(typeof(EscortPodPlugin),nameof(CorrectSelectorCost)));
            WingtipEcm.Install(harmony);
            Ef20gTanks.Install(harmony);
        }

        internal static AircraftDefinition RegisterFamily(Encyclopedia catalog, AircraftDefinition e)
        {
            Register(catalog, e);
            WingtipEcm.Register(catalog, e);
            return Ef20gTanks.Register(catalog, e);
        }

        static void Register(Encyclopedia catalog, AircraftDefinition definition)
        {
            if (!definition || definition.jsonKey != "JP_FS20_E") return;
            var aircraft = definition.unitPrefab.GetComponent<Aircraft>();
            var outer = aircraft.weaponManager.hardpointSets.Single(s=>s.name==GroupName);
            if (outer.weaponOptions.Any(w=>IsEscort(w))) return;
            if (!Encyclopedia.WeaponLookup.TryGetValue("JammingPod1", out var donor) ||
                !donor || !donor.prefab || !donor.info) throw new InvalidDataException("Native Radar Jamming Pod is missing");
            if (FindRight(aircraft,outer) == null || outer.hardpoints.Count != 2)
                throw new InvalidDataException("Native outer pylons missing on FS-20E");
            var hidden = new GameObject(MountKey+" template");
            hidden.SetActive(false);
            Object.DontDestroyOnLoad(hidden);
            var root = new GameObject(MountKey);
            root.transform.SetParent(hidden.transform,false);
            var native = donor.prefab.GetComponentsInChildren<JammingPod>(true).Single();
            var nativeFalloff = RangeFalloff(native);
            // Keep the interference curve and the native HUD's range in sync.
            float rangeScale = JammingRangeMeters / nativeFalloff.keys.Last().time;
            if (rangeScale <= 0f || float.IsInfinity(rangeScale) || float.IsNaN(rangeScale))
                throw new InvalidDataException("Unexpected native jammer targeting range.");
            var falloff = new AnimationCurve(nativeFalloff.keys.Select(key =>
            {
                key.time *= rangeScale;
                key.value *= JammingStrength;
                key.inTangent *= JammingStrength / rangeScale;
                key.outTangent *= JammingStrength / rangeScale;
                return key;
            }).ToArray()) { preWrapMode = nativeFalloff.preWrapMode, postWrapMode = nativeFalloff.postWrapMode };
            var defaults = JsonUtility.ToJson(native);
            var mount = Object.Instantiate(donor);
            // Catalog readers may index Unity object names as well as JSON keys.
            mount.name = mount.jsonKey = MountKey;
            mount.mountName = PodName;
            mount.prefab = root;
            mount.dontAutomaticallyAddToEncyclopedia = true;
            // Apply the native store mass once at the pylon. The four channels are not separate stores.
            mount.emptyMass = donor.mass;
            var info = Object.Instantiate(donor.info);
            info.name = MountKey + " info";
            info.weaponName = PodName;
            info.shortName = PodName;
            info.targetRequirements.maxRange = JammingRangeMeters;
            info.description = $"The MJP-67 helps cover friendly aircraft by disrupting enemy radar tracking. Each pod can jam up to four designated radars at once. Jamming weakens with distance and fades out at {JammingRangeMeters / 1000f:0} km.";
            info.weaponPrefab = root;
            info.SetMassPerRound(0f);
            mount.info = info;

            var gear = root.AddComponent<EscortPod>();
            var channels = new JammingPod[ChannelCount];
            for (int i = 0; i < channels.Length; i++)
            {
                var channel = new GameObject("ECM channel "+(i+1));
                channel.transform.SetParent(root.transform,false);
                var targetAxis = new GameObject("Native tracking axis");
                targetAxis.transform.SetParent(channel.transform,false);
                var jammer = channel.AddComponent<JammingPod>();
                JsonUtility.FromJsonOverwrite(defaults,jammer);
                WeaponInfoRef(jammer) = info;
                Direction(jammer) = targetAxis.transform;
                // All channels share the original pod's electrical demand.
                Power(jammer) = Power(native) / ChannelCount;
                RangeFalloff(jammer) = falloff;
                channels[i] = jammer;
            }
            gear.Bind(channels, LoadGeometry(root.transform));

            Encyclopedia.WeaponLookup.Add(MountKey,mount);
            catalog.weaponMounts.Add(mount);
            ((INetworkDefinition)mount).LookupIndex = catalog.IndexLookup.Count;
            catalog.IndexLookup.Add(mount);
            outer.weaponOptions = outer.weaponOptions.Concat(new[]{mount}).ToList();
            log.LogInfo("Escort ECM Pod registered on the FS-20E original right outer pylon with four native channels.");
        }

        static bool AllowChannel(JammingPod __instance)
        {
            var pod = __instance.GetComponentInParent<EscortPod>();
            if (!pod) return true;
            var target = __instance.GetTarget();
            var owner = Owner(__instance);
            var hq = owner ? owner.NetworkHQ : null;
            if (!target || !Radar(target) || !hq || target.NetworkHQ == hq || !hq.IsTargetBeingTracked(target))
            {
                __instance.enabled = false;
                return false;
            }
            var station = (owner as Aircraft)?.weaponStations.FirstOrDefault(s => s.Weapons.Contains(__instance));
            var channels = station == null ? pod.Channels : station.Weapons.OfType<JammingPod>();
            foreach (var channel in channels)
            {
                if (channel == __instance) return true;
                if (channel && channel.GetTarget() == target) break;
            }
            __instance.enabled = false;
            return false;
        }

        static void BindAircraft(JammingPod __instance, Unit __0)
        {
            var pod = __instance.GetComponentInParent<EscortPod>();
            if (pod) pod.SetAircraft(__0 as Aircraft);
        }

        static bool IsEscort(WeaponMount mount) => mount && mount.jsonKey==MountKey;

        static Hardpoint FindRight(Aircraft aircraft, HardpointSet group) =>
            group?.hardpoints.FirstOrDefault(p=>p.transform && aircraft.transform.InverseTransformPoint(p.transform.position).x>0);

        static Hardpoint OriginalRight(Aircraft aircraft)
        {
            if (!aircraft || !aircraft.definition || aircraft.definition.jsonKey != "JP_FS20_E") return null;
            return FindRight(aircraft,aircraft.weaponManager?.hardpointSets?.FirstOrDefault(g=>g.name==GroupName));
        }

        internal static WeaponMount BuildPair(Aircraft aircraft)
        {
            var outer = aircraft.weaponManager.hardpointSets.Single(group => group.name == GroupName);
            var single = outer.weaponOptions.Single(IsEscort);
            // The native set handles mounting and accounting for the pair.
            var pair = Object.Instantiate(single);
            pair.name = pair.jsonKey = PairKey;
            pair.mountName = PodName;
            outer.weaponOptions = outer.weaponOptions.Select(option => IsEscort(option) ? pair : option).ToList();
            return pair;
        }

        static bool AllowMount(Hardpoint __instance,Aircraft __0,NativeMount __1)
        {
            if (__1.WeaponMount && __1.WeaponMount.jsonKey == PairKey)
                return __0 && __0.definition && __0.definition.jsonKey == Ef20gTanks.AircraftKey &&
                    __0.weaponManager.hardpointSets.Any(group => group.name == GroupName && group.hardpoints.Contains(__instance));
            return !IsEscort(__1.WeaponMount) || ReferenceEquals(OriginalRight(__0), __instance);
        }

        static bool SpawnEscortOnRight(HardpointSet __instance,Aircraft __0,NativeMount __1)
        {
            if (!IsEscort(__1.WeaponMount)) return true;
            var right=OriginalRight(__0);
            if (right==null || !__instance.hardpoints.Contains(right)) return false;
            // The selector keeps the paired original group. Only the escort load
            // uses the right station; the left pylon stays in its native empty state.
            __instance.mount=__1;
            foreach (var point in __instance.hardpoints)
            {
                if (ReferenceEquals(point,right))
                    point.ShowPylon(point.SpawnMount(__0,__1,__instance));
                else
                    point.ShowPylon(false);
            }
            return false;
        }

        static float FullCost(WeaponMount mount) =>
            mount.emptyCost + (mount.info ? mount.info.costPerRound*mount.ammo : 0f);

        // The UI normally bills two stores on this group. Escort mounts only one.
        static HardpointSet MountedEscort(WeaponManager manager) =>
            manager.hardpointSets.FirstOrDefault(group=>IsEscort(group.mount.WeaponMount));

        static void CorrectPayloadMass(WeaponManager __instance,ref float __result)
        {
            var group=MountedEscort(__instance);
            if (group!=null) __result-=(group.hardpoints.Count-1)*group.mount.WeaponMount.emptyMass;
        }

        static void CorrectMountedValue(WeaponManager __instance,ref float __result)
        {
            var group=MountedEscort(__instance);
            if (group!=null) __result-=(group.hardpoints.Count-1)*group.mount.WeaponMount.emptyCost;
        }

        static void CorrectLoadoutValue(WeaponManager __0,bool __1,ref float __result)
        {
            var load=__0.GetCurrentLoadout();
            if (load?.mounts==null) return;
            for (int i=0;i<__0.hardpointSets.Length && i<load.mounts.Count;i++)
            {
                var mount=load.mounts[i].WeaponMount;
                if (IsEscort(mount) && mount.info && (__1 || !mount.info.cargo))
                    __result-=(__0.hardpointSets[i].hardpoints.Count-1)*FullCost(mount);
            }
        }

        static void CorrectSelectorCost(WeaponMount __0,ref float __result)
        {
            if (IsEscort(__0)) __result=FullCost(__0);
        }

        static Vector3 Vector(BinaryReader reader) =>
            new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());

        static Transform LoadGeometry(Transform mount)
        {
            using (var source = typeof(EscortPod).Assembly.GetManifestResourceStream("Fs20EEscortPod.bin"))
            using (var reader = new BinaryReader(source ?? throw new InvalidDataException("Escort pod mesh missing")))
            {
                if (reader.ReadUInt32() != 0x324D4345) throw new InvalidDataException("Escort pod mesh version");
                var pivot = new GameObject("Wind-driven nose rotor").transform;
                pivot.SetParent(mount,false);
                pivot.localPosition = Vector(reader);
                int count = reader.ReadInt32();
                if (count < 2 || count > 32) throw new InvalidDataException("Escort pod material count");
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (!shader) throw new InvalidDataException("Native lit shader unavailable");
                var finish = LoadPaintedFinish(shader, "Fs20EEscortPod", "MJP-67 painted fairing", .36f);
                for (int i=0;i<count;i++)
                {
                    bool moving = reader.ReadBoolean();
                    var color = Vector(reader);
                    float metal=reader.ReadSingle(), smoothness=reader.ReadSingle();
                    int vertices=reader.ReadInt32(), indices=reader.ReadInt32();
                    if (vertices<3 || vertices>65535 || indices<3 || indices%3!=0 || indices>400000)
                        throw new InvalidDataException("Escort pod mesh length");
                    var positions=new Vector3[vertices];
                    var normals=new Vector3[vertices];
                    var uv=new Vector2[vertices];
                    for(int v=0;v<vertices;v++)
                    {
                        positions[v]=Vector(reader);
                        normals[v]=Vector(reader);
                        uv[v]=new Vector2(reader.ReadSingle(),reader.ReadSingle());
                    }
                    var triangles=new int[indices];
                    for(int t=0;t<indices;t++)
                    {
                        triangles[t]=reader.ReadInt32();
                        if(triangles[t]<0 || triangles[t]>=vertices) throw new InvalidDataException("Escort pod mesh index");
                    }
                    var mesh = new Mesh {name="Escort ECM surface "+i,vertices=positions,normals=normals,uv=uv,triangles=triangles};
                    mesh.RecalculateBounds();
                    var part = new GameObject(mesh.name);
                    part.transform.SetParent(moving ? pivot : mount,false);
                    part.AddComponent<MeshFilter>().sharedMesh=mesh;
                    // Surface 1 is the painted shell in the ECM2 export. The
                    // antenna inserts and turbine retain separate finishes.
                    var material = finish;
                    if (i == 1) mesh.RecalculateTangents();
                    else
                    {
                        material = new Material(shader) { name = mesh.name };
                        material.SetColor("_BaseColor", new Color(color.x, color.y, color.z));
                        material.SetFloat("_Metallic", i == 4 || moving ? metal : 0f);
                        material.SetFloat("_Smoothness", i == 4 || moving ? smoothness * .72f : .28f);
                    }
                    part.AddComponent<MeshRenderer>().sharedMaterial=material;
                }
                if (source.Position != source.Length) throw new InvalidDataException("Trailing escort pod mesh data");
                return pivot;
            }
        }

        internal static Material LoadPaintedFinish(Shader shader, string prefix, string name, float normalStrength)
        {
            var material = new Material(shader) { name = name };
            material.SetTexture("_BaseMap", LoadPaint(prefix + "Paint.png", name));
            material.SetTexture("_BumpMap", LoadPaint(prefix + "Normal.png", name + " normal", linear: true));
            material.SetTexture("_MetallicGlossMap", LoadPaint(prefix + "Surface.png", name + " surface", linear: true));
            material.SetFloat("_Smoothness", 1f);
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_BumpScale", normalStrength);
            material.EnableKeyword("_NORMALMAP");
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            return material;
        }

        internal static Texture2D LoadPaint(string resource, string name, bool linear = false)
        {
            using (var source=typeof(EscortPod).Assembly.GetManifestResourceStream(resource))
            using (var data=new MemoryStream())
            {
                if (source==null) throw new InvalidDataException("Missing paint texture: " + resource);
                source.CopyTo(data);
                var texture=new Texture2D(2,2,TextureFormat.RGB24,true,linear) {
                    name=name, filterMode=FilterMode.Trilinear, anisoLevel=4,
                    wrapModeU=TextureWrapMode.Clamp, wrapModeV=TextureWrapMode.Repeat
                };
                if (!texture.LoadImage(data.ToArray(),true))
                    throw new InvalidDataException("Invalid paint texture: " + resource);
                return texture;
            }
        }
    }

    public sealed class EscortPod : MonoBehaviour
    {
        [SerializeField] JammingPod[] channels;
        [SerializeField] Transform rotor;
        Aircraft aircraft;
        float rpm, angle;
        public IReadOnlyList<JammingPod> Channels => channels;
        public float RotorRpm => rpm;
        public Transform Rotor => rotor;

        internal void Bind(JammingPod[] emitters, Transform turbine)
        {
            channels=emitters;
            rotor=turbine;
        }

        internal void SetAircraft(Aircraft owner) => aircraft=owner;

        public static float RotorDemand(Vector3 airRelativeVelocity, Vector3 forward) =>
            Mathf.Clamp((Vector3.Dot(airRelativeVelocity,forward)-3f)*17f,0f,3000f);

        void LateUpdate()
        {
            if(!aircraft || !aircraft.rb || !rotor) return;
            var flow=aircraft.rb.GetPointVelocity(rotor.position)-aircraft.GetWindVelocity();
            var demand=RotorDemand(flow,transform.forward);
            rpm=Mathf.MoveTowards(rpm,demand,Time.deltaTime*(demand>rpm ? 1450f : 1050f));
            angle=Mathf.Repeat(angle+rpm*6f*Time.deltaTime,360f);
            rotor.localRotation=Quaternion.AngleAxis(angle,Vector3.forward);
        }
    }
}
