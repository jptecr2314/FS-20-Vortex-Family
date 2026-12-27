using System.Collections.Generic;
using HarmonyLib;
using JpT.NuclearOption.VortexConventional;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The 0.35 donor owns eligibility, ignition, sounds, visor docking, startup
// markers and the reveal. Only touch its per-seat processed copy, never the
// shared BootSequence or the B's prefab. An air start doesn't reach this hook.
internal static class Fs20Startup
{
    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(BootHandler), "ProcessBootSequence"),
            postfix: new HarmonyMethod(typeof(Fs20Startup), nameof(Bind)));
    }

    static string Profile(string key)
    {
        switch (key)
        {
            case "JP_FS20_A": return "FS-20A / CTOL";
            case "JP_FS20_AHS": return "FS-20AHS / CTOL HS";
            case "JP_FS20_CTOL": return "FS-20C / CARRIER";
            case "JP_FS20_CHS": return "FS-20CHS / CARRIER HS";
            case "JP_FS20_T": return "FS-20T / VTOL";
            case "JP_FS20_NA": return "FS-20NA / NIGHT ATTACK";
            case "JP_FQ20_AN": return "FQ-20AN / UAS";
            case "JP_FQ20_A": return "FQ-20A / UAS";
            case Fs20EPlugin.Key: return "FS-20E / STRIKE";
            case Fs20EPlugin.ExKey: return "FS-20EX / SPLIT";
            case "JP_EF20_G": return "E/F-20G / ESCORT";
            default: return null;
        }
    }

    // The 0.35 title is already expanded and assigned when ProcessBootSequence
    // runs. Format only that seat's text, never the shared BootSequence.
    static string MfdTitle(string title)
    {
        if (string.IsNullOrEmpty(title) || !title.Contains("KRMKA_OS")) return title;
        return title.Replace("KRMKA_OS", "JPTSA_OS")
            .Replace(".kprfl", ".jprfl").Replace(".kprf1", ".jprf1");
    }

    static void Bind(BootHandler __instance, Aircraft ___aircraft, TextMeshProUGUI ___bootTitle,
        TextMeshProUGUI ___bootText, RawImage ___bootVideoImage, List<GameObject> ___bootObjects,
        List<BootSequence.BootSequenceElement> ___processedBootSequence)
    {
        if (!___aircraft || !___aircraft.definition) return;
        string key = ___aircraft.definition.jsonKey;
        string profile = Profile(key);
        if (profile == null) return;
        if (___bootTitle) ___bootTitle.text = MfdTitle(___bootTitle.text);
        foreach (var entry in ___processedBootSequence)
        {
            if (entry.text.Contains("> Performing systems checks"))
                entry.text = entry.text.Replace("> Performing systems checks", "> SYS CHECK / " + profile);
        }
        if (!Fs20EPlugin.IsEFamily(key)) return;
        var panel = ___aircraft.GetComponent<Fs20EPilotPanel>();
        if (panel) panel.BindStartup(__instance, ___bootTitle, ___bootText, ___bootVideoImage, ___bootObjects);
    }
}
