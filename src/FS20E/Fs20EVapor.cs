using System;
using Japensou.NuclearOption.VortexConventional;
using System.Linq;
using HarmonyLib;
using UnityEngine;

internal static class Fs20EVapor
{
    internal static void Apply(Aircraft aircraft)
    {
        var native = aircraft.GetComponent<VaporEffect>();
        var emitters = AccessTools.Field(typeof(VaporEffect), "emitters");
        var old = aircraft.GetComponent<Fs20ManeuverVapor>();
        if (!old || !native) throw new InvalidOperationException("Missing FS-20A wing vapor donors.");
        var clouds = old.Clouds;
        var wings = clouds.Where(p => p && p.name.StartsWith("wingVapor_", StringComparison.Ordinal)).ToArray();
        if (wings.Length != 2) throw new InvalidOperationException("Expected two native wing sheets.");

        // The A donor removes these entries from VaporEffect to drive them
        // itself. Return the two original particle materials to the C builder.
        UnityEngine.Object.DestroyImmediate(old);
        foreach (var extra in clouds.Except(wings)) if (extra) UnityEngine.Object.DestroyImmediate(extra.gameObject);
        var originals = (VaporEmitter[])emitters.GetValue(native);
        emitters.SetValue(native, originals.Concat(wings.Select(p => new VaporEmitter { particles = p })).ToArray());

        var slats = aircraft.GetComponentsInChildren<Transform>(true)
            .Where(t => t.name.StartsWith("slatHinge_", StringComparison.Ordinal)).ToArray();
        if (slats.Length != 4) throw new InvalidOperationException("Incomplete E slat geometry.");
        Fs20TVapor.InstallConventionalSurfaces(aircraft.transform, Fs20EPlugin.Key, slats);
        if (!aircraft.GetComponent<Fs20TVapor>()) throw new InvalidOperationException("Missing FS-20E conformal vapor template.");
    }
}
