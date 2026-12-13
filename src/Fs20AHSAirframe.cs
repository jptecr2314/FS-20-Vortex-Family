using System;
using System.Linq;
using Mirage;
using UnityEngine;

namespace Japensou.NuclearOption.VortexConventional
{
    // Horizontal-tail counterpart built from the completed A, never from C.
    internal static class Fs20AHSAirframe
    {
        internal const string Key="JP_FS20_AHS";
        internal const int Hash=0x6A20A751;
        internal static AircraftDefinition Register(Encyclopedia encyclopedia,AircraftDefinition donor)
        {
            if(Encyclopedia.Lookup.TryGetValue(Key,out var old))return old as AircraftDefinition??throw new InvalidOperationException("AHS key occupied");
            if(donor==null||donor.jsonKey!=Fs20AirframeA.Key)throw new InvalidOperationException("AHS requires the completed A template");
            if(encyclopedia.IndexLookup.OfType<UnitDefinition>().Any(d=>d!=null&&d.unitPrefab!=null&&d.unitPrefab.TryGetComponent<NetworkIdentity>(out var n)&&n.PrefabHash==Hash))throw new InvalidOperationException("AHS prefab hash occupied");
            var holder=new GameObject("FS-20AHS templates");holder.SetActive(false);
            if(Application.isPlaying)UnityEngine.Object.DontDestroyOnLoad(holder);
            AircraftDefinition definition=null;AircraftParameters parameters=null;
            try
            {
                var prefab=UnityEngine.Object.Instantiate(donor.unitPrefab,holder.transform,false);prefab.name=Key;
                var aircraft=prefab.GetComponent<Aircraft>();
                if(aircraft==null||prefab.GetComponent<SwivelDuctSystem>()!=null||prefab.GetComponent<Fs20AFlightController>()==null||prefab.GetComponent<Fs20FlightController>()!=null)
                    throw new InvalidOperationException("AHS donor must retain the conventional A systems");
                Fs20ExteriorPaint.PreserveSelection(prefab.transform);
                float extra=Fs20CHSGeometry.Apply(prefab.transform,"Fs20AHS.json","AHS");
                try { Fs20TVapor.AddStabilators(prefab.transform,Key,Fs20AirframeA.Key); }
                catch(Exception ex) { Debug.LogWarning("FS20 stabilator mist unavailable: "+ex); }
                Fs20AHSControls.Configure(prefab.transform);
                parameters=UnityEngine.Object.Instantiate(donor.aircraftParameters);parameters.airfoils=donor.aircraftParameters.airfoils;
                parameters.aircraftName="FS-20AHS Vortex";
                prefab.GetComponent<Fs20TakeoffPlanner>().Variant="AHS"; // measured AHS force grid
                definition=UnityEngine.Object.Instantiate(donor);definition.name=definition.jsonKey=Key;
                definition.code="FS-20AHS";definition.unitName="FS-20AHS Vortex";
                definition.description="Runway-operated FS-20A with directly integrated, all-moving horizontal stabilators. Original A wings, fins, fuel, engine, stores, air-force liveries and energy-managed flight assistance; independently damageable and detachable tails.";
                definition.unitPrefab=prefab;definition.aircraftParameters=parameters;
                var info=donor.aircraftInfo;definition.aircraftInfo=new AircraftInfo{emptyWeight=info.emptyWeight+extra,maxSpeed=info.maxSpeed,stallSpeed=info.stallSpeed,maxWeight=info.maxWeight,maneuverability=info.maneuverability};
                definition.mass=prefab.GetComponentsInChildren<UnitPart>(true).Sum(p=>p.GetMass());
                Fs20VariantPricing.Apply(definition);((Unit)aircraft).definition=definition;
                prefab.GetComponent<NetworkIdentity>().PrefabHash=Hash;prefab.SetActive(true);
                encyclopedia.aircraft.Add(definition);Encyclopedia.Lookup.Add(Key,definition);
                ((INetworkDefinition)definition).LookupIndex=encyclopedia.IndexLookup.Count;encyclopedia.IndexLookup.Add(definition);
                VortexConventionalPlugin.ReportAssetState("FS-20AHS registered: A-derived; price "+definition.value+" million; added structure "+extra.ToString("F3")+" kg.");
                return definition;
            }
            catch
            {
                if(definition!=null){encyclopedia.aircraft.Remove(definition);encyclopedia.IndexLookup.Remove(definition);Encyclopedia.Lookup.Remove(Key);UnityEngine.Object.Destroy(definition);}
                if(parameters!=null)UnityEngine.Object.Destroy(parameters);UnityEngine.Object.Destroy(holder);throw;
            }
        }
    }
}
