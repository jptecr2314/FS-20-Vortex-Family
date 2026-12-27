using NativeMount = global::NuclearOption.SavedMission.Loadout.Mount;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Logging;
using HarmonyLib;
using JpT.NuclearOption.Aam98i;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace JpT.NuclearOption.VortexConventional
{
    internal sealed class Fs20QuadRack
    {
        internal const string Prefix = "JP_FS20_quad_";
        private static readonly string[] AircraftKeys =
        {
            "SmallFighter1", "JP_FS20_A", "JP_FS20_AHS", "JP_FS20_CTOL", "JP_FS20_CHS",
            "JP_FS20_T", "JP_FS20_NA", "JP_FS20_E", "JP_FS20_EX", "JP_EF20_G", "JP_FQ20_A", "JP_FQ20_AN"
        };
        private static readonly string[] PayloadKeys = { "AAM2", "AAM1", "AAM4", Aam98iPlugin.Key };
        private static readonly string[] Supports = { "Central adapter", "Inboard rail support", "Outboard rail support" };
        private readonly HashSet<HardpointSet> configured = new();
        private readonly Dictionary<Mesh, NativeMesh> nativeMeshes = new();
        private readonly Dictionary<string, WeaponMount> variants = new();
        private readonly Dictionary<WeaponMount, WeaponMount> donors = new();
        private readonly ManualLogSource log;
        private readonly Transform owner;
        private Transform templates;
        private static Fs20QuadRack instance;

        private Fs20QuadRack(ManualLogSource log, Transform owner)
        {
            this.log = log;
            this.owner = owner;
        }

        internal static void Install(Harmony harmony, ManualLogSource log, Transform owner)
        {
            instance = new Fs20QuadRack(log, owner);
            Fs20QuadAdapter.Install(harmony);
            var pylon = AccessTools.Inner(typeof(Hardpoint), "HardpointPylon");
            harmony.Patch(AccessTools.Method(pylon, "MatchesMount"),
                prefix: new HarmonyMethod(typeof(Fs20QuadRack), nameof(BeforePylonMatch)));
            harmony.Patch(AccessTools.Method(typeof(WeaponChecker), nameof(WeaponChecker.MountAllowedHQ)),
                postfix: new HarmonyMethod(typeof(Fs20QuadRack), nameof(AfterMountAllowedHQ)));
        }

        internal static void RegisterFamily(Encyclopedia catalog) => instance?.Register(catalog);

        private static void BeforePylonMatch(ref NativeMount __0)
        {
            if (__0.WeaponMount && instance.donors.TryGetValue(__0.WeaponMount, out var donor))
                __0 = new NativeMount(donor);
        }

        private static void AfterMountAllowedHQ(WeaponMount __0, FactionHQ __1, ref bool __result)
        {
            if (__result && __0 && instance.donors.TryGetValue(__0, out var donor))
                __result = WeaponChecker.MountAllowedHQ(donor, __1);
        }

        private void Register(Encyclopedia catalog)
        {
            if (!catalog || !Encyclopedia.WeaponLookup.TryGetValue("AAM4_double", out var donor))
                return;

            if (!templates)
            {
                var root = new GameObject("FS-20 quad rack templates");
                root.SetActive(false);
                templates = root.transform;
                templates.SetParent(owner, false);
            }

            foreach (var key in AircraftKeys)
            {
                if (!Encyclopedia.Lookup.TryGetValue(key, out var definition) || !definition.unitPrefab)
                    continue;

                var aircraft = definition.unitPrefab.GetComponent<Aircraft>();
                var sets = aircraft?.weaponManager?.hardpointSets;
                var set = sets?.FirstOrDefault(candidate => candidate?.name == "Inner wing pylons" &&
                    candidate.hardpoints.Count == 2 && candidate.weaponOptions.Contains(donor));
                if (set == null)
                    continue;

                if (!configured.Add(set))
                    continue;

                float capacity = set.weaponOptions.Where(mount => mount && !mount.missileBay).Max(mount => mount.mass);
                for (int index = 0; index < PayloadKeys.Length; index++)
                {
                    var payload = PayloadKeys[index];
                    if (!Encyclopedia.Lookup.TryGetValue(payload, out var missileDefinition))
                        continue;
                    try
                    {
                        var missile = missileDefinition.unitPrefab.GetComponent<Missile>();
                        float mass = 2 * donor.emptyMass + 4 * missile.GetWeaponInfo().massPerRound;
                        if (mass > capacity)
                            throw new InvalidOperationException("Rack exceeds native station mass capacity.");
                        if (!variants.TryGetValue(payload, out var rack))
                        {
                            rack = Create(catalog, templates, donor, missile, payload, index, mass);
                            variants.Add(payload, rack);
                            donors.Add(rack, donor);
                        }
                        if (!set.weaponOptions.Contains(rack))
                            set.weaponOptions.Add(rack);
                        log.LogInfo($"{key}: {rack.mountName} on {set.name}, {rack.mass:F0} kg per rack.");
                    }
                    catch (Exception error)
                    {
                        log.LogWarning($"{key}: cannot register {payload} quad rack: {error}");
                    }
                }
                Fs20ExtraWingStations.SyncOptionLists(sets);
            }
        }

        internal static bool IsFamilyQuad(WeaponMount mount) =>
            mount && mount.jsonKey?.StartsWith(Prefix, StringComparison.Ordinal) == true;

        internal static bool Owns(WeaponMount mount) => instance.donors.ContainsKey(mount);

        private WeaponMount Create(Encyclopedia catalog, Transform templates, WeaponMount donor, Missile missile,
            string payload, int index, float mass)
        {
            string key = Prefix + payload;
            var prefab = Object.Instantiate(donor.prefab, templates, false);
            prefab.name = key;
            try
            {
                Fs20QuadRail.ExtendNativeAdapter(prefab);
                var frame = prefab.transform;
                var rounds = prefab.GetComponentsInChildren<MountedMissile>(true)
                    .OrderByDescending(round => Mathf.RoundToInt(frame.InverseTransformPoint(round.transform.position).y * 1000f))
                    .ThenBy(round => frame.InverseTransformPoint(round.transform.position).x).ToArray();
                // The two rails in each row have the same height in the native prefab.
                if (rounds.Length != 4)
                    throw new InvalidOperationException("Expected four native rails.");
                var railFilters = rounds.Select(round => round.transform.parent.GetComponent<MeshFilter>()).ToArray();
                var mountFilter = missile.GetComponent<MeshFilter>();
                var mountRenderer = missile.GetComponent<MeshRenderer>();
                var info = missile.GetWeaponInfo();
                if (!mountFilter || !mountRenderer || !info)
                    throw new InvalidOperationException("No native flight body or weapon information.");

                var layout = LoadLayout(index);
                for (int i = 0; i < rounds.Length; i++)
                {
                    ApplyOffsets(frame, railFilters[i], layout.Offsets[i], normalizeRail: true);
                    var round = rounds[i];
                    var pose = layout.Rounds[i];
                    round.transform.SetPositionAndRotation(frame.TransformPoint(pose.position), frame.rotation * pose.rotation);
                    round.transform.localScale = Vector3.one;
                    round.info = info;
                    round.GetComponent<MeshFilter>().sharedMesh = mountFilter.sharedMesh;
                    round.GetComponent<MeshRenderer>().sharedMaterials = mountRenderer.sharedMaterials;
                    if (payload == Aam98iPlugin.Key)
                    {
                        var optic = missile.transform.Find("AAM-98i optic");
                        if (!optic)
                            throw new InvalidOperationException("CinderSpear flight optic is missing.");
                        Object.Instantiate(optic, round.transform, false);
                    }
                }
                for (int i = 0; i < Supports.Length; i++)
                    ApplyOffsets(frame, frame.Find(Supports[i]).GetComponent<MeshFilter>(),
                        layout.Offsets[rounds.Length + i], normalizeRail: false);

                var mount = Object.Instantiate(donor);
                mount.name = mount.jsonKey = key;
                mount.mountName = info.weaponName + " x4";
                mount.prefab = prefab;
                mount.info = info;
                mount.ammo = 4;
                mount.emptyMass = 2 * donor.emptyMass;
                mount.mass = mass;
                mount.emptyCost = 2 * donor.emptyCost;
                mount.emptyDrag = 2 * donor.emptyDrag;
                mount.drag = 2 * donor.drag;
                mount.emptyRCS = 2 * donor.emptyRCS;
                mount.RCS = 2 * donor.RCS;
                prefab.SetActive(donor.prefab.activeSelf);
                ((INetworkDefinition)mount).LookupIndex = catalog.IndexLookup.Count;
                Encyclopedia.WeaponLookup.Add(key, mount);
                catalog.weaponMounts.Add(mount);
                catalog.IndexLookup.Add(mount);
                return mount;
            }
            catch
            {
                Object.Destroy(prefab);
                throw;
            }
        }

        private sealed class Layout
        {
            internal readonly Pose[] Rounds = new Pose[4];
            internal readonly Vector3[][] Offsets = new Vector3[7][];
        }

        private static Layout LoadLayout(int index)
        {
            using var stream = typeof(Fs20QuadRack).Assembly.GetManifestResourceStream("Fs20QuadOffsets.bin");
            using var reader = new BinaryReader(stream ?? throw new InvalidDataException("Missing FS-20 rack layout."));
            if (reader.ReadUInt32() != 0x31305251)
                throw new InvalidDataException("Unrecognized FS-20 rack layout.");
            for (int part = 0; part <= index; part++)
            {
                var layout = new Layout();
                for (int round = 0; round < layout.Rounds.Length; round++)
                {
                    var position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    var rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    layout.Rounds[round] = new Pose(position, rotation);
                }
                for (int surface = 0; surface < layout.Offsets.Length; surface++)
                {
                    var offsets = new Vector3[reader.ReadUInt16()];
                    for (int vertex = 0; vertex < offsets.Length; vertex++)
                        offsets[vertex] = new Vector3(reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16()) * .0001f;
                    layout.Offsets[surface] = offsets;
                }
                if (part == index)
                    return layout;
            }
            throw new InvalidDataException("Missing FS-20 rack variant.");
        }

        private void ApplyOffsets(Transform frame, MeshFilter filter, Vector3[] offsets, bool normalizeRail)
        {
            var source = filter.sharedMesh;
            if (!source || source.vertexCount != offsets.Length)
                throw new InvalidOperationException("Native rack mesh changed.");
            if (!nativeMeshes.TryGetValue(source, out var data))
                nativeMeshes.Add(source, data = new NativeMesh(source));

            var rail = filter.transform;
            var originalToWorld = rail.localToWorldMatrix;
            if (normalizeRail)
            {
                // The stock dual adapter scales its rails. Bake that scale into
                // the visual mesh so the attached round inherits a rigid frame.
                var relative = frame.worldToLocalMatrix * originalToWorld;
                rail.localScale = new Vector3(
                    rail.localScale.x / relative.GetColumn(0).magnitude,
                    rail.localScale.y / relative.GetColumn(1).magnitude,
                    rail.localScale.z / relative.GetColumn(2).magnitude);
            }
            var worldToLocal = rail.worldToLocalMatrix;
            var modified = data.Copy(source, worldToLocal * originalToWorld, worldToLocal * frame.localToWorldMatrix, offsets);
            modified.name = source.name + " | FS-20 quad";
            filter.sharedMesh = modified;
        }

        internal sealed class NativeMesh
        {
            private readonly byte[][] vertices;
            private readonly byte[] indices;
            private readonly VertexAttributeDescriptor[] attributes;

            internal NativeMesh(Mesh source)
            {
                if (source.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32 ||
                    source.GetVertexAttributeDimension(VertexAttribute.Position) != 3)
                    throw new InvalidOperationException("Unsupported native rail position stream.");
                attributes = source.GetVertexAttributes();
                vertices = new byte[source.vertexBufferCount][];
                for (int i = 0; i < vertices.Length; i++)
                    vertices[i] = ReadBuffer(source.GetVertexBuffer(i));
                indices = ReadBuffer(source.GetIndexBuffer());
            }

            internal Mesh Copy(Mesh source, Matrix4x4 originalToLocal, Matrix4x4 direction, Vector3[] offsets)
            {
                int positionStream = source.GetVertexAttributeStream(VertexAttribute.Position);
                int positionOffset = source.GetVertexAttributeOffset(VertexAttribute.Position);
                int stride = source.GetVertexBufferStride(positionStream);
                var deformed = (byte[])vertices[positionStream].Clone();
                for (int vertex = 0; vertex < offsets.Length; vertex++)
                {
                    int address = vertex * stride + positionOffset;
                    var point = new Vector3(
                        BitConverter.ToSingle(deformed, address),
                        BitConverter.ToSingle(deformed, address + sizeof(float)),
                        BitConverter.ToSingle(deformed, address + 2 * sizeof(float)));
                    point = originalToLocal.MultiplyPoint3x4(point) + direction.MultiplyVector(offsets[vertex]);
                    for (int axis = 0; axis < 3; axis++, address += sizeof(float))
                        Buffer.BlockCopy(BitConverter.GetBytes(point[axis]), 0, deformed, address, sizeof(float));
                }

                var mesh = new Mesh();
                mesh.SetVertexBufferParams(source.vertexCount, attributes);
                for (int stream = 0; stream < vertices.Length; stream++)
                {
                    var bytes = stream == positionStream ? deformed : vertices[stream];
                    mesh.SetVertexBufferData(bytes, 0, 0, bytes.Length, stream, MeshUpdateFlags.DontRecalculateBounds);
                }
                mesh.SetIndexBufferParams(indices.Length / (source.indexFormat == IndexFormat.UInt32 ? 4 : 2), source.indexFormat);
                mesh.SetIndexBufferData(indices, 0, 0, indices.Length);
                mesh.subMeshCount = source.subMeshCount;
                for (int i = 0; i < source.subMeshCount; i++)
                    mesh.SetSubMesh(i, source.GetSubMesh(i), MeshUpdateFlags.DontRecalculateBounds);
                mesh.RecalculateBounds();
                mesh.RecalculateNormals();
                mesh.RecalculateTangents();
                return mesh;
            }

            internal static byte[] ReadBuffer(GraphicsBuffer buffer)
            {
                using (buffer)
                {
                    var request = AsyncGPUReadback.Request(buffer);
                    request.WaitForCompletion();
                    if (request.hasError)
                        throw new InvalidOperationException("Could not read the native rack mesh.");
                    return request.GetData<byte>().ToArray();
                }
            }
        }
    }
}
