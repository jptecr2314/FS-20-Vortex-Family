using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using UnityEngine;

namespace Vortex.StrikeCrew
{
    internal static partial class Fs20WsoView
    {
        // The seated eye aligns with the rear headrest and clears the canopy bow.
        internal static bool LookingAtPanel(Vector3 dir) => active?.pointer?.LookingAt(dir) == true;
        private static readonly Vector3 RearEye = new Vector3(.0008f, .7784f, 4.411f);
        private const float RestingPitch = 23f;
        private const float MinimumEntryFieldOfView = 68f;
        private static readonly AccessTools.FieldRef<Pilot, SkinnedMeshRenderer> PilotSkin =
            AccessTools.FieldRefAccess<Pilot, SkinnedMeshRenderer>("skinnedMeshRenderer");
        private static readonly AccessTools.FieldRef<RadialMenuMain, GameObject> RadialMenuObject =
            AccessTools.FieldRefAccess<RadialMenuMain, GameObject>("menuObject");
        private static readonly AccessTools.FieldRef<RadialMenuMain, RadialMenuMain.RadialMenuType> RadialMenuState =
            AccessTools.FieldRefAccess<RadialMenuMain, RadialMenuMain.RadialMenuType>("currentState");
        private static RearCameraState active;

        internal static bool IsActive => active != null && active.Manager && active.Manager.currentState == active;

        internal static void InstallMapHooks(Harmony harmony)
        {
            InstallRearInputs(harmony);
            // A spectator launch envelope is projected across the rear MFD glass.
            harmony.Patch(AccessTools.Method(typeof(global::NuclearOption.PhysicalHUD.PhysicalHUDRoot),
                "UpdateSpectatorReticle"), prefix: new HarmonyMethod(typeof(Fs20WsoView), nameof(RearReticle)));
            // The back-seater deliberately has no local pilot aircraft. The stock map
            // consequently offers spectator jumps and respawn controls while seated.
            harmony.Patch(AccessTools.Method(typeof(DynamicMap), "JumpCameraTo"),
                prefix: new HarmonyMethod(typeof(Fs20WsoView), nameof(AllowSpectatorAction)));
            harmony.Patch(AccessTools.Method(typeof(GameplayUI), "ShowSelectAirbase"),
                prefix: new HarmonyMethod(typeof(Fs20WsoView), nameof(AllowSpectatorAction)));
            harmony.Patch(AccessTools.Method(typeof(DynamicMap), "ShouldShowAirbase"),
                postfix: new HarmonyMethod(typeof(Fs20WsoView), nameof(FilterSpawnIcons)));
            harmony.Patch(AccessTools.Method(typeof(UnitMapIcon), nameof(UnitMapIcon.ClickIcon)),
                prefix: new HarmonyMethod(typeof(Fs20WsoView), nameof(RearMapClick)));
        }

        // The stock icon selects a spectator camera when CombatHUD.aircraft is null.
        // Send the same crew command as a sight designation, without claiming the pilot HUD.
        private static bool RearMapClick(UnitMapIcon __instance)
        {
            if (!IsActive || !DynamicMap.mapMaximized) return true;
            var map = DynamicMap.i;
            var crew = Fs20Multicrew.Instance;
            var plane = active.Aircraft;
            if (!map || !map.IsCursorInMapRectangle() || !__instance.isActiveAndEnabled ||
                !crew || !crew.MfdKeysAvailable || crew.WsoAircraft != plane ||
                GameplayUI.GameIsPaused || InputFieldChecker.InsideInputField || RadialMenuIsVisible)
                return false;

            var target = __instance.unit;
            if (!Fs20WsoControls.CanSelectTarget(plane, target) ||
                (TargetListSelector.i && TargetListSelector.i.CheckExclusions(target))) return false;
            crew.RequestAction(Fs20WsoAction.SelectTarget, target.NetId);
            active?.SyncMapMarker();
            return false;
        }

        private static void RearReticle(Aircraft __0, ref bool __1)
        {
            if (IsActive && __0 == active.Aircraft) __1 = false;
        }

        private static bool AllowSpectatorAction() => !IsActive || !DynamicMap.mapMaximized;
        private static void FilterSpawnIcons(ref bool __result)
        {
            if (IsActive) __result = false;
        }

