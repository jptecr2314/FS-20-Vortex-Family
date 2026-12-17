using NativeMount = global::NuclearOption.SavedMission.Loadout.Mount;
using System;
using System.Linq;
using System.Collections.Generic;
using BepInEx.Configuration;
using Japensou.NuclearOption.VortexConventional;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

internal static class Fs20ELoadouts
{
    const string Prefix = "FS-20E / ";
    internal static void Apply(Encyclopedia encyclopedia, Aircraft aircraft, AircraftParameters parameters)
    {
        // Only the A's rails use this controller. The E supplies its own bay
        // artwork, so the inherited controller would try to clone empty meshes.
        foreach (var controller in aircraft.GetComponentsInChildren<Fs20BaySupports>(true))
            UnityEngine.Object.DestroyImmediate(controller);
        var full = Fs20EFullBay.Add(encyclopedia, aircraft);
        var sets = aircraft.weaponManager.hardpointSets;
        var inner=sets.Single(s=>s.name=="Weapon Bays (inner)");
        if (!Encyclopedia.WeaponLookup.TryGetValue("bomb_500_glide_internalx1",out var glide) || !glide || !glide.prefab)
            throw new InvalidOperationException("Native internal GBM-500LR game asset missing.");
        if (!inner.weaponOptions.Contains(glide))
            inner.weaponOptions=inner.weaponOptions.Concat(new[]{glide}).ToList();
        StandardLoadout Preset(string name, string inside, string outside, WeaponMount fullChoice = null)
        {
            var load = new Loadout();
            foreach (var set in sets)
            {
                string key = set.name == "Weapon Bays (inner)" ? inside :
                    set.name == "Weapon Bays (outer)" ? outside :
                    set.name == "Internal Cannon" ? "gun_20mm_internal_500" : null;
                var mount = key == null ? null : set.weaponOptions.FirstOrDefault(w=>w && w.jsonKey==key);
                if (key!=null && !mount) throw new InvalidOperationException("Missing "+key+" in "+set.name+" for "+name);
                load.mounts.Add(new Loadout.Mount(set == full ? fullChoice : mount));
            }
            if (load.mounts.Count(w=>w.WeaponMount && !w.WeaponMount.GunAmmo) < (outside == null ? 1 : 2))
                throw new InvalidOperationException("FS-20E bay sets missing for " + name);
            return new StandardLoadout { Name=Prefix+name, loadout=load, FuelRatio=.7f };
        }
        var presets = new[] { Preset("Auger", "JP_FS20_INTERNAL_AUGER", null),
            Preset("GBM-500LR",glide.jsonKey,null),
            Preset("PAB-80LR", "bomb_glide1_quad_inernal", "bomb_glide1_double_inernal"),
            Preset("IRM-S2", "AAM3_triple_internal_compact", "AAM3_single_internal") };
        parameters.StandardLoadouts = (parameters.StandardLoadouts ?? Array.Empty<StandardLoadout>())
            .Select(p => new StandardLoadout { Name=p.Name, disabled=p.disabled, FuelRatio=p.FuelRatio,
                loadout=new Loadout(p.loadout.mounts.Concat(new[]{Loadout.Mount.Empty}).ToList()) })
            .Concat(presets)
            .Concat(full.weaponOptions.Where(w => w).Select(w => Preset(w.mountName, null, null, w))).ToArray();
    }

    // The optional hangar preset menu reads named sections from its own config.
    // Seed each supplied preset once, preserving edits, deletions, and the active preset.
    internal static void Install(Harmony harmony)
    {
        harmony.PatchAll(typeof(ScopeOptions));
        harmony.PatchAll(typeof(ScopePresetSelection));
        harmony.PatchAll(typeof(ScopeSavedLoadout));
        harmony.PatchAll(typeof(ScopeHangarRequest));
        harmony.PatchAll(typeof(ScopeMountedLoadout));
        harmony.Patch(AccessTools.Method(typeof(Hardpoint),nameof(Hardpoint.SpawnMount)),
            prefix:new HarmonyMethod(typeof(Fs20ELoadouts),nameof(FitEModel)) {priority=Priority.Last});
        var io = AccessTools.TypeByName("LoadoutPresets.PresetIO");
        if (io == null) return;
        harmony.Patch(AccessTools.Method(io,"ListPresets"), prefix:new HarmonyMethod(typeof(Fs20ELoadouts),nameof(SeedMenu)));
    }

    private static void ExcludeCombinedOptions(HardpointSet group)
    {
        var options = group?.weaponOptions;
        if (options != null && options.Exists(mount => Fs20EFullBay.IsCombinedMount(mount) && !Fs20EFullBay.AllowsCombinedMount(group, mount)))
            group.weaponOptions = options.FindAll(mount => !Fs20EFullBay.IsCombinedMount(mount) || Fs20EFullBay.AllowsCombinedMount(group, mount));
    }

    private static void ScopeCombinedLoadout(WeaponManager manager, Loadout loadout)
    {
        var groups = manager ? manager.hardpointSets : null;
        var weapons = loadout?.mounts;
        if (groups == null || weapons == null) return;

        for (int i = 0; i < weapons.Count; i++)
            if (Fs20EFullBay.IsCombinedMount(weapons[i].WeaponMount) &&
                (i >= groups.Length || !Fs20EFullBay.AllowsCombinedMount(groups[i], weapons[i].WeaponMount)))
                weapons[i] = default;
    }

