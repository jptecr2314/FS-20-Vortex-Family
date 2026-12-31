using System;
using System.IO;
using System.Linq;
using JpT.NuclearOption.VortexConventional;
using FS20EFuelStudy;
using HarmonyLib;
using JpT.NuclearOption.Fs20E;
using Mirage;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;

public static class Fs20EPlugin
{
    public const string Key = "JP_FS20_E";
    public const int Hash = 0x6A20E751;
    internal const string ExKey = "JP_FS20_EX";
    internal const int ExHash = 0x6A20E752;
    internal const float ExThrustMultiplier = 1.75f;
    const string DonorKey = "JP_FS20_A";

    internal static bool Install(Harmony harmony, Fs20Modules modules)
    {
        // Failure of a presentation feature cannot suppress engines, controls or stores.
        bool ready = modules.Run(Fs20Modules.Strike, "differential thrust", () => Fs20EDifferentialThrust.Install(harmony), true);
        if (!modules.Run(Fs20Modules.Strike, "EX split controls", () => Fs20ExSplitControl.Install(harmony), true))
            modules.Block(ExKey);
        modules.Run(Fs20Modules.Ai, "EX post-stall", () => Fs20ExAiPostStall.Install(harmony), true);
        ready &= modules.Run(Fs20Modules.Strike, "envelope", () => Fs20EEnvelopeProtection.Install(harmony), true);
        ready &= modules.Run(Fs20Modules.Strike, "canards", () => Fs20ENativeCanard.Install(harmony), true);
        modules.Run(Fs20Modules.Hud, "strike displays", () => Fs20EPresentation.Install(harmony));
        ready &= modules.Run(Fs20Modules.Strike, "seats", () => Fs20ECrew.Install(harmony), true);
        ready &= modules.Run(Fs20Modules.Strike, "loadouts", () => Fs20ELoadouts.Install(harmony), true);
        ready &= modules.Run(Fs20Modules.Strike, "bay", () => Fs20EFullBayStation.Install(harmony), true);
        return ready;
    }

    internal static bool IsEFamily(string key) => key == Key || key == ExKey || key == JpT.NuclearOption.Fs20EEscort.Ef20gTanks.AircraftKey;

    public static AircraftDefinition Register(Encyclopedia encyclopedia) => Register(encyclopedia, false);

    internal static AircraftDefinition RegisterEx(Encyclopedia encyclopedia) => Register(encyclopedia, true);

