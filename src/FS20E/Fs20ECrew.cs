using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

// The pilot owns the native feed. The external repeater can sample the
// pilot atlas directly, while the WSO owns the cockpit layer independently.
public sealed class Fs20ECrew : MonoBehaviour
{
    const string RearFace = "FS-20E " + Vortex.StrikeCrew.Fs20WsoCockpitGeometry.Face;
    [SerializeField] MeshRenderer outside;
    [SerializeField] Material unpowered;
    Material shown;
    Aircraft owner;
    Fs20EPilotPanel pilotPanel;
    Mesh normalGlass;

    internal static void Install(Harmony harmony)
    {
        Fs20Startup.Install(harmony);
        Fs20EStrikeHud.Install(harmony);
        harmony.Patch(AccessTools.Method(typeof(TacScreen), "Initialize"),
            prefix: new HarmonyMethod(typeof(Fs20EPilotPanel), nameof(Fs20EPilotPanel.ReleaseDisplay)),
            postfix: new HarmonyMethod(typeof(Fs20ECrew), nameof(OnNativeDisplay)));
        harmony.Patch(AccessTools.Method(typeof(TacScreen), "TacScreen_OnCamToggle"),
            postfix: new HarmonyMethod(typeof(Fs20EPilotPanel), nameof(Fs20EPilotPanel.FrameTargetCamera)));
    }

    internal static void ConfigureCrew(Aircraft craft)
    {
        var crew = craft.pilots;
        if (crew.Length != 2 || crew[1].name != "pilot_rear" ||
            craft.transform.InverseTransformPoint(crew[0].transform.position).z <=
            craft.transform.InverseTransformPoint(crew[1].transform.position).z)
            throw new InvalidOperationException("FS-20E native tandem seat order");
        var screens = craft.GetComponentsInChildren<MeshFilter>(true)
            .Where(f => f.sharedMesh && f.sharedMesh.name == RearFace)
            .Select(f => f.GetComponent<MeshRenderer>()).ToArray();
        var cockpit = screens.Single(r => r.name.StartsWith("FS-20E cockpit camera ", StringComparison.Ordinal));
        var exterior = screens.Single(r => r != cockpit);
        var component = craft.gameObject.AddComponent<Fs20ECrew>();
        component.enabled = false;
        component.outside = exterior;
        var standby = new Material(exterior.sharedMaterial) {name = "FS-20E rear display off"};
        standby.DisableKeyword("_EMISSION");
        standby.SetTexture("_BaseMap", Texture2D.blackTexture);
        standby.SetTexture("_EmissionMap", Texture2D.blackTexture);
        standby.SetColor("_EmissionColor", Color.black);
        component.unpowered = standby;
        // Both renderers use the same authored face and stock view switching.
        // The WSO takes over only its cockpit copy while seated.
        cockpit.sharedMaterial = exterior.sharedMaterial = standby;
    }

    static void OnNativeDisplay(TacScreen __instance, Aircraft __0)
    {
        var panel = __0 ? __0.GetComponent<Fs20ECrew>() : null;
        if (!panel || !CombatHUD.i || CombatHUD.i.aircraft != __0) return;
        panel.Unbind();
        panel.owner = __0;
        panel.pilotPanel = __0.GetComponent<Fs20EPilotPanel>();
        panel.normalGlass = panel.outside.GetComponent<MeshFilter>().sharedMesh;
        panel.owner.onDisableUnit += panel.OnDisabled;
        panel.owner.onEject += panel.Unbind;
        panel.enabled = true;
        Fs20EPilotPanel.OnDisplay(__instance,__0);
    }

    void LateUpdate()
    {
        if (!owner || !pilotPanel || !CombatHUD.i || CombatHUD.i.aircraft != owner)
        {
            Unbind();
            return;
        }
        if (!outside || !outside.enabled) return;
        var fault = pilotPanel.PoweredFailureMaterial;
        var page = fault ? fault : pilotPanel.PoweredAtlas;
        if (!page) page = unpowered;
        if (shown == page) return;
        outside.GetComponent<MeshFilter>().sharedMesh = fault ? pilotPanel.rearFailureLens : normalGlass;
        outside.sharedMaterials = fault ? new[]{fault} : new[]{page,page,page};
        shown = page;
    }

    void OnDisabled(Unit _) => Unbind();
    void OnDestroy() => Unbind();

    void Unbind()
    {
        enabled = false;
        if (owner)
        {
            owner.onDisableUnit -= OnDisabled;
            owner.onEject -= Unbind;
            owner = null;
        }
        if (outside && normalGlass)
        {
            outside.GetComponent<MeshFilter>().sharedMesh = normalGlass;
            outside.sharedMaterials = new[]{unpowered,unpowered,unpowered};
        }
        shown = null;
        pilotPanel = null;
        normalGlass = null;
    }
}
