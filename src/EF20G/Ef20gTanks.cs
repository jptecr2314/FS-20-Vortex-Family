using NativeMount = global::NuclearOption.SavedMission.Loadout.Mount;
using System;
using System.IO;
using System.Linq;
using HarmonyLib;
using Mirage;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Japensou.NuclearOption.Fs20EEscort
{
    internal static class Ef20gTanks
    {
        internal const string AircraftKey = "JP_EF20_G";
        internal const float DryMass = 95f;
        internal const float Drag = .011f;
        internal const float Rcs = .0001f;
        const string TankKey = "JP_EF20G_EXTERNAL_TANK_PAIR";
        internal const string AradFourKey = "JP_EF20G_FULL_ARM1_x4";
        const string Station = "Inner wing pylons";
        const string TankSurface = "External fuel tank";
        internal const int PrefabHash = 0x6A206A51;

        internal static HardpointSet TankStation(Aircraft aircraft) =>
            aircraft.weaponManager.hardpointSets.FirstOrDefault(group => group.name == Station);

        internal static void Install(Harmony harmony)
        {
            Ef20gFuel.Install(harmony);
            Ef20gTankRelease.Install(harmony);
            var type = typeof(Ef20gTanks);
            harmony.Patch(AccessTools.Method(typeof(Hardpoint), nameof(Hardpoint.SpawnMount)),
                prefix: new HarmonyMethod(type, nameof(AllowMount)));
            harmony.Patch(AccessTools.Method(typeof(WeaponManager), nameof(WeaponManager.SpawnWeapons)),
                prefix: new HarmonyMethod(type, nameof(NormalizeBeforeSpawn)));
            harmony.Patch(AccessTools.PropertySetter(typeof(Aircraft), nameof(Aircraft.Networkloadout)),
                prefix: new HarmonyMethod(type, nameof(NormalizeAssigned)));
            harmony.Patch(AccessTools.Method(typeof(SavedLoadout), nameof(SavedLoadout.CreateLoadout), new[] { typeof(WeaponManager) }),
                postfix: new HarmonyMethod(type, nameof(NormalizeSaved)));
        }

        static void NormalizeBeforeSpawn(Aircraft ___aircraft) =>
            NormalizeEquipment(___aircraft, ___aircraft ? ___aircraft.loadout : null);

        static void NormalizeAssigned(Aircraft __instance, Loadout __0) => NormalizeEquipment(__instance, __0);

        static void NormalizeSaved(WeaponManager __0, Loadout __result) =>
            NormalizeEquipment(__0 ? __0.GetComponentInParent<Aircraft>(true) : null, __result);

        static void NormalizeEquipment(Aircraft aircraft, Loadout loadout)
        {
            if (!aircraft || !aircraft.definition || aircraft.definition.jsonKey != AircraftKey || loadout?.mounts == null)
                return;

            // Keep the order and length of the saved array. Old snapshots can
            // still contain the selectable tip equipment or the single MJP.
            var groups = aircraft.weaponManager.hardpointSets;
            for (int i = 0; i < groups.Length && i < loadout.mounts.Count; i++)
            {
                var mount = loadout.mounts[i].WeaponMount;
                if (!mount) continue;
                string station = groups[i].name;
                if (station == WingtipEcm.GroupName)
                    loadout.mounts[i] = default;
                else if (station == EscortPodPlugin.GroupName && mount.jsonKey == EscortPodPlugin.MountKey &&
                    Encyclopedia.WeaponLookup.TryGetValue(EscortPodPlugin.PairKey, out var pair))
                    loadout.mounts[i] = new Loadout.Mount(pair);
            }
        }

        internal static AircraftDefinition Register(Encyclopedia catalog, AircraftDefinition source)
        {
            if (!source || source.jsonKey != Fs20EPlugin.Key) throw new InvalidOperationException("E/F-20G requires the registered FS-20E.");
            if (Encyclopedia.Lookup.ContainsKey(AircraftKey) || catalog.IndexLookup.OfType<UnitDefinition>().Any(definition =>
                definition && definition.unitPrefab && definition.unitPrefab.TryGetComponent<NetworkIdentity>(out var net) &&
                net.PrefabHash == PrefabHash)) throw new InvalidOperationException("E/F-20G identity is already assigned.");

            var holder = new GameObject("E/F-20G templates");
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);
            var prefab = Object.Instantiate(source.unitPrefab, holder.transform, false);
            prefab.name = AircraftKey;
            var aircraft = prefab.GetComponent<Aircraft>();
            var inheritedLocator = prefab.GetComponentInChildren<RadarLocator>(true);
            var locator = prefab.AddComponent<RadarLocator>();
            AccessTools.Field(typeof(RadarLocator), "aircraft").SetValue(locator, aircraft);
            AccessTools.Field(typeof(RadarLocator), "onlySurface").SetValue(locator, false);
            // Keep the receiver with the airframe instead of the inherited nose assembly.
            var sensorOwner = prefab.GetComponentsInChildren<UnitPart>(true).First(part => part.name == "cockpit");
            AccessTools.Field(typeof(RadarLocator), "essentialParts").SetValue(locator, new[] { sensorOwner });
            if (inheritedLocator) Object.DestroyImmediate(inheritedLocator);
            var parameters = Object.Instantiate(source.aircraftParameters);
            parameters.aircraftName = "E/F-20G";
            var definition = Object.Instantiate(source);
            definition.name = definition.jsonKey = AircraftKey;
            definition.unitName = definition.code = "E/F-20G";
            VortexConventional.Fs20VariantPricing.Apply(definition);
            definition.description = "Electronic warfare Vortex derivative with passive geolocation of airborne and surface radar emitters.";
            definition.aircraftParameters = parameters;
            definition.unitPrefab = prefab;
            ((Unit)aircraft).definition = definition;
            prefab.GetComponent<NetworkIdentity>().PrefabHash = PrefabHash;

            var group = TankStation(aircraft);
            if (group == null || group.hardpoints.Count != 2) throw new InvalidDataException("E/F-20G inboard pylons missing");
            Ef20gFuel.AddToPrefab(aircraft, group);
            var template = new GameObject(TankKey);
            template.transform.SetParent(holder.transform, false);
            LoadGeometry(aircraft, group, template.transform);

            var tank = ScriptableObject.CreateInstance<WeaponMount>();
            tank.name = tank.jsonKey = TankKey;
            tank.mountName = "External Tanks (Pair)";
            tank.prefab = template;
            tank.ammo = 1;
            tank.mass = DryMass;
            tank.emptyCost = .12f;
            tank.RCS = Rcs;
            tank.drag = Drag;
            tank.GearSafety = true;
            tank.GroundSafety = true;
            tank.dontAutomaticallyAddToEncyclopedia = true;
            var details = ScriptableObject.CreateInstance<WeaponInfo>();
            details.name = TankKey + " info";
            details.weaponName = "Jettison Tanks";
            details.shortName = "FUEL TANKS";
            var icon = EscortPodPlugin.LoadPaint("Ef20gTankIcon.png", "External fuel tank HUD silhouette");
            details.weaponIcon = Sprite.Create(icon, new Rect(0, 0, icon.width, icon.height), new Vector2(.5f, .5f));
            details.description = "Drops both external fuel tanks. Each holds 1,000 kg of fuel.";
            details.fireInterval = .4f;
            details.SetMassPerRound(DryMass);
            tank.info = details;
            var release = template.AddComponent<Ef20gTankRelease>();
            release.info = details;
            release.ammo = 1;
            release.Rearmable = false;
            group.weaponOptions = group.weaponOptions.Concat(new[] { tank }).ToList();
            var pair = EscortPodPlugin.BuildPair(aircraft);
            var arad = BuildFourArad(aircraft, holder.transform, source.aircraftParameters.StandardLoadouts);
            WingtipEcm.AddFixedPair(aircraft);
            foreach (var mount in new[] { tank, pair, arad })
                if (Encyclopedia.WeaponLookup.ContainsKey(mount.jsonKey))
                    throw new InvalidOperationException("Duplicate E/F-20G mount " + mount.jsonKey);
            foreach (var mount in new[] { tank, pair, arad })
            {
                Encyclopedia.WeaponLookup.Add(mount.jsonKey, mount);
                catalog.weaponMounts.Add(mount);
                ((INetworkDefinition)mount).LookupIndex = catalog.IndexLookup.Count;
                catalog.IndexLookup.Add(mount);
            }
            foreach (var preset in parameters.StandardLoadouts)
                NormalizeEquipment(aircraft, preset.loadout);
            prefab.SetActive(true);
            ((INetworkDefinition)definition).LookupIndex = catalog.IndexLookup.Count;
            Encyclopedia.Lookup.Add(AircraftKey, definition);
            catalog.aircraft.Add(definition);
            catalog.IndexLookup.Add(definition);
            return definition;
        }

        static WeaponMount BuildFourArad(Aircraft aircraft, Transform holder, StandardLoadout[] donorPresets)
        {
            var bay = aircraft.weaponManager.hardpointSets.Single(group => group.name == "Full internal bay");
            var source = bay.weaponOptions.Single(mount => mount && mount.jsonKey == "JP_FS20E_FULL_ARM1_internalx2");
            var wrapper = Object.Instantiate(source.prefab, holder, false);
            wrapper.name = AradFourKey;
            var originals = wrapper.GetComponentsInChildren<MountedMissile>(true)
                .OrderBy(model => wrapper.transform.InverseTransformPoint(model.transform.position).x).ToArray();
            if (source.ammo != 2 || originals.Length != 2)
                throw new InvalidDataException("Unexpected ARAD-116 x2 source layout.");

            // Preserve the original pair and translate the additional models to the measured bay poses.
            var offsets = new[] { new Vector3(.421f, -.118f, .266f), new Vector3(-.321f, -.051f, .806f) };
            for (int i = 0; i < originals.Length; i++)
            {
                var original = originals[i].transform;
                var extra = Object.Instantiate(original.gameObject, original.parent, false).transform;
                var position = wrapper.transform.InverseTransformPoint(original.position) + offsets[i];
                extra.position = wrapper.transform.TransformPoint(position);
            }
            var mount = Object.Instantiate(source);
            mount.name = source.name;
            mount.jsonKey = AradFourKey;
            mount.mountName = "ARAD-116 x4";
            mount.prefab = wrapper;
            mount.ammo = 4;
            mount.mass = source.mass * 2;
            bay.hardpoints.Single().transform.GetComponent<Fs20EFullBayStation>().EnableAradFour();
            bay.weaponOptions = bay.weaponOptions.Select(option => option == source ? mount : option).ToList();
            var parameters = aircraft.definition.aircraftParameters;
            // Unity clones the inspector data, not the E's runtime mount lists.
            // Copy each live donor list before applying G-only station changes.
            parameters.StandardLoadouts = donorPresets.Select(preset => new StandardLoadout
            {
                Name = preset.Name.Replace("ARAD-116 x2", mount.mountName),
                disabled = preset.disabled,
                FuelRatio = preset.FuelRatio,
                loadout = new Loadout(preset.loadout.mounts.Select(option => option.WeaponMount == source ? new Loadout.Mount(mount) : option).ToList())
            }).ToArray();
            return mount;
        }

        internal static bool IsTank(WeaponMount mount) => mount && mount.jsonKey == TankKey;

        static bool AllowMount(Hardpoint __instance, Aircraft __0, NativeMount __1) => !IsTank(__1.WeaponMount) ||
            (__0 && __0.definition && __0.definition.jsonKey == AircraftKey && TankStation(__0)?.hardpoints.Contains(__instance) == true);

        static Vector3 ReadVector(BinaryReader input) => new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());

        static void LoadGeometry(Aircraft aircraft, HardpointSet group, Transform template)
        {
            var root = aircraft.transform;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var finish = EscortPodPlugin.LoadPaintedFinish(shader, "Ef20gTank", "E/F-20G fuel tank satin gray", .38f);

            using (var stream = typeof(Ef20gTanks).Assembly.GetManifestResourceStream("Ef20gTanks.bin"))
            using (var input = new BinaryReader(stream ?? throw new InvalidDataException("E/F-20G tank meshes missing.")))
            {
                if (input.ReadUInt32() != 0x324B4E54) throw new InvalidDataException("E/F-20G tank resource version");
                foreach (int side in new[] {-1, 1})
                {
                    var anchor = group.hardpoints.Single(point => Mathf.Sign(root.InverseTransformPoint(point.transform.position).x) == side).transform;
                    var mount = new GameObject(side < 0 ? "Left" : "Right").transform;
                    mount.SetParent(template, false);
                    mount.localPosition = anchor.InverseTransformPoint(root.position);
                    mount.localRotation = Quaternion.Inverse(anchor.rotation) * root.rotation;
                    mount.gameObject.SetActive(false);
                    var vertices = new Vector3[input.ReadInt32()];
                    var indices = new int[input.ReadInt32()];
                    var normals = new Vector3[vertices.Length];
                    var uv = new Vector2[vertices.Length];
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        vertices[i] = ReadVector(input);
                        normals[i] = ReadVector(input);
                        float u = input.ReadSingle();
                        float v = input.ReadSingle();
                        // Keep asymmetrical stencils upright on the mirrored tank.
                        uv[i] = side < 0 ? new Vector2(1f - u, 1f - v) : new Vector2(u, v);
                    }
                    for (int i = 0; i < indices.Length; i++) indices[i] = input.ReadInt32();
                    var mesh = new Mesh { name = TankSurface, vertices = vertices, normals = normals, uv = uv, triangles = indices };
                    mesh.RecalculateTangents();
                    var part = new GameObject(TankSurface);
                    part.transform.SetParent(mount, false);
                    part.AddComponent<MeshFilter>().sharedMesh = mesh;
                    part.AddComponent<MeshRenderer>().sharedMaterial = finish;
                }
            }
        }
    }
}