    static AircraftDefinition Register(Encyclopedia encyclopedia, bool ex)
    {
        string key = ex ? ExKey : Key;
        int prefabHash = ex ? ExHash : Hash;
        string code = ex ? "FS-20EX" : "FS-20E";
        if (Encyclopedia.Lookup.TryGetValue(key, out var existing))
        {
            if (existing is AircraftDefinition own && own.unitPrefab &&
                own.unitPrefab.GetComponent<NetworkIdentity>().PrefabHash == prefabHash &&
                encyclopedia.aircraft.Contains(own) && encyclopedia.IndexLookup.Contains(own)) return own;
            throw new InvalidOperationException(code + " key already occupied or incomplete.");
        }
        if (!Encyclopedia.Lookup.TryGetValue(DonorKey, out var value) ||
            !(value is AircraftDefinition donor) || !donor.unitPrefab || donor.aircraftParameters.verticalLanding)
            throw new InvalidOperationException("Completed conventional FS-20A donor missing.");
        if (encyclopedia.IndexLookup.OfType<UnitDefinition>().Any(d => d && d.unitPrefab &&
            d.unitPrefab.TryGetComponent<NetworkIdentity>(out var identity) && identity.PrefabHash == prefabHash))
            throw new InvalidOperationException(code + " prefab hash already occupied.");

        var holder = new GameObject(code + " template");
        holder.SetActive(false);
        if (Application.isPlaying) Object.DontDestroyOnLoad(holder);
        AircraftDefinition definition = null;
        AircraftParameters parameters = null;
        try
        {
            var prefab = Object.Instantiate(donor.unitPrefab, holder.transform, false);
            prefab.name = key;
            var aircraft = prefab.GetComponent<Aircraft>();
            if (!aircraft || prefab.GetComponentInChildren<SwivelDuctSystem>(true))
                throw new InvalidOperationException("Unexpected native donor systems.");
            float extraMass = Fs20ESystems.Configure(aircraft);
            using (var stream = typeof(Fs20EPlugin).Assembly.GetManifestResourceStream("Fs20EFuelPlan.json"))
            using (var reader = new StreamReader(stream ?? throw new FileNotFoundException("Fs20EFuelPlan.json")))
                Fs20EFuelPlan.Apply(prefab.transform, JsonConvert.DeserializeObject<FuelPlan>(reader.ReadToEnd()));

            parameters = Object.Instantiate(donor.aircraftParameters);
            parameters.aircraftName = ex ? "FS-20EX" : "FS-20E Strike Vortex";
            Fs20ELoadouts.Apply(encyclopedia, aircraft, parameters);
            definition = Object.Instantiate(donor);
            definition.name = definition.jsonKey = key;
            definition.code = code;
            // First third of the measured detection-distance interval from clean B/C to a native external pair.
            definition.radarSize = donor.radarSize * 1.49f;
            definition.unitName = parameters.aircraftName;
            Fs20VariantPricing.Apply(definition);
            definition.description = ex ? "Experimental Strike Vortex with uprated twin engines and four split flaperons." : "The FS-20E Strike Vortex takes the Vortex family deep into strike territory. Twin engines carry a heavy internal load, canards keep the nose responsive, and a second crew station puts another pair of eyes on the mission. Choose Full internal bay in the loadout screen to use the combined hold.";
            definition.unitPrefab = prefab;
            definition.aircraftParameters = parameters;
            // The three extended tire contact patches are coplanar in the
            // exported E. SpawnPreview and Hangar use these definition fields.
            definition.restRotation = Vector3.zero;
            var offset = definition.spawnOffset;
            offset.y = 2.372f;
            definition.spawnOffset = offset;
            var info = donor.aircraftInfo;
            definition.aircraftInfo = new AircraftInfo {
                emptyWeight = info.emptyWeight + extraMass, maxWeight = info.maxWeight,
                maxSpeed = info.maxSpeed, stallSpeed = info.stallSpeed, maneuverability = info.maneuverability
            };
            ((Unit)aircraft).definition = definition;
            definition.aircraftInfo.emptyWeight += FitCompactWing(aircraft);
            Fs20EVisual.Apply(prefab);
            Fs20ECrew.ConfigureCrew(aircraft);
            Fs20EPilotPanel.Configure(aircraft);
            Fs20ESystems.FitCockpitControls(aircraft);
            Fs20ESystems.FitCanopyCollider(prefab.transform);
            definition.aircraftInfo.emptyWeight += Fs20ENativeCanard.Bind(aircraft);
            Fs20EFlightProfile.Apply(aircraft, definition, donor, ex);
            if (ex) FitSplitFlaperons(prefab.transform);
            Fs20EVapor.Apply(aircraft);
            Fs20ENetwork.Configure(aircraft);
            Fs20ESystems.BindPropulsionColliders(prefab.transform);
            Fs20EPresentation.Apply(definition);
            definition.mass = prefab.GetComponentsInChildren<UnitPart>(true).Sum(p => p.GetMass());
            prefab.GetComponent<NetworkIdentity>().PrefabHash = prefabHash;
            prefab.SetActive(true);
            ((INetworkDefinition)definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.aircraft.Add(definition);
            Encyclopedia.Lookup.Add(key, definition);
            encyclopedia.IndexLookup.Add(definition);
            VortexConventionalPlugin.ReportAssetState($"Registered {code}: {key}, native twin engines, tandem crew, 3000 kg fuel.");
            return definition;
        }
        catch
        {
            if (definition)
            {
                encyclopedia.aircraft.Remove(definition);
                encyclopedia.IndexLookup.Remove(definition);
                if (Encyclopedia.Lookup.TryGetValue(key, out var attempted) && attempted == definition)
                    Encyclopedia.Lookup.Remove(key);
                Object.Destroy(definition);
            }
            if (parameters) Object.Destroy(parameters);
            Object.Destroy(holder);
            throw;
        }
    }

    static void FitSplitFlaperons(Transform root)
    {
        var surfaces = root.GetComponentsInChildren<ControlSurface>(true);
        var liner = CreateFlaperonLiner(root);
        foreach (string side in new[] { "L", "R" })
            foreach (string station in new[] { "aileron_", "elevator_" })
            {
                var surface = surfaces.Single(control => control.name == station + side);
                float sign = Mathf.Sign(root.InverseTransformPoint(surface.transform.position).x);
                if (sign != (side == "L" ? -1f : 1f))
                    throw new InvalidOperationException("Unexpected FS-20EX flaperon station: " + surface.name);
                Fs20NAGeometry.InstallSplit(root, surface, sign, "FS20EX", liner);
                Fs20ExSplitControl.Bind(surface, sign, station == "aileron_");
            }
    }

    static Material CreateFlaperonLiner(Transform root)
    {
        // Keep the same maps and shader as the stock wheel-well/bay panels.
        var donor = root.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials)
            .First(m => m && m.name == "jet_mechanical");
        var material = new Material(donor) { name = "FS20EX | flaperon liner" };
        material.SetColor("_BaseColor",new Color(.21f,.233f,.25f,1f));
        material.SetColor("_EmissionColor",Color.black);
        material.SetFloat("_Smoothness",.29f);
        material.SetFloat("_Cull",0f);
        material.SetFloat("_AlphaClip",0f);
        material.DisableKeyword("_ALPHATEST_ON");
        material.DisableKeyword("_EMISSION");
        material.SetOverrideTag("RenderType","Opaque");
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
        return material;
    }

