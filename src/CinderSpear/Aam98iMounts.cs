using NativeMount = global::NuclearOption.SavedMission.Loadout.Mount;
using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using HarmonyLib;
using Japensou.NuclearOption.VortexConventional;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Japensou.NuclearOption.Aam98i
{
    internal sealed class Aam98iMounts
    {
        private const string MountPrefix = "JP_AAM98i_mount_";
        private static Aam98iMounts instance;
        private readonly ManualLogSource log;
        private readonly Dictionary<WeaponMount, WeaponMount> variants = new();
        private readonly Dictionary<WeaponMount, WeaponMount> donors = new();
        private readonly HashSet<WeaponMount> rejected = new();
        private Encyclopedia catalog;
        private MissileDefinition scimitar;
        private WeaponInfo payload;
        private Transform templates;
        private MeshFilter body;
        private Transform optic;
        private Bounds flightBounds;
        private int catalogMountCount;

        internal Aam98iMounts(ManualLogSource log)
        {
            this.log = log;
        }

        internal void Install(Harmony harmony)
        {
            instance = this;
            harmony.Patch(AccessTools.Method(typeof(WeaponChecker), nameof(WeaponChecker.GetAvailableWeaponsNonAlloc)),
                prefix: new HarmonyMethod(typeof(Aam98iMounts), nameof(BeforeAvailable)) { priority = Priority.Last });
            harmony.Patch(AccessTools.Method(typeof(WeaponChecker), nameof(WeaponChecker.MountAllowedHardpoint)),
                prefix: new HarmonyMethod(typeof(Aam98iMounts), nameof(BeforeAvailable)) { priority = Priority.Last });
            var selection = typeof(global::NuclearOption.SavedMission.SavedWeaponMount);
            harmony.Patch(AccessTools.Method(selection, "GetWeaponMount"),
                prefix: new HarmonyMethod(typeof(Aam98iMounts), nameof(BeforeSavedMount)) { priority = Priority.Last });
            harmony.Patch(AccessTools.Method(typeof(WeaponChecker), nameof(WeaponChecker.MountAllowedHQ)),
                postfix: new HarmonyMethod(typeof(Aam98iMounts), nameof(AfterMountAllowedHQ)));
            var pylon = AccessTools.Inner(typeof(Hardpoint), "HardpointPylon");
            harmony.Patch(AccessTools.Method(pylon, "MatchesMount"),
                prefix: new HarmonyMethod(typeof(Aam98iMounts), nameof(BeforePylonMatch)));
        }

        internal void Initialize(Encyclopedia encyclopedia, MissileDefinition source, GameObject projectile, Transform root)
        {
            scimitar = source;
            payload = projectile.GetComponent<Missile>().GetWeaponInfo();
            templates = root;
            body = projectile.GetComponent<MeshFilter>();
            optic = projectile.transform.Find("AAM-98i optic");
            flightBounds = body.sharedMesh.bounds;
            var opticBounds = optic.GetComponent<MeshFilter>().sharedMesh.bounds;
            flightBounds.Encapsulate(optic.localPosition + opticBounds.min);
            flightBounds.Encapsulate(optic.localPosition + opticBounds.max);
            Refresh(encyclopedia);
        }

        internal void Refresh(Encyclopedia encyclopedia)
        {
            if (!payload)
                return;
            catalog = encyclopedia;
            var sets = catalog.aircraft.Where(a => a && a.unitPrefab)
                .SelectMany(a => a.unitPrefab.GetComponent<Aircraft>()?.weaponManager?.hardpointSets ?? Array.Empty<HardpointSet>())
                .Where(set => set?.weaponOptions != null).ToArray();
            Register(catalog.weaponMounts.Concat(sets.SelectMany(set => set.weaponOptions)));
            RegisterQuad();
            foreach (var set in sets)
                AppendOptions(set);
            log.LogInfo($"AAM-98i compatible mounts registered: {variants.Count}.");
        }

        private bool UsesScimitar(WeaponInfo info) =>
            info && info.weaponPrefab &&
            (info.weaponPrefab == scimitar.unitPrefab ||
                info.weaponPrefab.GetComponent<Missile>()?.definition == scimitar);

        private void Register(IEnumerable<WeaponMount> sources)
        {
            var pending = sources.Where(source => source && source.prefab && !string.IsNullOrEmpty(source.jsonKey) &&
                !Fs20QuadRack.IsFamilyQuad(source) &&
                UsesScimitar(source.info) && !variants.ContainsKey(source) && !rejected.Contains(source))
                .Distinct().OrderBy(source => source.jsonKey, StringComparer.Ordinal).ToArray();
            foreach (var source in pending)
            {
                try { RegisterVariant(source); }
                catch (Exception error)
                {
                    rejected.Add(source);
                    log.LogWarning($"AAM-98i mount {source.jsonKey} could not be added: {error.Message}");
                }
            }
            catalogMountCount = catalog.weaponMounts.Count;
        }

        private void RegisterVariant(WeaponMount source)
        {
            string key = MountPrefix + source.jsonKey;
            variants.Add(source, CreateMount(source, key, false));
        }

        private void RegisterQuad()
        {
            if (!Encyclopedia.Lookup.TryGetValue("Fighter1", out var aircraft) ||
                !Encyclopedia.WeaponLookup.TryGetValue("AAM4_double", out var source) ||
                !Encyclopedia.WeaponLookup.TryGetValue("AAM4_single", out var single))
                return;
            var manager = aircraft.unitPrefab.GetComponent<Aircraft>()?.weaponManager;
            var set = manager?.hardpointSets.FirstOrDefault(s => s?.weaponOptions != null &&
                s.weaponOptions.Contains(source) && s.weaponOptions.Contains(single));
            if (set == null)
                return;

            float quadMass = 2 * source.emptyMass + 4 * payload.massPerRound;
            if (!set.weaponOptions.Any(m => m && !m.missileBay && m.mass >= quadMass))
                return;
            try
            {
                var quad = CreateMount(source, Aam98iPlugin.QuadMountKey, true);
                if (!set.weaponOptions.Contains(quad))
                    set.weaponOptions.Add(quad);
                catalogMountCount = catalog.weaponMounts.Count;
            }
            catch (Exception error)
            {
                log.LogWarning("AAM-98i quadruple mount unavailable: " + error.Message);
            }
        }

        private WeaponMount CreateMount(WeaponMount source, string key, bool quadruple)
        {
            if (Encyclopedia.WeaponLookup.TryGetValue(key, out var existing))
            {
                if (!existing || existing.info != payload)
                    throw new InvalidOperationException("Catalog key belongs to another mount.");
                donors[existing] = source;
                return existing;
            }

            var nativeMeshes = source.info.weaponPrefab.GetComponentsInChildren<MeshFilter>(true)
                .Select(filter => filter.sharedMesh).Where(mesh => mesh).ToHashSet();
            var prefab = Object.Instantiate(source.prefab, templates, false);
            prefab.name = key;
            try
            {
                if (quadruple)
                    Fs20QuadRail.ExtendNativeAdapter(prefab);
                var rounds = prefab.GetComponentsInChildren<MountedMissile>(true);
                if (rounds.Length == 0 || (quadruple && rounds.Length != 4) ||
                    rounds.Any(round => !UsesScimitar(round.info)))
                    throw new InvalidOperationException("Expected a mount carrying only AAM-36 rounds.");
                bool enclosed = source.missileBay || prefab.GetComponentInChildren<BayDoor>(true);
                foreach (var round in rounds)
                {
                    FitMountedModel(round, nativeMeshes, enclosed, rounds);
                    round.info = payload;
                }

                var variant = Object.Instantiate(source);
                variant.name = variant.jsonKey = key;
                variant.mountName = quadruple ? Aam98iPlugin.DisplayName + " x4" : MountName(source);
                variant.info = payload;
                variant.prefab = prefab;
                if (quadruple)
                {
                    variant.ammo = rounds.Length;
                    variant.emptyMass = 2 * source.emptyMass;
                    variant.emptyCost = 2 * source.emptyCost;
                    variant.emptyDrag = 2 * source.emptyDrag;
                    variant.drag = 2 * source.drag;
                    variant.emptyRCS = 2 * source.emptyRCS;
                    variant.RCS = 2 * source.RCS;
                }
                else if (!source.missileBay)
                {
                    // Use a lighter adapter where the heavier round would exceed the donor's loaded pylon mass.
                    float increase = rounds.Length * Mathf.Max(0, payload.massPerRound - source.info.massPerRound);
                    variant.emptyMass = Mathf.Max(0, source.emptyMass - increase);
                }
                variant.mass = variant.emptyMass + rounds.Length * payload.massPerRound;
                variant.prefab.SetActive(source.prefab.activeSelf);
                ((INetworkDefinition)variant).LookupIndex = catalog.IndexLookup.Count;
                catalog.IndexLookup.Add(variant);
                catalog.weaponMounts.Add(variant);
                Encyclopedia.WeaponLookup.Add(key, variant);
                donors.Add(variant, source);
                return variant;
            }
            catch
            {
                Object.Destroy(prefab);
                throw;
            }
        }

        private static string MountName(WeaponMount source)
        {
            var name = source.mountName ?? "";
            foreach (var original in new[] { source.info.weaponName, source.info.shortName, "AAM-36" })
            {
                if (!string.IsNullOrEmpty(original) && name.Contains(original))
                    return name.Replace(original, Aam98iPlugin.DisplayName);
            }
            return source.ammo > 1 ? $"{Aam98iPlugin.DisplayName} x{source.ammo}" : Aam98iPlugin.DisplayName;
        }

        private void FitMountedModel(MountedMissile round, HashSet<Mesh> nativeMeshes, bool enclosed, MountedMissile[] rounds)
        {
            var originals = round.GetComponentsInChildren<MeshFilter>(true)
                .Where(f => nativeMeshes.Contains(f.sharedMesh) && f.GetComponent<MeshRenderer>()).ToArray();
            var donor = originals.FirstOrDefault() ?? round.GetComponent<MeshFilter>();
            if (!donor || !donor.sharedMesh || !donor.TryGetComponent<MeshRenderer>(out var donorRenderer))
                throw new InvalidOperationException("No mounted missile body renderer.");

            // Open pylons use the flight model. Only enclosed racks need to fit the Scimitar volume.
            var space = donor.sharedMesh.bounds;
            var size = flightBounds.size;
            var scale = enclosed
                ? new Vector3(Mathf.Min(1, space.size.x / size.x), Mathf.Min(1, space.size.y / size.y),
                    Mathf.Min(1, space.size.z / size.z))
                : Vector3.one;
            var stowed = new GameObject("AAM-98i stowed body") { layer = donor.gameObject.layer };
            stowed.transform.SetParent(donor.transform, false);
            stowed.transform.localScale = scale;
            stowed.transform.localPosition = space.center - Vector3.Scale(flightBounds.center, scale);
            stowed.AddComponent<MeshFilter>().sharedMesh = enclosed
                ? body.sharedMesh : OpenRackMesh(round, rounds, donor.transform);
            var bodyRenderer = stowed.AddComponent<MeshRenderer>();
            bodyRenderer.sharedMaterials = body.GetComponent<MeshRenderer>().sharedMaterials;
            var stowedOptic = Object.Instantiate(optic, stowed.transform, false);
            stowedOptic.gameObject.layer = stowed.layer;

            var hidden = originals.Select(f => f.GetComponent<MeshRenderer>()).ToHashSet();
            hidden.Add(donorRenderer);
            foreach (var renderer in hidden)
                renderer.enabled = false;
            foreach (var group in donor.GetComponentsInParent<LODGroup>(true))
            {
                var lods = group.GetLODs();
                for (int i = 0; i < lods.Length; i++)
                {
                    if (lods[i].renderers.Any(r => r && hidden.Contains(r)))
                        lods[i].renderers = lods[i].renderers.Where(r => !r || !hidden.Contains(r))
                            .Concat(new Renderer[] { bodyRenderer, stowedOptic.GetComponent<MeshRenderer>() }).ToArray();
                }
                group.SetLODs(lods);
            }
        }

        private Mesh OpenRackMesh(MountedMissile round, MountedMissile[] rounds, Transform frame)
        {
            // The body fits the external rails at full size. Only the inward tail-fin tips can meet on paired rails.
            const float bodyHalfWidth = .14f;
            const float clearance = .012f;
            float min = flightBounds.min.x;
            float max = flightBounds.max.x;
            foreach (var neighbor in rounds)
            {
                if (neighbor == round)
                    continue;
                var offset = frame.InverseTransformVector(neighbor.transform.position - round.transform.position);
                if (Mathf.Abs(offset.y) >= flightBounds.size.y || Mathf.Abs(offset.z) >= flightBounds.size.z)
                    continue;
                float limit = Mathf.Max(bodyHalfWidth, (Mathf.Abs(offset.x) - clearance) * .5f);
                if (offset.x > .01f)
                    max = Mathf.Min(max, limit);
                if (offset.x < -.01f)
                    min = Mathf.Max(min, -limit);
            }
            if (min == flightBounds.min.x && max == flightBounds.max.x)
                return body.sharedMesh;

            var mesh = Object.Instantiate(body.sharedMesh);
            mesh.name = "AAM-98i mounted fin clearance";
            var vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++)
                vertices[i].x = Mathf.Clamp(vertices[i].x, min, max);
            mesh.vertices = vertices;
            mesh.RecalculateBounds();
            return mesh;
        }

        private void AppendOptions(HardpointSet set)
        {
            var options = set?.weaponOptions;
            if (options == null || !payload)
                return;
            for (int i = 0, originalCount = options.Count; i < originalCount; i++)
            {
                if (options[i] && variants.TryGetValue(options[i], out var variant) && !options.Contains(variant))
                    options.Add(variant);
            }
        }

        private void Ensure(HardpointSet set)
        {
            if (!catalog)
                return;
            if (catalog.weaponMounts.Count != catalogMountCount)
                Register(catalog.weaponMounts);
            AppendOptions(set);
        }

        private static void BeforeAvailable(HardpointSet __1) => instance.Ensure(__1);
        private static void BeforeSavedMount(HardpointSet __0) => instance.Ensure(__0);

        private static void BeforePylonMatch(ref NativeMount __0)
        {
            if (__0.WeaponMount && instance.donors.TryGetValue(__0.WeaponMount, out var source))
                __0 = new NativeMount(source);
        }

        private static void AfterMountAllowedHQ(WeaponMount __0, FactionHQ __1, ref bool __result)
        {
            if (__result && __0 && instance.donors.TryGetValue(__0, out var source))
                __result = WeaponChecker.MountAllowedHQ(source, __1);
        }
    }
}