        internal static bool KeepSeat(Aircraft aircraft)
        {
            var seat = active;
            if (seat == null || seat.Aircraft != aircraft) return false;
            if (IsActive) return true;
            // A second map callback can change the view without a jump. Recover
            // only a valid, still-owned seat displaced by the map on this camera.
            var manager = seat.Manager;
            if (!seat.DisplacedByMap || !manager || manager != CameraStateManager.i ||
                (manager.currentState != manager.freeState && manager.currentState != manager.orbitState) ||
                !CanSeeSeat(aircraft)) return false;
            seat.DisplacedByMap = false;
            if (manager.followingUnit != aircraft) manager.SetFollowingUnit(aircraft);
            manager.SwitchState(seat);
            return IsActive && manager.followingUnit == aircraft;
        }

        internal static void DrawPointer() { if (IsActive) active.pointer?.Draw(); }
        internal static void ReleasePointer() { active?.pointer?.Release(); active?.MouseLook(false); }
        internal static Vector3 LookDirection => IsActive ? active.Manager.transform.forward : Vector3.zero;

        internal static bool RadialMenuIsVisible
        {
            get
            {
                var menu = SceneSingleton<RadialMenuMain>.i;
                if (!menu || !menu.isActiveAndEnabled || RadialMenuState(menu) == RadialMenuMain.RadialMenuType.Closed)
                    return false;
                var wheel = RadialMenuObject(menu);
                return wheel && wheel.activeInHierarchy;
            }
        }

        internal static bool Enter(Aircraft aircraft)
        {
            if (IsActive && active.Aircraft == aircraft) return true;
            var manager = CameraStateManager.i;
            if (!manager || !manager.mainCamera || !manager.cockpitCamRender || !manager.cameraPivot ||
                manager.currentState == null || !CanSeeSeat(aircraft) ||
                GameManager.GetLocalAircraft(out var localAircraft) && localAircraft)
                return false;

            Exit();
            var previous = manager.followingUnit;
            if (previous != aircraft) manager.SetFollowingUnit(aircraft);
            active = new RearCameraState(manager, aircraft, previous);
            manager.SwitchState(active);
            if (DynamicMap.i) DynamicMap.i.Minimize();
            return true;
        }

        internal static void Exit()
        {
            var state = active;
            active = null;
            if (state == null) return;
            if (!state.Manager || state.Manager.currentState != state)
            {
                state.ReleasePresentation();
                return;
            }
            var previous = state.PreviousFollow;
            if (previous && previous != state.Aircraft && !previous.disabled)
                state.Manager.SetFollowingUnit(previous);
            else
                state.Manager.SetFollowingUnit(null);
        }

        private static bool CanSeeSeat(Aircraft aircraft) =>
            aircraft && aircraft.definition &&
            Fs20Multicrew.Matches(aircraft.definition) &&
            !aircraft.disabled && aircraft.cockpit && !aircraft.cockpit.IsDetached() &&
            aircraft.pilots != null && aircraft.pilots.Length == 2 && aircraft.pilots[1] &&
            !aircraft.pilots[1].dead && !aircraft.pilots[1].ejected;

        private sealed class RearCameraState : CameraBaseState
        {
            internal readonly CameraStateManager Manager;
            internal readonly Aircraft Aircraft;
            internal readonly Unit PreviousFollow;
            internal bool DisplacedByMap;
            private UnitMapIcon rearMarker;

            // Show only a confirmed weapon target. A map highlight alone is not a lock.
            internal void SyncMapMarker()
            {
                var map = DynamicMap.i;
                var targets = map && DynamicMap.mapMaximized && Aircraft && Aircraft.weaponManager
                    ? Aircraft.weaponManager.GetTargetList() : null;
                var target = targets != null && targets.Count == 1 ? targets[0] : null;
                if (rearMarker && target && rearMarker.unit == target &&
                    map.selectedIcons.Contains(rearMarker) && Fs20WsoControls.CanSelectTarget(Aircraft, target)) return;
                ClearMapMarker();
                if (!target || !map.TryGetIcon(target, out var icon) || !icon ||
                    !icon.isActiveAndEnabled || map.selectedIcons.Contains(icon) ||
                    !Fs20WsoControls.CanSelectTarget(Aircraft, target) ||
                    (TargetListSelector.i && TargetListSelector.i.CheckExclusions(target))) return;
                map.SelectIcon(target);
                if (map.selectedIcons.Contains(icon)) rearMarker = icon;
            }

