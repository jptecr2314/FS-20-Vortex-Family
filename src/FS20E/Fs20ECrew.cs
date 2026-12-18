using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

// The stock TacScreen is owned by the local HUD. Share its rendered page
// with the rear panel without spawning another camera on every aircraft.
public sealed class Fs20ECrew : MonoBehaviour
{
    const string RearFace = "FS-20E FS-20E | rear display faces";
    static readonly FieldInfo NativeTexture = AccessTools.Field(typeof(TacScreen), "renderTexture");
    static readonly FieldInfo NativeMaterial = AccessTools.Field(typeof(TacScreen), "screenMaterial");
    [SerializeField] MeshRenderer outside, cockpit;
    [SerializeField] Material unpowered;
    Material live;
    Aircraft owner;
    Fs20EPilotPanel pilotPanel;
    bool showingFailure;
    Camera nativeCamera;
    RenderTexture rearFrame;
    float nextRefresh;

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
        component.cockpit = cockpit;
        var standby = new Material(exterior.sharedMaterial) {name = "FS-20E rear display off"};
        standby.DisableKeyword("_EMISSION");
        standby.SetTexture("_BaseMap", Texture2D.blackTexture);
        standby.SetTexture("_EmissionMap", Texture2D.blackTexture);
        standby.SetColor("_EmissionColor", Color.black);
        component.unpowered = standby;
        // Both renderers use the same authored face and stock view switching.
        // The cockpit-layer copy always shows the unlit physical screen.
        cockpit.sharedMaterial = exterior.sharedMaterial = standby;
    }

    static void OnNativeDisplay(TacScreen __instance, Aircraft __0)
    {
        var panel = __0 ? __0.GetComponent<Fs20ECrew>() : null;
        if (!panel || !CombatHUD.i || CombatHUD.i.aircraft != __0) return;
        var texture = NativeTexture.GetValue(__instance) as RenderTexture;
        var source = NativeMaterial.GetValue(__instance) as Material;
        var cam = AccessTools.Field(typeof(TacScreen), "cam").GetValue(__instance) as Camera;
        if (!texture || !source || !cam || cam.targetTexture != texture) return;
        panel.Unbind();
        // The native UI remains initialized in chase view but the stock
        // camera can leave its shared target blank there. Keep a small,
        // aircraft-local copy for the outside material between refreshes.
        int width = Mathf.Min(768, texture.width);
        panel.rearFrame = new RenderTexture(width, Mathf.Max(1, width*texture.height/texture.width),
            0, RenderTextureFormat.ARGB32) {name="FS-20E rear instrument frame", filterMode=FilterMode.Bilinear};
        panel.rearFrame.Create();
        panel.nativeCamera = cam;
        panel.live = new Material(source) {name = "FS-20E rear native display"};
        panel.live.SetTexture("_BaseMap", panel.rearFrame);
        panel.live.SetTexture("_EmissionMap", panel.rearFrame);
        panel.live.SetColor("_BaseColor", Color.white);
        panel.live.SetColor("_EmissionColor", Color.white);
        panel.live.EnableKeyword("_EMISSION");
        panel.outside.sharedMaterial = panel.live;
        panel.owner = __0;
        panel.pilotPanel = __0.GetComponent<Fs20EPilotPanel>();
        panel.owner.onDisableUnit += panel.OnDisabled;
        panel.owner.onEject += panel.Unbind;
        panel.enabled = true;
        Fs20EPilotPanel.OnDisplay(__instance,__0);
    }

    void LateUpdate()
    {
        if (owner && CombatHUD.i && CombatHUD.i.aircraft != owner)
        {
            Unbind();
            return;
        }
        if (!outside || !owner || !GameManager.IsLocalAircraft(owner)) return;
        var failure = pilotPanel ? pilotPanel.PoweredFailureMaterial : null;
        if ((bool)failure != showingFailure)
        {
            showingFailure = failure;
            outside.sharedMaterial = failure ? failure : live;
            if (cockpit) cockpit.sharedMaterial = failure ? failure : unpowered;
        }
        if (showingFailure || !outside.enabled || !nativeCamera || !nativeCamera.targetTexture ||
            Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + .25f;
        // Blit changes the global render target. Never leave the rear MFD
        // selected when the crew ejects or the player changes aircraft.
        var previous = RenderTexture.active;
        try
        {
            nativeCamera.Render();
            Graphics.Blit(nativeCamera.targetTexture, rearFrame);
        }
        finally { RenderTexture.active = previous; }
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
        if (outside) outside.sharedMaterial = unpowered;
        if (cockpit) cockpit.sharedMaterial = unpowered;
        showingFailure = false;
        pilotPanel = null;
        if (live) Destroy(live);
        if (rearFrame) { rearFrame.Release(); Destroy(rearFrame); }
        live = null;
        rearFrame = null;
        nativeCamera = null;
    }
}
