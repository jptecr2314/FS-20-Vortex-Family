using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using Japensou.NuclearOption.VortexConventional;
using Mirage;
using UnityEngine;
using Object = UnityEngine.Object;
using static Japensou.NuclearOption.Aam98i.Aam98iPlugin;

namespace Japensou.NuclearOption.Aam98i
{
    // Reserve the standalone GUID. The family owns registration and hooks.
    [BepInPlugin(PluginId, "FS-20 Vortex Family (CinderSpear compatibility)", VortexConventionalPlugin.ReleaseVersion)]
    [BepInDependency("fs20vortexfamily", VortexConventionalPlugin.ReleaseVersion)]
    public sealed class Aam98iPlugin : BaseUnityPlugin
    {
        public const string PluginId = "br.japensou.nuclearoption.aam98i";
        public const string Key = "JP_AAM98i";
        public const string QuadMountKey = "JP_AAM98i_mount_quad";
        public const string DisplayName = "AAM-98i CinderSpear";
    }

    internal sealed class CinderSpear
    {
        private const string Designation = "AAM-98i";
        private const float FlareRejection = 3.6f;
        private readonly ManualLogSource log;
        private readonly Transform owner;
        private GameObject templates;
        private readonly Aam98iMounts mounts;

        internal CinderSpear(Harmony harmony, ManualLogSource log, Transform owner)
        {
            this.log = log;
            this.owner = owner;
            mounts = new Aam98iMounts(log);
            mounts.Install(harmony);
        }

        internal void Register(Encyclopedia catalog)
        {
            if (Encyclopedia.Lookup.ContainsKey(Key))
            {
                mounts.Refresh(catalog);
                return;
            }

            var donor = (MissileDefinition)Encyclopedia.Lookup["ARH1"];
            var scimitar = (MissileDefinition)Encyclopedia.Lookup["AAM4"];
            var scimitarInfo = scimitar.unitPrefab.GetComponent<Missile>().GetWeaponInfo();
            var ir = ((MissileDefinition)Encyclopedia.Lookup["AAM3"]).unitPrefab.GetComponent<IRSeeker>();
            if (!ir)
                throw new InvalidOperationException("Missing native IRM-S2 seeker.");

            if (!templates)
            {
                templates = new GameObject("AAM-98i templates");
                templates.SetActive(false);
                templates.transform.SetParent(owner, false);
            }

            var prefab = Object.Instantiate(donor.unitPrefab, templates.transform, false);
            prefab.name = Key;
            try
            {
                var missile = prefab.GetComponent<Missile>();
                Object.DestroyImmediate(prefab.GetComponent<ARHSeeker>());
                var irDatalink = prefab.AddComponent<Aam98iSeeker>();
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(ir), irDatalink);
                AccessTools.Field(typeof(IRSeeker), "flareRejectionBase").SetValue(irDatalink, FlareRejection);
                AccessTools.Field(typeof(MissileSeeker), "missile").SetValue(irDatalink, missile);

                var definition = Object.Instantiate(donor);
                definition.name = definition.jsonKey = Key;
                definition.unitName = DisplayName;
                definition.code = Designation;
                definition.description = "Air-to-air NL-98 variant. Faction datalink and terminal infrared homing.";
                definition.unitPrefab = prefab;
                var info = Object.Instantiate(missile.GetWeaponInfo());
                info.name = Key + "_info";
                info.weaponName = DisplayName;
                info.shortName = Designation;
                info.description = definition.description;
                info.weaponPrefab = prefab;
                info.useWeaponDoors = scimitarInfo.useWeaponDoors;
                info.rearmShip = scimitarInfo.rearmShip;

                var requirements = info.targetRequirements;
                requirements.minRange = 1500f;
                requirements.maxRange = 30000f;
                requirements.lineOfSight = false;
                info.targetRequirements = requirements;
                var role = info.effectiveness;
                role.antiSurface = role.antiMissile = role.antiRadar = 0f;
                info.effectiveness = definition.roleIdentity = role;

                const float speedLimit = 1100f;
                info.maxSpeed = speedLimit;
                var motors = (Array)AccessTools.Field(typeof(Missile), "motors").GetValue(missile);
                var topSpeed = AccessTools.Field(motors.GetType().GetElementType(), "topSpeed");
                foreach (var motor in motors)
                    topSpeed.SetValue(motor, speedLimit);

                AccessTools.Field(typeof(Missile), "info").SetValue(missile, info);
                missile.definition = definition;
                missile.unitName = DisplayName;
                prefab.GetComponent<NetworkIdentity>().PrefabHash = 0x49699842;
                CinderSpearVisual.Apply(prefab);
                prefab.SetActive(true);
                ((INetworkDefinition)definition).LookupIndex = catalog.IndexLookup.Count;
                catalog.IndexLookup.Add(definition);
                catalog.missiles.Add(definition);
                Encyclopedia.Lookup.Add(Key, definition);
                log.LogInfo($"Registered {DisplayName} with faction datalink and native IR handoff.");
            }
            catch
            {
                Object.Destroy(prefab);
                throw;
            }
            mounts.Initialize(catalog, scimitar, prefab, templates.transform);
        }
    }
}
