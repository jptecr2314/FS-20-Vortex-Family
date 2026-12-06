using System;
using System.Linq;
using HarmonyLib;
using Japensou.NuclearOption.VortexConventional;
using UnityEngine;

internal static class Fs20EFlightProfile
{
    // Engine output, fuel demand and seeker-visible heat are tuned independently.
    const float DryRatio = 1.12f;
    const float BurnerRatio = 1.16f;
    const float ExFuelRatio = 1.20f;
    const float ExInfraredRatio = .80f;
    const float ManeuverLimit = 10f;

    internal static void Apply(Aircraft aircraft, AircraftDefinition definition, AircraftDefinition donor, bool ex)
    {
        float thrustMultiplier = ex ? Fs20EPlugin.ExThrustMultiplier : 1f;
        float fuelMultiplier = ex ? ExFuelRatio : 1f;
        foreach (var jet in aircraft.GetComponentsInChildren<Turbojet>(true))
        {
            jet.maxThrust *= DryRatio * thrustMultiplier;
            Set(jet, "maxSpeed", 535f);
            Scale(jet, "fuelConsumptionMin", fuelMultiplier);
            Scale(jet, "fuelConsumptionMax", DryRatio * fuelMultiplier);
            var nozzles = (JetNozzle[])AccessTools.Field(typeof(Turbojet), "nozzles").GetValue(jet);
            foreach (var nozzle in nozzles)
            {
                if (ex)
                {
                    Scale(nozzle, "IRMin", ExInfraredRatio);
                    Scale(nozzle, "IRMax", ExInfraredRatio);
                }
                var stages = (Array)AccessTools.Field(typeof(JetNozzle), "afterburners").GetValue(nozzle);
                for (int index = 0; index < stages.Length; index++)
                {
                    var stage = stages.GetValue(index);
                    Scale(stage, "thrust", BurnerRatio * thrustMultiplier);
                    Scale(stage, "fuelConsumption", BurnerRatio * fuelMultiplier);
                    if (ex) Scale(stage, "IRIntensity", ExInfraredRatio);
                    stages.SetValue(stage, index);
                }
            }
        }

        var fbw = aircraft.GetComponentInChildren<ControlsFilter>(true).GetFlyByWire();
        Set(fbw, "gLimitPositive", ManeuverLimit);
        Set(fbw, "alphaLimiter", 32f);
        Set(fbw, "maxRollAngularVel", 4.65f);
        Set(fbw, "maxPitchAngularVel", .89f);
        // The twin-jet E and its canards have a different pitch response from the A.
        // Lower the native rate-loop gains so the servo settles under a held pull.
        Set(fbw, "pFactorFast", 6.8f);
        Set(fbw, "dFactorFast", .4f);
        Set(fbw, "cornerSpeed", 160f);
        var plan = definition.aircraftParameters;
        plan.takeoffSpeed = 104f;
        // The native landing state scales these maximum-weight references by
        // sqrt(actual mass / maximum weight). At the E's 70% fuel test mass
        // a lower reference let it bleed below its nominal stall in the turn.
        plan.landingSpeed = plan.shortLandingSpeed = 118f;
        plan.approachSpeed = 132f;
        plan.cornerSpeed = 210f;
        plan.turningRadius = 1750f;
        // Native FinalTurn caps its energy controller at cruiseThrottle.
        // At the donor's 39% cap the extended-gear turn decayed to 63 m/s.
        plan.cruiseThrottle = .65f;

        // The selector uses nominal estimates. Aerodynamic forces still come
        // from the game, including the two independent canard surfaces.
        float area = WingArea(aircraft.gameObject);
        float donorArea = WingArea(donor.unitPrefab);
        var info = definition.aircraftInfo;
        info.stallSpeed = donor.aircraftInfo.stallSpeed * Mathf.Sqrt(
            info.emptyWeight / donor.aircraftInfo.emptyWeight * donorArea / area);
        // Rounded clean TAS from the 6,500 m native level-flight acceptance run.
        info.maxSpeed = 1930f;
        info.maneuverability = ManeuverLimit;

        // The A-only runway estimator has no coefficients for this twin-jet
        // configuration. Keep the E on the game's native runway scheduler.
        Fs20EEnvelopeProtection.Bind(aircraft);
        var planner = aircraft.GetComponent<Fs20TakeoffPlanner>();
        if (planner) UnityEngine.Object.DestroyImmediate(planner);
        // The A's input modifier also writes its own load limit on every
        // physics tick. Leave the E's pitch and roll on its native FBW.
        var donorController = aircraft.GetComponent<Fs20AFlightController>();
        if (donorController) UnityEngine.Object.DestroyImmediate(donorController);
    }

    static float WingArea(GameObject prefab) =>
        prefab.GetComponentsInChildren<AeroPart>(true).Sum(part => Mathf.Max(0, part.GetWingArea()));

    static void Set(object node, string key, float value) =>
        AccessTools.Field(node.GetType(), key).SetValue(node, value);

    static void Scale(object node, string key, float ratio)
    {
        var field = AccessTools.Field(node.GetType(), key);
        field.SetValue(node, (float)field.GetValue(node) * ratio);
    }
}