            private void ClearMapMarker()
            {
                var icon = rearMarker;
                rearMarker = null;
                var map = DynamicMap.i;
                if (map && icon && icon.unit && map.selectedIcons.Contains(icon))
                    map.DeselectIcon(icon.unit);
            }
            private readonly Vector3 cockpitEye;
            private readonly Quaternion cockpitOrientation;
            private readonly Pilot rear;
            private Fs20WsoDisplay display;
            private Fs20WsoHmd hmd;
            private Fs20WsoMfdNavigation navigation;
            internal Fs20WsoPointer pointer;
            private readonly List<SpectatorMask> spectatorMasks = new List<SpectatorMask>();
            private SkinnedMeshRenderer rearSkin;
            private bool restoreRearSkin, entered;
            private readonly List<Renderer> maskedFlightSymbols = new List<Renderer>();
            private bool overlayWasEnabled, restoreMap, mapCaptured, lookCaptured, previousVisible;
            private CursorLockMode previousLock;
            private int wheelFrame = -1;
            private RearWarnings warnings;
            private RearWidgets widgets;
            internal readonly Defense defense = new Defense();
            internal void MouseLook(bool enable)
            {
                if (enable)
                {
                    if (!lookCaptured)
                    {
                        previousLock = Cursor.lockState;
                        previousVisible = Cursor.visible;
                        lookCaptured = true;
                    }
                    if (Cursor.lockState != CursorLockMode.Locked) Cursor.lockState = CursorLockMode.Locked;
                    if (Cursor.visible) Cursor.visible = false;
                }
                else if (lookCaptured)
                {
                    lookCaptured = false;
                    if (Cursor.lockState != CursorLockMode.Locked) return;
                    Cursor.lockState = previousLock;
                    Cursor.visible = previousVisible;
                }
            }

            private void ShowMap()
            {
                if (!DynamicMap.i || DynamicMap.mapMaximized) return;
                var map = DynamicMap.i.gameObject;
                if (!mapCaptured) { restoreMap = map.activeSelf; mapCaptured = true; }
                bool visible = !GameplayUI.UIHidden;
                if (map.activeSelf != visible) DynamicMap.EnableCanvas(visible);
            }
            private float priorNear, priorOverlayFieldOfView, priorMainFieldOfView;
            private float yaw;
            private float pitch = RestingPitch;
            private float fieldOfView;

            internal RearCameraState(CameraStateManager manager, Aircraft aircraft, Unit previous)
            {
                Manager = manager;
                Aircraft = aircraft;
                PreviousFollow = previous;
                rear = aircraft.pilots[1];
                var cockpit = aircraft.cockpit.transform;
                cockpitEye = cockpit.InverseTransformPoint(aircraft.transform.TransformPoint(RearEye));
                cockpitOrientation = Quaternion.Inverse(cockpit.rotation) * aircraft.transform.rotation;
            }

            // The crew service owns seat changes, including map recovery.
            public override void ChangeState(CameraStateManager manager) { }