    [HarmonyPatch(typeof(WeaponSelector), "PopulateOptions")]
    private static class ScopeOptions
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(HardpointSet __2) => ExcludeCombinedOptions(__2);
    }

    [HarmonyPatch(typeof(WeaponSelector), nameof(WeaponSelector.SetValue))]
    private static class ScopePresetSelection
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(HardpointSet ___hardpointSet, ref WeaponMount __0)
        {
            // Preset importers can append globally resolved mounts without rebuilding the dropdown first.
            if (!Fs20EFullBay.IsCombinedMount(__0) || Fs20EFullBay.AllowsCombinedMount(___hardpointSet, __0)) return;
            ExcludeCombinedOptions(___hardpointSet);
            __0 = null;
        }
    }

    [HarmonyPatch(typeof(SavedLoadout), nameof(SavedLoadout.CreateLoadout), new[] { typeof(WeaponManager) })]
    private static class ScopeSavedLoadout
    {
        private static void Postfix(WeaponManager __0, Loadout __result) => ScopeCombinedLoadout(__0, __result);
    }

    [HarmonyPatch(typeof(Airbase), nameof(Airbase.TrySpawnAircraft))]
    private static class ScopeHangarRequest
    {
        private static void Prefix(AircraftDefinition __1, Loadout __3)
        {
            var manager = __1 && __1.unitPrefab ? __1.unitPrefab.GetComponent<Aircraft>()?.weaponManager : null;
            ScopeCombinedLoadout(manager, __3);
        }
    }

    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SpawnWeapons))]
    private static class ScopeMountedLoadout
    {
        private static void Prefix(WeaponManager __instance, Aircraft ___aircraft) =>
            ScopeCombinedLoadout(__instance, ___aircraft ? ___aircraft.loadout : null);
    }

    // The family resolves left and right prefabs in its prefix. Place those
    // game models at the two authored pivots in the E's straight central bay.
    static void FitEModel(Hardpoint __instance,Aircraft __0,NativeMount __1)
    {
        if (!__0 || !__0.definition || !Fs20EPlugin.IsEFamily(__0.definition.jsonKey) || !__1.WeaponMount) return;
        int side=__1.WeaponMount.jsonKey=="JP_FS20_INTERNAL_AUGER_L" ? -1 : __1.WeaponMount.jsonKey=="JP_FS20_INTERNAL_AUGER_R" ? 1 : 0;
        var pos=new Vector3(side*.26f,-1.05f,.0088312f);
        if (side==0)
        {
            if(__1.WeaponMount.jsonKey!="bomb_500_glide_internalx1" || !__instance.part.name.StartsWith("weaponBay_")) return;
            side=__instance.part.name.EndsWith("_L") ? -1 : 1;
            pos=new Vector3(side*.4f,-1.03557f,-.15708f);
            var model=__1.WeaponMount.prefab.GetComponentInChildren<MountedMissile>(true);
            pos-=__1.WeaponMount.prefab.transform.InverseTransformPoint(model.transform.position);
        }
        __instance.transform.SetPositionAndRotation(__0.transform.TransformPoint(pos),__0.transform.rotation);
    }

    static readonly HashSet<AircraftDefinition> seeded = new HashSet<AircraftDefinition>();
    static void SeedMenu(AircraftDefinition __0)
    {
        if (!__0 || !Fs20EPlugin.IsEFamily(__0.jsonKey) || seeded.Contains(__0)) return;
        var cfg=(ConfigFile)AccessTools.Field(AccessTools.TypeByName("LoadoutPresets.Plugin"),"Cfg").GetValue(null);
        var io=AccessTools.TypeByName("LoadoutPresets.PresetIO");
        var section=AccessTools.Method(io,"PresetSection");
        var saved=AccessTools.Method(io,"IsSaved");
        var baseName=(string)AccessTools.Method(io,"BaseSection").Invoke(null,new object[]{__0});
        bool auto=cfg.SaveOnConfigSet;
        try
        {
            cfg.SaveOnConfigSet=false;
            var installed=cfg.Bind(baseName,"FS20EFactoryPresets",0,"Built-in preset revision supplied by FS-20E.");
            if (installed.Value<3)
            {
                foreach (var preset in __0.aircraftParameters.StandardLoadouts.Where(p=>p.Name.StartsWith(Prefix,StringComparison.Ordinal)))
                {
                    object[] args={__0,preset.Name};
                    if ((bool)saved.Invoke(null,args)) continue;
                    string name=(string)section.Invoke(null,args);
                    for (int i=0;i<preset.loadout.mounts.Count;i++)
                        cfg.Bind(name,"Hardpoint_"+i,"","").Value=preset.loadout.mounts[i].WeaponMount?.jsonKey??"";
                    cfg.Bind(name,"Fuel",1f,"").Value=preset.FuelRatio;
                    cfg.Bind(name,"Saved",false,"").Value=true;
                }
                installed.Value=3;
                cfg.Save();
            }
            seeded.Add(__0);
        }
        finally {cfg.SaveOnConfigSet=auto;}
    }
}
