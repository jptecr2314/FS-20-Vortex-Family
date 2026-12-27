using System;
using System.Linq;
using Mirage;
using UnityEngine;
using Object = UnityEngine.Object;

namespace JpT.NuclearOption.VortexConventional
{
    internal static class Fq20Airframe
    {
        internal const string Key = "JP_FQ20_A";
        internal const int Hash = 0x6A20F701;

        internal static AircraftDefinition Register(Encyclopedia encyclopedia, AircraftDefinition donor, bool strategic=false)
        {
            string id=strategic ? AnBay.Key : Key;
            string title=strategic ? AnBadge.Name : "FQ-20A";
            int hash=strategic ? AnBay.Hash : Hash;
            if (Encyclopedia.Lookup.TryGetValue(id, out var existing))
                return existing as AircraftDefinition ?? throw new InvalidOperationException("FQ-20A key is occupied.");
            if (!donor || !donor.unitPrefab || donor.jsonKey != Fs20AirframeA.Key)
                throw new InvalidOperationException("FQ-20A requires the conventional FS-20A donor.");
            if (encyclopedia.IndexLookup.OfType<UnitDefinition>().Any(definition => definition && definition.unitPrefab &&
                definition.unitPrefab.TryGetComponent<NetworkIdentity>(out var identity) && identity.PrefabHash == hash))
                throw new InvalidOperationException("FQ-20A prefab hash is occupied.");

            var holder = new GameObject("FQ-20A templates");
            holder.SetActive(false);
            if (Application.isPlaying) Object.DontDestroyOnLoad(holder);
            AircraftDefinition definitionCopy = null;
            AircraftParameters parameters = null;
            try
            {
                var prefab = Object.Instantiate(donor.unitPrefab, holder.transform, false);
                prefab.name = id;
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
                parameters.aircraftName = title;
                definitionCopy = Object.Instantiate(donor);
                definitionCopy.name = definitionCopy.jsonKey = id;
                definitionCopy.unitName = definitionCopy.code = title;
                definitionCopy.description = "Remotely piloted FS-20A with a stabilized cockpit view and a compact articulated camera mounted on the original seat. The operator retains full control authority under positive and negative G. Pitch uses a rate command and the airframe retains native structural damage and separation.";
                definitionCopy.aircraftParameters = parameters;
                definitionCopy.unitPrefab = prefab;
                Fs20VariantPricing.Apply(definitionCopy);
                ((Unit)aircraft).definition = definitionCopy;
                prefab.GetComponent<NetworkIdentity>().PrefabHash = hash;
                if(strategic) AnBay.Configure(encyclopedia,definitionCopy,aircraft,holder.transform);

                // Keep the donor's suspension, joints, aerodynamic parts and mass.
                prefab.SetActive(true);
                encyclopedia.aircraft.Add(definitionCopy);
                Encyclopedia.Lookup.Add(id, definitionCopy);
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
                    if (Encyclopedia.Lookup.TryGetValue(id, out var registered) && registered == definitionCopy)
                        Encyclopedia.Lookup.Remove(id);
                    Object.Destroy(definitionCopy);
                }
                if (parameters) Object.Destroy(parameters);
                Object.Destroy(holder);
                throw;
            }
        }
    }

    // The native Pilot owns the controls and network seat until the AI exits.
    public sealed class Fq20Unmanned : MonoBehaviour
    {
        internal readonly Fs20EPlayerLaw PitchIncidence = new Fs20EPlayerLaw();
        private Aircraft aircraft;
        private bool exitQueued;
        private bool released;
        private float nextStructuralCheck;

        private void Awake() => aircraft = GetComponent<Aircraft>();

        internal void QueueAiExit()
        {
            if (released || !aircraft.IsServer || aircraft.disabled || aircraft.pilots == null || aircraft.pilots.Length == 0) return;
            var pilot = aircraft.pilots[0];
            if (!IsAutonomous(pilot)) return;
            if (pilot.currentState is AIPilotCombatModes || pilot.currentState is AIPilotTaxiState ||
                pilot.currentState is AIPilotTakeoffState || pilot.currentState is AIPilotLandingState ||
                pilot.currentState is AIPilotShortLandingState)
                exitQueued = true;
        }

        private bool IsAutonomous(Pilot pilot) =>
            pilot && !aircraft.Player && !pilot.player && !pilot.playerControlled &&
            !(pilot.currentState is PilotPlayerState);

        private void FixedUpdate()
        {
            // Read the authoritative disabled bit directly. Its SyncVar hook
            // runs in the host/client path, but not on a dedicated server.
            if (released || !aircraft.IsServer || aircraft.pilots == null || aircraft.pilots.Length == 0) return;
            bool requested = exitQueued;
            exitQueued = false;
            if (!requested && !aircraft.disabled && Time.fixedTime < nextStructuralCheck) return;
            nextStructuralCheck = Time.fixedTime + .25f;
            var pilot = aircraft.pilots[0];
            if (!IsAutonomous(pilot) || (!requested && pilot.currentState == null)) return;

            // Reuse the native fighter's breakup threshold. A drone need not
            // wait for the minimum ejection altitude or a complete stop.
            bool breakup = !aircraft.disabled && aircraft.partDamageTracker != null &&
                aircraft.partDamageTracker.GetDetachedRatio() > .12f;
            if (!requested && !aircraft.disabled && !breakup) return;

            released = true;
            bool recover = !aircraft.disabled && !breakup && Fq20FlightControl.CanRecoverOnGround(aircraft);
            pilot.SwitchState(null);
            // The native state releases the pilot job without spawning a seat.
            pilot.SetEjected();
            var inputs = aircraft.GetInputs();
            inputs.pitch = inputs.roll = inputs.yaw = inputs.customAxis1 = 0f;
            inputs.throttle = -1f;
            inputs.brake = recover ? 1f : 0f;
            aircraft.FilterInputs();

            if (aircraft.disabled) return; // Native damage already did the bookkeeping.
            if (recover)
                aircraft.ReturnToInventory();
            else
            {
                if (aircraft.unitState < Unit.UnitState.Abandoned)
                    aircraft.ChangeUnitState(Unit.UnitState.Abandoned);
                aircraft.DisableUnit();
            }
        }
    }
}
