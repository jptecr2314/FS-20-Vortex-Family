using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

internal static class Fs20EFullBay
{
    internal const string GroupName = "Full internal bay";
    private const string MountPrefix = "JP_FS20E_FULL_";

    internal static bool IsCombinedMount(WeaponMount mount) =>
        mount && mount.jsonKey != null && (mount.jsonKey.StartsWith(MountPrefix, StringComparison.Ordinal) ||
            mount.jsonKey == Japensou.NuclearOption.Fs20EEscort.Ef20gTanks.AradFourKey);

    internal static bool AllowsCombinedMount(HardpointSet group, WeaponMount mount)
    {
        if (!IsDedicatedGroup(group)) return false;
        if (mount.jsonKey != Japensou.NuclearOption.Fs20EEscort.Ef20gTanks.AradFourKey) return true;
        return group.hardpoints[0].transform.GetComponent<Fs20EFullBayStation>().AllowsAradFour;
    }

    internal static bool IsDedicatedGroup(HardpointSet group)
    {
        if (group?.name != GroupName || group.hardpoints?.Count != 1) return false;
        var anchor = group.hardpoints[0]?.transform;
        return anchor && anchor.TryGetComponent<Fs20EFullBayStation>(out _);
    }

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
        // The native preview can reparent parts while keeping the hardpoint's anchor.
        string side = reference.part.name;
        string mirror = side == "weaponBay_L" ? "weaponBay_R" :
            side == "weaponBay_R" ? "weaponBay_L" : null;
        var opposite = bays.SelectMany(b => b.hardpoints).Select(h => h.part)
            .FirstOrDefault(part => part && part.name == mirror);
        if (!opposite) throw new InvalidDataException("FS-20E mirrored mass owner missing");
        anchor.gameObject.AddComponent<Fs20EFullBayStation>().Bind(opposite);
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
            name = GroupName, hardpoints = new List<Hardpoint> { point },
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
        plane.gameObject.AddComponent<Fs20EBaySignature>().Bind(plane, point.bayDoors);
        return group;
    }

    static WeaponMount Register(Encyclopedia encyclopedia, Layout layout)
    {
        string key = MountPrefix + layout.donor;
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
            copy.gameObject.AddComponent<Fs20EFullBayRound>().Side = position[0] > 0 ? 1 : -1;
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
        mount.mass = model.info.massPerRound * mount.ammo;
        mount.emptyMass = 0;
        // The clean signature represents the closed internal hold.
        mount.RCS = mount.emptyRCS = 0f;
        mount.emptyCost = 0;
        mount.dontAutomaticallyAddToEncyclopedia = true;
        Encyclopedia.WeaponLookup.Add(key,mount);
        encyclopedia.weaponMounts.Add(mount);
        ((INetworkDefinition)mount).LookupIndex = encyclopedia.IndexLookup.Count;
        encyclopedia.IndexLookup.Add(mount);
        return mount;
    }
}

public sealed class Fs20EFullBayStation : MonoBehaviour
{
    [SerializeField] UnitPart oppositeBay;
    [SerializeField] bool allowsAradFour;
    internal bool AllowsAradFour => allowsAradFour;
    internal void EnableAradFour() => allowsAradFour = true;
    internal void Bind(UnitPart owner) => oppositeBay = owner;

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(Hardpoint), nameof(Hardpoint.ModifyMass), new[] { typeof(float) }),
            prefix: new HarmonyMethod(typeof(Fs20EFullBayStation), nameof(RouteInventoryMass)));
    }

    static bool RouteInventoryMass(Hardpoint __instance, float __0)
    {
        if (!__instance.transform || !__instance.transform.TryGetComponent<Fs20EFullBayStation>(out var station))
            return true;
        // The inventory spans both bays. Preserve the native mount owner
        // and doors, but distribute every native mass delta over the pair.
        // This retains the fore/aft station and avoids assigning the entire
        // load to one side's rigidbody.
        var primary = __instance.part;
        var opposite = station.oppositeBay;
        // Simplified physics shares a rigidbody, but each UnitPart still owns its mass.
        // Split the payload now so promotion to full physics retains both dry masses.
        if (!primary || !opposite || primary == opposite || !primary.rb || !opposite.rb)
            return true;
        if (__0 != 0f)
        {
            float half = .5f * __0;
            primary.ModifyMass(half);
            opposite.ModifyMass(__0 - half);
        }
        return false;
    }
}

public sealed class Fs20EFullBayRound : MonoBehaviour
{
    [SerializeField] internal int Side;
}

public sealed class Fs20EBaySignature : MonoBehaviour
{
    [SerializeField] Aircraft aircraft;
    [SerializeField] BayDoor[] doors;
    [SerializeField] UnitPart[] owners;
    static readonly HarmonyLib.AccessTools.FieldRef<BayDoor, float> OpenAmount =
        HarmonyLib.AccessTools.FieldRefAccess<BayDoor, float>("openAmount");
    // Full opening of both doors is the second third of the same radar interval.
    const float DoorContribution = 0.00033f;
    float applied;

    internal void Bind(Aircraft owner, BayDoor[] bayDoors)
    {
        aircraft = owner;
        doors = bayDoors;
        owners = bayDoors.Select(d => d.GetComponentInParent<UnitPart>(true)).ToArray();
    }

    void FixedUpdate()
    {
        if (!aircraft || doors == null) return;
        float extra = 0f;
        for (int i = 0; i < doors.Length; i++)
        {
            if ((owners[i] && owners[i].IsDetached()) || !doors[i]) extra += DoorContribution;
            else extra += DoorContribution * Mathf.Clamp01(OpenAmount(doors[i]));
        }
        if (extra == applied) return;
        aircraft.ModifyRCS(extra - applied);
        applied = extra;
    }

    void OnDisable()
    {
        if (aircraft && applied != 0f) aircraft.ModifyRCS(-applied);
        applied = 0f;
    }
}