            public override void EnterState(CameraStateManager manager)
            {
                entered = true;
                rearSkin = PilotSkin(rear);
                restoreRearSkin = rearSkin && rearSkin.enabled;
                if (rearSkin) rearSkin.enabled = false;
                Aircraft.SetCockpitRenderers(true);
                warnings = new RearWarnings(Aircraft);
                warnings.Update();
                Aircraft.SetDoppler(false);
                FlightHud.EnableCanvas(false);
                widgets = new RearWidgets();
                // The native projected pilot ladder otherwise crosses both rear displays.
                // Preserve pre-existing masks and leave target and warning markers live.
                var hud = SceneSingleton<global::NuclearOption.PhysicalHUD.PhysicalHUDRoot>.i;
                if (hud)
                    foreach (var symbol in hud.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (symbol.forceRenderingOff || (symbol.name != "PitchLadderTape" && symbol.name != "Waterline")) continue;
                        symbol.forceRenderingOff = true;
                        maskedFlightSymbols.Add(symbol);
                    }
                foreach (var widgets in Object.FindObjectsOfType<UnitDebug>(true))
                    spectatorMasks.Add(new SpectatorMask(widgets.gameObject));
                priorNear = manager.mainCamera.nearClipPlane;
                priorMainFieldOfView = manager.mainCamera.fieldOfView;
                priorOverlayFieldOfView = manager.cockpitCamRender.fieldOfView;
                overlayWasEnabled = manager.cockpitCamRender.enabled;
                fieldOfView = Mathf.Clamp(PlayerSettings.defaultFoV, MinimumEntryFieldOfView, 100f);
                manager.mainCamera.nearClipPlane = .09f;
                manager.mainCamera.fieldOfView = fieldOfView;
                manager.cockpitCamRender.fieldOfView = fieldOfView;
                manager.cockpitCamRender.enabled = true;
                // Keep the eye on the rendered cockpit through physics interpolation and origin shifts.
                manager.cameraPivot.SetParent(Aircraft.cockpit.transform, false);
                manager.transform.SetParent(manager.cameraPivot, false);
                manager.transform.localPosition = Vector3.zero;
                manager.transform.localRotation = Quaternion.identity;
                CameraStateManager.cameraMode = CameraMode.cockpit;
                ApplyPose(manager);
                display = Fs20WsoDisplay.Create(Aircraft);
                hmd = Fs20WsoHmd.Attach(manager, Aircraft);
                if (display != null) navigation = new Fs20WsoMfdNavigation(display);
                if (display != null)
                    pointer = new Fs20WsoPointer(Aircraft.cockpit.transform, cockpitEye, navigation);
            }

            public override void LeaveState(CameraStateManager manager)
            {
                if (!entered) return;
                DisplacedByMap = active == this && DynamicMap.mapMaximized;
                entered = false;
                ReleasePresentation();
                if (Aircraft)
                {
                    Aircraft.SetCockpitRenderers(false);
                    Aircraft.SetDoppler(true);
                }
                if (rearSkin && rear && !rear.dead && !rear.ejected)
                    rearSkin.enabled = restoreRearSkin;
                if (manager.mainCamera)
                {
                    manager.mainCamera.nearClipPlane = priorNear;
                    manager.mainCamera.fieldOfView = priorMainFieldOfView;
                }
                if (manager.cockpitCamRender)
                {
                    manager.cockpitCamRender.fieldOfView = priorOverlayFieldOfView;
                    manager.cockpitCamRender.enabled = overlayWasEnabled;
                }
                if (Aircraft && Aircraft.cockpit && manager.cameraPivot.parent == Aircraft.cockpit.transform)
                    manager.cameraPivot.SetParent(null, true);
                manager.cameraVelocity = Vector3.zero;
            }

            internal void ReleasePresentation()
            {
                ClearMapMarker();
                pointer?.Dispose();
                warnings?.Close();
                warnings = null;
                defense.Stop();
                MouseLook(false);
                if (mapCaptured && DynamicMap.i && !DynamicMap.mapMaximized)
                    DynamicMap.EnableCanvas(restoreMap);
                mapCaptured = false;
                var menu = SceneSingleton<RadialMenuMain>.i;
                if (menu && WheelAircraft(menu) == Aircraft)
                {
                    menu.CloseMenu();
                    WheelAircraft(menu) = null;
                }
                widgets?.Restore();
                widgets = null;
                pointer = null;
                foreach (var mask in spectatorMasks) mask.Restore();
                spectatorMasks.Clear();
                foreach (var symbol in maskedFlightSymbols)
                    if (symbol) symbol.forceRenderingOff = false;
                maskedFlightSymbols.Clear();
                if (hmd) hmd.Release();
                hmd = null;
                if (rear && rear.ejected) display?.PowerOff();
                display?.Dispose();
                display = null;
                navigation = null;
            }

