using NativeMount = global::NuclearOption.SavedMission.Loadout.Mount;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace Japensou.NuclearOption.Fs20EEscort
{
    internal sealed class WingtipEcm : MonoBehaviour
    {
        internal const string Key = "JP_FS20E_WINGTIP_ECM";
        internal const string GroupName = "Wingtip rails";
        const float Range = 15000f;
        const float RcsMultiplier = .60f;
        static readonly HashSet<WingtipEcm> Emitters = new HashSet<WingtipEcm>();
        static readonly FieldInfo RadarField = AccessTools.Field(typeof(Unit), nameof(Unit.RCS));
        static readonly MethodInfo ReadRcs = AccessTools.Method(typeof(WingtipEcm), nameof(EffectiveRcs));
        static Material paintedShell;
        [SerializeField] Aircraft owner;
        [SerializeField] UnitPart fixedWingtip;
        Hardpoint hardpoint;

        internal static void Install(Harmony harmony)
        {
            var type = typeof(WingtipEcm);
            harmony.Patch(AccessTools.Method(typeof(Hardpoint), nameof(Hardpoint.SpawnMount)),
                prefix: new HarmonyMethod(type, nameof(AllowMount)),
                postfix: new HarmonyMethod(type, nameof(BindMount)));
            harmony.Patch(AccessTools.Method(typeof(LoadoutSelector), "ShowHardpoints"),
                postfix: new HarmonyMethod(type, nameof(HideFixedWingtipSelector)));
            foreach (string method in new[] {"GetRadarReturn", "EstimateDetection"})
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Aircraft), method),
                    transpiler: new HarmonyMethod(type, nameof(ReadEffectiveRcs)));
        }

        static void HideFixedWingtipSelector(Aircraft ___aircraft, List<WeaponSelector> ___weaponSelectors)
        {
            if (!___aircraft || !___aircraft.definition || ___aircraft.definition.jsonKey != Ef20gTanks.AircraftKey)
                return;
            var group = FindGroup(___aircraft);
            if (group == null) return;
            // Keep the native selector slot so presets and network loadouts retain their indices.
            int index = Array.IndexOf(___aircraft.weaponManager.hardpointSets, group);
            if (index >= 0 && index < ___weaponSelectors.Count)
                ___weaponSelectors[index].SetHidden(true);
        }

        internal static void Register(Encyclopedia catalog, AircraftDefinition definition)
        {
            if (!definition || definition.jsonKey != "JP_FS20_E") return;
            var aircraft = definition.unitPrefab.GetComponent<Aircraft>();
            var group = FindGroup(aircraft);
            if (group == null || group.hardpoints.Count != 2)
                throw new InvalidDataException("FS-20E original wingtip rails are missing.");
            if (group.weaponOptions.Any(IsWingtipEcm)) return;

            var donor = Encyclopedia.WeaponLookup["JammingPod1"];
            var mount = Instantiate(donor);
            var info = Instantiate(donor.info);
            mount.jsonKey = Key;
            mount.mountName = "Wingtip Team ECM Pair";
            mount.dontAutomaticallyAddToEncyclopedia = true;
            mount.ammo = 1;
            mount.info = info;
            mount.emptyMass = mount.mass * .5f;
            mount.mass = mount.emptyMass;
            mount.emptyCost *= .5f;
            mount.emptyDrag = mount.drag * .5f;
            mount.drag = mount.emptyDrag;
            mount.emptyRCS = mount.RCS * .5f;
            mount.RCS = mount.emptyRCS;
            info.name = Key + " info";
            info.weaponName = mount.mountName;
            info.shortName = "TEAM ECM";
            info.description = "Reduces allied aircraft radar signature by 40% within 15 km. Coverage does not stack.";
            info.weaponIcon = null;
            info.weaponPrefab = null;
            info.SetCostPerRound(0f);
            info.SetMassPerRound(0f);

            var hidden = new GameObject(Key + " template");
            hidden.SetActive(false);
            DontDestroyOnLoad(hidden);
            var root = new GameObject(Key);
            root.transform.SetParent(hidden.transform, false);
            root.AddComponent<WingtipEcm>();
            LoadGeometry(root.transform, aircraft.transform, group);
            mount.prefab = root;

            Encyclopedia.WeaponLookup.Add(Key, mount);
            catalog.weaponMounts.Add(mount);
            ((INetworkDefinition)mount).LookupIndex = catalog.IndexLookup.Count;
            catalog.IndexLookup.Add(mount);
            group.weaponOptions = group.weaponOptions.Concat(new[] { mount }).ToList();
        }

        static bool IsWingtipEcm(WeaponMount mount) => mount && mount.jsonKey == Key;

        internal static void AddFixedPair(Aircraft aircraft)
        {
            var group = FindGroup(aircraft);
            if (group == null || group.hardpoints.Count != 2)
                throw new InvalidDataException("E/F-20G wingtip anchors missing.");
            SuppressOriginalTipLights(aircraft, group);
            LoadGeometry(null, aircraft.transform, group, aircraft);
            group.weaponOptions = new List<WeaponMount> { null };
        }

        static void SuppressOriginalTipLights(Aircraft aircraft, HardpointSet group)
        {
            bool IsTipLamp(Component component) =>
                component.name.IndexOf("navLight_", StringComparison.OrdinalIgnoreCase) >= 0 &&
                group.hardpoints.Any(point => component.transform.IsChildOf(point.part.transform));

            var field = AccessTools.Field(typeof(NavLights), "navLights");
            var rendererField = AccessTools.Field(field.FieldType.GetElementType(), "renderer");
            foreach (var controller in aircraft.GetComponentsInChildren<NavLights>(true))
            {
                var entries = (Array)field.GetValue(controller);
                if (entries == null) continue;
                var kept = entries.Cast<object>().Where(entry =>
                {
                    var renderer = rendererField.GetValue(entry) as Renderer;
                    return !renderer || !IsTipLamp(renderer);
                }).ToArray();
                var retained = Array.CreateInstance(entries.GetType().GetElementType(), kept.Length);
                for (int i = 0; i < kept.Length; i++) retained.SetValue(kept[i], i);
                field.SetValue(controller, retained);
            }
            foreach (var marker in aircraft.GetComponentsInChildren<Transform>(true).Where(IsTipLamp))
            {
                foreach (var mesh in marker.GetComponentsInChildren<MeshFilter>(true)) mesh.sharedMesh = null;
                foreach (var lamp in marker.GetComponentsInChildren<Light>(true)) lamp.enabled = false;
            }
        }

        static HardpointSet FindGroup(Aircraft aircraft) =>
            aircraft.weaponManager.hardpointSets.FirstOrDefault(set => set.name == GroupName);

        static bool AllowMount(Hardpoint __instance, Aircraft __0, NativeMount __1)
        {
            if (!__0 || !__0.definition || !__1.WeaponMount) return true;
            if (__0.definition.jsonKey == Ef20gTanks.AircraftKey &&
                FindGroup(__0)?.hardpoints.Contains(__instance) == true) return false;
            return !IsWingtipEcm(__1.WeaponMount) || (__0.definition.jsonKey == "JP_FS20_E" &&
                FindGroup(__0)?.hardpoints.Contains(__instance) == true);
        }

        static void BindMount(Hardpoint __instance, Aircraft __0, NativeMount __1, GameObject __result)
        {
            if (!__result || !IsWingtipEcm(__1.WeaponMount)) return;
            var pod = __result.GetComponent<WingtipEcm>();
            pod.owner = __0;
            pod.hardpoint = __instance;
            // The rail anchor's position is evaluated in aircraft space even after a wing is reparented.
            bool right = __0.transform.InverseTransformPoint(__instance.transform.position).x > 0f;
            pod.transform.Find(right ? "Right" : "Left").gameObject.SetActive(true);
            if (pod.isActiveAndEnabled) Emitters.Add(pod);
        }

        void OnEnable()
        {
            if (owner) Emitters.Add(this);
        }

        void OnDisable() => Emitters.Remove(this);

        static IEnumerable<CodeInstruction> ReadEffectiveRcs(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var reads = code.Where(instruction => instruction.LoadsField(RadarField)).ToArray();
            if (reads.Length == 0) throw new InvalidOperationException("Native aircraft radar signature read is missing.");
            foreach (var read in reads)
            {
                read.opcode = OpCodes.Call;
                read.operand = ReadRcs;
            }
            return code;
        }

        internal static float EffectiveRcs(Unit unit)
        {
            if (!(unit is Aircraft ally) || !ally.NetworkHQ) return unit.RCS;
            foreach (var pod in Emitters)
            {
                var source = pod.owner;
                if (!source || source == ally || source.disabled || source.NetworkHQ != ally.NetworkHQ ||
                    !pod.HasAttachedEmitter()) continue;
                if ((source.transform.position - ally.transform.position).sqrMagnitude <= Range * Range)
                    return unit.RCS * RcsMultiplier;
            }
            return unit.RCS;
        }

        bool HasAttachedEmitter() => fixedWingtip
            ? !fixedWingtip.IsDetached()
            : hardpoint != null && IsWingtipEcm(hardpoint.GetMount().WeaponMount) && !hardpoint.part.IsDetached();

        static Vector3 ReadVector(BinaryReader input) =>
            new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());

        static void LoadGeometry(Transform root, Transform aircraft, HardpointSet group, Aircraft fixedOwner = null)
        {
            using (var stream = typeof(WingtipEcm).Assembly.GetManifestResourceStream("Fs20EWingtipEcm.bin"))
            using (var input = new BinaryReader(stream ?? throw new InvalidDataException("Wingtip ECM mesh missing.")))
            {
                if (input.ReadUInt32() != 0x31574546) throw new InvalidDataException("Wingtip ECM mesh version.");
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (!paintedShell)
                    paintedShell = EscortPodPlugin.LoadPaintedFinish(shader, "Fs20EWingtip", "Wingtip ECM satin gray shell", .27f);
                for (int side = -1; side <= 1; side += 2)
                {
                    var hardpoint = group.hardpoints.Single(point =>
                        Mathf.Sign(aircraft.InverseTransformPoint(point.transform.position).x) == side);
                    var anchor = hardpoint.transform;
                    var layout = new GameObject(fixedOwner ? "E/F-20G fixed ECM" : side < 0 ? "Left" : "Right").transform;
                    layout.SetParent(fixedOwner ? anchor : root, false);
                    layout.localPosition = anchor.InverseTransformPoint(aircraft.position);
                    layout.localRotation = Quaternion.Inverse(anchor.rotation) * aircraft.rotation;
                    layout.gameObject.SetActive(fixedOwner);
                    if (fixedOwner)
                    {
                        var emitter = layout.gameObject.AddComponent<WingtipEcm>();
                        emitter.owner = fixedOwner;
                        emitter.fixedWingtip = hardpoint.part;
                    }
                    int count = input.ReadInt32();
                    for (int i = 0; i < count; i++)
                    {
                        var name = Encoding.UTF8.GetString(input.ReadBytes(input.ReadByte()));
                        var rgb = ReadVector(input);
                        var color = new Color(rgb.x, rgb.y, rgb.z);
                        float metallic = input.ReadSingle();
                        float smoothness = input.ReadSingle();
                        float glow = input.ReadSingle();
                        // The painted body and dielectric cap share a continuous
                        // finish. The atlas supplies the softer tint at the nose.
                        bool paint = name.EndsWith("carcaça", StringComparison.Ordinal);
                        var material = paintedShell;
                        if (!paint)
                        {
                            material = new Material(shader) { name = name };
                            material.SetColor("_BaseColor", color);
                            material.SetFloat("_Metallic", glow > 0f ? metallic : 0f);
                            material.SetFloat("_Smoothness", glow > 0f ? smoothness : .28f);
                            if (glow > 0f)
                            {
                                material.EnableKeyword("_EMISSION");
                                material.SetColor("_EmissionColor", color * glow);
                            }
                        }
                        var vertices = new Vector3[input.ReadInt32()];
                        var indices = new int[input.ReadInt32()];
                        var normals = new Vector3[vertices.Length];
                        var uv = paint ? new Vector2[vertices.Length] : null;
                        for (int j = 0; j < vertices.Length; j++)
                        {
                            vertices[j] = ReadVector(input);
                            normals[j] = ReadVector(input);
                            // Project on the flank in the original mesh space so
                            // the fixed wingtip's enlargement keeps the panel UVs.
                            if (paint) uv[j] = new Vector2(
                                Mathf.InverseLerp(-4.07f, -1.89f, vertices[j].z),
                                Mathf.InverseLerp(-.364f, -.024f, vertices[j].y));
                            if (fixedOwner && !name.EndsWith("encaixe", StringComparison.Ordinal))
                            {
                                var vertex = vertices[j];
                                var normal = normals[j];
                                bool stretchWidth = Mathf.Abs(vertex.x) > 5.20f;
                                if (stretchWidth) vertex.x += side * (Mathf.Abs(vertex.x) - 5.20f) * .28f;
                                vertex.y = -.194f + (vertex.y + .194f) * 1.32f;
                                vertices[j] = vertex;
                                normals[j] = new Vector3(normal.x / (stretchWidth ? 1.28f : 1f), normal.y / 1.32f, normal.z).normalized;
                            }
                        }
                        for (int j = 0; j < indices.Length; j++) indices[j] = input.ReadInt32();
                        var mesh = new Mesh { name = name, vertices = vertices, normals = normals, triangles = indices };
                        if (paint)
                        {
                            mesh.uv = uv;
                            mesh.RecalculateTangents();
                        }
                        var part = new GameObject(name);
                        part.transform.SetParent(layout, false);
                        part.AddComponent<MeshFilter>().sharedMesh = mesh;
                        part.AddComponent<MeshRenderer>().sharedMaterial = material;
                    }
                }
            }
        }
    }
}
