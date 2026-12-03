using System;
using System.IO;
using System.Linq;
using Japensou.NuclearOption.VortexConventional;
using FS20EFuelStudy;
using HarmonyLib;
using Japensou.NuclearOption.Fs20E;
using Mirage;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;

public static class Fs20EPlugin
{
    public const string Key = "JP_FS20_E";
    public const int Hash = 0x6A20E751;
    const string DonorKey = "JP_FS20_A";

    internal static void Install(Harmony harmony)
    {
        Fs20EDifferentialThrust.Install(harmony);
        Fs20EEnvelopeProtection.Install(harmony);
        Fs20ENativeCanard.Install(harmony);
        Fs20EPresentation.Install(harmony);
        Fs20ECrew.Install(harmony);
        Fs20ELoadouts.Install(harmony);
    }

    public static AircraftDefinition Register(Encyclopedia encyclopedia)
    {
        if (Encyclopedia.Lookup.TryGetValue(Key, out var existing))
        {
            if (existing is AircraftDefinition own && own.unitPrefab &&
                own.unitPrefab.GetComponent<NetworkIdentity>().PrefabHash == Hash &&
                encyclopedia.aircraft.Contains(own) && encyclopedia.IndexLookup.Contains(own)) return own;
            throw new InvalidOperationException("FS-20E key already occupied or incomplete.");
        }
        if (!Encyclopedia.Lookup.TryGetValue(DonorKey, out var value) ||
            !(value is AircraftDefinition donor) || !donor.unitPrefab || donor.aircraftParameters.verticalLanding)
            throw new InvalidOperationException("Completed conventional FS-20A donor missing.");
        if (encyclopedia.IndexLookup.OfType<UnitDefinition>().Any(d => d && d.unitPrefab &&
            d.unitPrefab.TryGetComponent<NetworkIdentity>(out var identity) && identity.PrefabHash == Hash))
            throw new InvalidOperationException("FS-20E prefab hash already occupied.");

        var holder = new GameObject("FS-20E template");
        holder.SetActive(false);
        if (Application.isPlaying) Object.DontDestroyOnLoad(holder);
        AircraftDefinition definition = null;
        AircraftParameters parameters = null;
        try
        {
            var prefab = Object.Instantiate(donor.unitPrefab, holder.transform, false);
            prefab.name = Key;
            var aircraft = prefab.GetComponent<Aircraft>();
            if (!aircraft || prefab.GetComponentInChildren<SwivelDuctSystem>(true))
                throw new InvalidOperationException("Unexpected native donor systems.");
            float extraMass = Fs20ESystems.Configure(aircraft);
            using (var stream = typeof(Fs20EPlugin).Assembly.GetManifestResourceStream("Fs20EFuelPlan.json"))
            using (var reader = new StreamReader(stream ?? throw new FileNotFoundException("Fs20EFuelPlan.json")))
                Fs20EFuelPlan.Apply(prefab.transform, JsonConvert.DeserializeObject<FuelPlan>(reader.ReadToEnd()));

            parameters = Object.Instantiate(donor.aircraftParameters);
            parameters.aircraftName = "FS-20E Strike Vortex";
            Fs20ELoadouts.Apply(encyclopedia, aircraft, parameters);
            definition = Object.Instantiate(donor);
            definition.name = definition.jsonKey = Key;
            definition.code = "FS-20E";
            // First third of the measured detection-distance interval from clean B/C to a native external pair.
            definition.radarSize = donor.radarSize * 1.49f;
            definition.unitName = parameters.aircraftName;
            Fs20VariantPricing.Apply(definition);
            definition.description = "The FS-20E Strike Vortex takes the Vortex family deep into strike territory. Twin engines carry a heavy internal load, canards keep the nose responsive, and a second crew station puts another pair of eyes on the mission. Choose Full internal bay in the loadout screen to use the combined hold.";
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
            Fs20EVisual.Apply(prefab);
            Fs20ECrew.ConfigureCrew(aircraft);
            Fs20EPilotPanel.Configure(aircraft);
            Fs20ESystems.FitCockpitControls(aircraft);
            Fs20ESystems.FitCanopyCollider(prefab.transform);
            definition.aircraftInfo.emptyWeight += Fs20ENativeCanard.Bind(aircraft);
            Fs20EFlightProfile.Apply(aircraft, definition, donor);
            Fs20EVapor.Apply(aircraft);
            Fs20ENetwork.Configure(aircraft);
            Fs20ESystems.BindPropulsionColliders(prefab.transform);
            Fs20EPresentation.Apply(definition);
            definition.mass = prefab.GetComponentsInChildren<UnitPart>(true).Sum(p => p.GetMass());
            prefab.GetComponent<NetworkIdentity>().PrefabHash = Hash;
            prefab.SetActive(true);
            ((INetworkDefinition)definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.aircraft.Add(definition);
            Encyclopedia.Lookup.Add(Key, definition);
            encyclopedia.IndexLookup.Add(definition);
            VortexConventionalPlugin.ReportAssetState("Registered FS-20E: JP_FS20_E, native twin engines, tandem crew, 3000 kg fuel.");
            return definition;
        }
        catch
        {
            if (definition)
            {
                encyclopedia.aircraft.Remove(definition);
                encyclopedia.IndexLookup.Remove(definition);
                if (Encyclopedia.Lookup.TryGetValue(Key, out var attempted) && attempted == definition)
                    Encyclopedia.Lookup.Remove(Key);
                Object.Destroy(definition);
            }
            if (parameters) Object.Destroy(parameters);
            Object.Destroy(holder);
            throw;
        }
    }
}