            public override void UpdateState(CameraStateManager manager)
            {
                if (manager.followingUnit != Aircraft || !CanSeeSeat(Aircraft) ||
                    GameManager.GetLocalAircraft(out var localAircraft) && localAircraft)
                {
                    Exit();
                    return;
                }

                var input = GameManager.playerInput;
                bool inputReady = input != null && manager.allowInputs && !GameplayUI.GameIsPaused &&
                    !InputFieldChecker.InsideInputField && !RadialMenuIsVisible;
                // A late native join map can steal focus. Only a new explicit Alt press requests it back.
                if (inputReady && pointer != null && display.Interactive && DynamicMap.mapMaximized && DynamicMap.i &&
                    Fs20Multicrew.Instance && Fs20Multicrew.Instance.MfdKeysAvailable &&
                    (Input.GetKeyDown(KeyCode.LeftAlt) || Input.GetKeyDown(KeyCode.RightAlt)))
                    DynamicMap.i.Minimize();
                bool controlsAvailable = inputReady && !DynamicMap.mapMaximized;
                ShowMap();
                if (DynamicMap.mapMaximized || rearMarker) SyncMapMarker();
                warnings?.Update();
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                bool ready = controlsAvailable && Fs20Multicrew.Instance && Fs20Multicrew.Instance.MfdKeysAvailable;
                if (RadialMenuIsVisible) wheelFrame = Time.frameCount;
                bool flying = ready && !alt && wheelFrame < Time.frameCount - 1 && Application.isFocused;
                if (!flying) { MouseLook(false); defense.Stop(); }
                pointer?.Update(manager.mainCamera, ready && display.Interactive);
                navigation?.Update(input, flying && display.Interactive);
                if (flying)
                {
                    MouseLook(true);
                    if (input.GetButtonDown("Center"))
                    {
                        yaw = 0f;
                        pitch = RestingPitch;
                    }
                    float rate = 120f * PlayerSettings.viewSensitivity * Time.unscaledDeltaTime;
                    yaw = Mathf.Clamp(yaw + rate * input.GetAxis("Pan View"), -155f, 155f);
                    float tilt = rate * input.GetAxis("Tilt View") * (PlayerSettings.viewInvertPitch ? -1f : 1f);
                    pitch = Mathf.Clamp(pitch + tilt, -60f, 65f);
                    fieldOfView = Mathf.Clamp(fieldOfView - 5f * input.GetAxis("Zoom View"), 35f, 100f);
                }
                manager.mainCamera.fieldOfView = Mathf.Lerp(manager.mainCamera.fieldOfView, fieldOfView, .2f);
                manager.cockpitCamRender.fieldOfView = manager.mainCamera.fieldOfView;
                ApplyPose(manager);
                if (flying) ReadControls(input, Aircraft, manager.mainCamera);
                display?.Update();
            }

            public override void FixedUpdateState(CameraStateManager manager)
            {
                var body = Aircraft ? Aircraft.CockpitRB() : null;
                manager.cameraVelocity = body ? body.velocity : Vector3.zero;
            }

            private void ApplyPose(CameraStateManager manager)
            {
                manager.cameraPivot.SetLocalPositionAndRotation(cockpitEye,
                    cockpitOrientation * Quaternion.Euler(pitch, yaw, 0f));
            }
        }

        private readonly struct SpectatorMask
        {
            private readonly CanvasGroup canvas;
            private readonly float priorAlpha;
            private readonly bool priorInteractable, priorRaycasts, priorEnabled;

            internal SpectatorMask(GameObject widget)
            {
                var existing = widget.GetComponent<CanvasGroup>();
                canvas = existing ? existing : widget.AddComponent<CanvasGroup>();
                priorAlpha = canvas.alpha;
                priorInteractable = canvas.interactable;
                priorRaycasts = canvas.blocksRaycasts;
                priorEnabled = existing && existing.enabled;

                // Native follow events continue updating the spectator widgets while the rear seat is active.
                canvas.alpha = 0f;
                canvas.interactable = false;
                canvas.blocksRaycasts = false;
                canvas.enabled = true;
            }

            internal void Restore()
            {
                if (!canvas) return;
                canvas.alpha = priorAlpha;
                canvas.interactable = priorInteractable;
                canvas.blocksRaycasts = priorRaycasts;
                canvas.enabled = priorEnabled;
            }
        }
    }
}
