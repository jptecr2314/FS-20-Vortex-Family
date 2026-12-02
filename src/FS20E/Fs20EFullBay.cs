using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;

internal static class Fs20EFullBay
{
    sealed class Layout
    {
        public string label, donor;
        public float[] center;
        public float[][] positions;
    }

    static Vector3 Point(float[] p) => new Vector3(p[0],p[1],p[2]);

    internal static HardpointSet Add(Encyclopedia encyclopedia, Aircraft plane)
    {
        var manager = plane.weaponManager;
        var sets = manager.hardpointSets;
        var bays = sets.Where(s => s.name == "Weapon Bays (inner)" || s.name == "Weapon Bays (outer)").ToArray();
        if (bays.Length != 2) throw new InvalidDataException("FS-20E bay groups missing");
        var reference = bays[0].hardpoints[0];
        var anchor = new GameObject("FS-20E full bay inventory").transform;
        anchor.SetParent(reference.part.transform, false);
        anchor.SetPositionAndRotation(plane.transform.position, plane.transform.rotation);
        var point = new Hardpoint {
            transform = anchor, part = reference.part,
            HardpointIndex = sets.SelectMany(s => s.hardpoints).Max(h => h.HardpointIndex) + 1,
            bayDoors = bays.SelectMany(s => s.hardpoints).SelectMany(h => h.bayDoors).Distinct().ToArray(),
            BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>()
        };
        point.doorOpenDuration = reference.doorOpenDuration;
        var pylons = HarmonyLib.AccessTools.Field(typeof(Hardpoint), "pylonOptions");
        pylons.SetValue(point, Array.CreateInstance(pylons.FieldType.GetElementType(), 0));
        var group = new HardpointSet {
            name = "Full internal bay", hardpoints = new List<Hardpoint> { point },
            weaponOptions = new List<WeaponMount> { null },
            precludingHardpointSets = bays.Select(s => (byte)Array.IndexOf(sets,s)).ToList()
        };
        foreach (var bay in bays)
            bay.precludingHardpointSets = bay.precludingHardpointSets.Concat(new[]{checked((byte)sets.Length)}).Distinct().ToList();
        using (var stream = typeof(Fs20EFullBay).Assembly.GetManifestResourceStream("Fs20EBayInventory.json"))
        using (var reader = new StreamReader(stream))
            foreach (var layout in JsonConvert.DeserializeObject<Layout[]>(reader.ReadToEnd()))
                group.weaponOptions.Add(Register(encyclopedia,layout));
        manager.hardpointSets = sets.Concat(new[]{group}).ToArray();
        return group;
    }

    static WeaponMount Register(Encyclopedia encyclopedia, Layout layout)
    {
        string key = "JP_FS20E_FULL_" + layout.donor;
        if (Encyclopedia.WeaponLookup.TryGetValue(key,out var existing)) return existing;
        if (!Encyclopedia.WeaponLookup.TryGetValue(layout.donor, out var donor))
            donor = Resources.FindObjectsOfTypeAll<WeaponMount>().FirstOrDefault(w => w.jsonKey == layout.donor);
        if (!donor) throw new InvalidDataException("Missing vanilla FS-20E inventory asset: " + layout.donor);
        var model = donor.prefab.GetComponentsInChildren<MountedMissile>(true).First();
        var offset = donor.prefab.transform.InverseTransformPoint(model.transform.position) - Point(layout.center);
        var rotation = Quaternion.Inverse(donor.prefab.transform.rotation) * model.transform.rotation;
        var holder = new GameObject(key + " template");
        holder.SetActive(false);
        Object.DontDestroyOnLoad(holder);
        var wrapper = new GameObject(key);
        wrapper.transform.SetParent(holder.transform,false);
        foreach (var position in layout.positions)
        {
            var copy = Object.Instantiate(model.gameObject,wrapper.transform,false).transform;
            copy.localPosition = Point(position) + offset;
            copy.localRotation = rotation;
            copy.localScale = model.transform.lossyScale;
            // These are inventory visuals. RailLaunch spawns a separate native
            // projectile with its own colliders when a round leaves the bay.
            foreach (var shape in copy.GetComponentsInChildren<Collider>(true))
                if (!shape.isTrigger) shape.enabled = false;
        }
        var mount = Object.Instantiate(donor);
        // FactionHQ uses the asset name for mission restrictions; saves use jsonKey.
        mount.name = donor.name;
        mount.jsonKey = key;
        HarmonyLib.AccessTools.Field(typeof(WeaponMount), "disabled").SetValue(mount, false);
        mount.mountName = layout.label + " x" + layout.positions.Length;
        mount.prefab = wrapper;
        mount.ammo = layout.positions.Length;
        mount.mass = (donor.mass - donor.emptyMass) * mount.ammo / donor.ammo;
        mount.emptyMass = 0;
        mount.emptyCost = 0;
        mount.dontAutomaticallyAddToEncyclopedia = true;
        Encyclopedia.WeaponLookup.Add(key,mount);
        encyclopedia.weaponMounts.Add(mount);
        ((INetworkDefinition)mount).LookupIndex = encyclopedia.IndexLookup.Count;
        encyclopedia.IndexLookup.Add(mount);
        return mount;
    }
}