    static float FitCompactWing(Aircraft aircraft)
    {
        const float rootStation = 2.8f;
        const float halfSpan = 4.6574888f;
        const float extension = .5f;
        const float innerStation = 2.9f;
        const float outerStation = 4.1f;
        const float tipStation = 5.2f;
        var root = aircraft.transform;
        var positions = new[] {
            (name: "Inner wing pylons", x: innerStation),
            (name: "Outer wing pylons", x: outerStation),
            (name: "Wingtip rails", x: tipStation)
        }.SelectMany(station => aircraft.weaponManager.hardpointSets.Single(s => s.name == station.name)
            .hardpoints.Select(point => {
                var position = root.InverseTransformPoint(point.transform.position);
                position.x = Mathf.Sign(position.x) * station.x;
                return (point.transform, position);
            })).ToArray();

        Vector3 Widen(Vector3 point)
        {
            point.x += Mathf.Sign(point.x) * Mathf.Max(0f, Mathf.Abs(point.x) - rootStation)
                * extension / (halfSpan - rootStation);
            return point;
        }

        Vector3 RigidOffset(Transform node, Vector3 point)
        {
            float span = node.name.StartsWith("navLight", StringComparison.Ordinal) ? extension :
                node.name == "pylon_LL" || node.name == "pylon_RR" ? outerStation - 4.066f : innerStation - 2.56683f;
            return new Vector3(Mathf.Sign(point.x) * span, 0f, 0f);
        }

        float before = root.GetComponentsInChildren<UnitPart>(true).Sum(part => part.mass);
        // The authoring resource supplies the three display LODs. This pass
        // brings the donor's pivots, native aerodynamic parts and collision
        // meshes into the same coordinate system before binding that resource.
        foreach (string side in new[] { "L", "R" })
            foreach (string path in new[] { "wing1a_" + side, "engine/wing1b_" + side })
            {
                var branch = root.Find(path);
                if (!branch) throw new InvalidOperationException("Incomplete FS-20E wing rig: " + path);
                Fs20Geometry.Deform(root, branch, Widen, true, RigidOffset, scaleWingMass: true);
            }
        foreach (var station in positions)
            station.transform.position = root.TransformPoint(station.position);
        return root.GetComponentsInChildren<UnitPart>(true).Sum(part => part.mass) - before;
    }
}
