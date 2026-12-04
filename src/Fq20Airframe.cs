using System;
using System.Linq;
using Mirage;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Japensou.NuclearOption.VortexConventional
{
    internal static class Fq20Airframe
    {
        internal const string Key = "JP_FQ20_A";
        internal const int Hash = 0x6A20F701;

        internal static AircraftDefinition Register(Encyclopedia encyclopedia, AircraftDefinition donor)
        {
            if (Encyclopedia.Lookup.TryGetValue(Key, out var existing))
                return existing as AircraftDefinition ?? throw new InvalidOperationException("FQ-20A key is occupied.");
            if (!donor || !donor.unitPrefab || donor.jsonKey != Fs20AirframeA.Key)
                throw new InvalidOperationException("FQ-20A requires the conventional FS-20A donor.");
            if (encyclopedia.IndexLookup.OfType<UnitDefinition>().Any(definition => definition && definition.unitPrefab &&
                definition.unitPrefab.TryGetComponent<NetworkIdentity>(out var identity) && identity.PrefabHash == Hash))
                throw new InvalidOperationException("FQ-20A prefab hash is occupied.");

            var holder = new GameObject("FQ-20A templates");
            holder.SetActive(false);
            if (Application.isPlaying) Object.DontDestroyOnLoad(holder);
            AircraftDefinition definitionCopy = null;
            AircraftParameters parameters = null;
            try
            {
                var prefab = Object.Instantiate(donor.unitPrefab, holder.transform, false);
                prefab.name = Key;
                var aircraft = prefab.GetComponent<Aircraft>();
                var pilotAgent = aircraft.GetComponentsInChildren<Pilot>(true).Single();
                prefab.AddComponent<Fq20Unmanned>();
                prefab.AddComponent<Fq20Jamming>();
                var seat = pilotAgent.transform.Find("EjectionSeat");
                if (!seat) throw new InvalidOperationException("FQ-20A requires the native ejection seat.");
                Fq20FlightControl.HideOccupant(pilotAgent);
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                    Fq20Camera.Install(aircraft, seat);

                parameters = Object.Instantiate(donor.aircraftParameters);
                parameters.aircraftName = "FQ-20A";
                definitionCopy = Object.Instantiate(donor);
                definitionCopy.name = definitionCopy.jsonKey = Key;
                definitionCopy.unitName = definitionCopy.code = "FQ-20A";
                definitionCopy.description = "Remotely piloted FS-20A with a stabilized cockpit view and a compact articulated camera mounted on the original seat. The operator retains full control authority under positive and negative G. Pitch uses a rate command and the airframe retains native structural damage and separation.";
                definitionCopy.aircraftParameters = parameters;
                definitionCopy.unitPrefab = prefab;
                Fs20VariantPricing.Apply(definitionCopy);
                ((Unit)aircraft).definition = definitionCopy;
                prefab.GetComponent<NetworkIdentity>().PrefabHash = Hash;

                // Keep the donor's suspension, joints, aerodynamic parts and mass.
                prefab.SetActive(true);
                encyclopedia.aircraft.Add(definitionCopy);
                Encyclopedia.Lookup.Add(Key, definitionCopy);
                ((INetworkDefinition)definitionCopy).LookupIndex = encyclopedia.IndexLookup.Count;
                encyclopedia.IndexLookup.Add(definitionCopy);
                return definitionCopy;
            }
            catch
            {
                if (definitionCopy)
                {
                    encyclopedia.aircraft.Remove(definitionCopy);
                    encyclopedia.IndexLookup.Remove(definitionCopy);
                    if (Encyclopedia.Lookup.TryGetValue(Key, out var registered) && registered == definitionCopy)
                        Encyclopedia.Lookup.Remove(Key);
                    Object.Destroy(definitionCopy);
                }
                if (parameters) Object.Destroy(parameters);
                Object.Destroy(holder);
                throw;
            }
        }
    }

    // The native Pilot component still owns the controls and network seat.
    public sealed class Fq20Unmanned : MonoBehaviour { }
}
