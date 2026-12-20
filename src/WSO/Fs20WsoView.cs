using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using UnityEngine;

namespace Vortex.StrikeCrew
{
    internal static class Fs20WsoView
    {
        // The seated eye aligns with the rear headrest and clears the canopy bow.
        internal static readonly Vector3 RearEye = new Vector3(.0008f, .7784f, 4.411f);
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
            // The back-seater deliberately has no local pilot aircraft. The stock map
            // consequently offers spectator jumps and respawn controls while seated.
            harmony.Patch(AccessTools.Method(typeof(DynamicMap), "JumpCameraTo"),
                prefix: new HarmonyMethod(typeof(Fs20WsoView), nameof(AllowSpectatorAction)));
            harmony.Patch(AccessTools.Method(typeof(GameplayUI), "ShowSelectAirbase"),
                prefix: new HarmonyMethod(typeof(Fs20WsoView), nameof(AllowSpectatorAction)));
            harmony.Patch(AccessTools.Method(typeof(DynamicMap), "ShouldShowAirbase"),
                postfix: new HarmonyMethod(typeof(Fs20WsoView), nameof(FilterSpawnIcons)));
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
        internal static void ReleasePointer() => active?.pointer?.Release();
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
            Fs20EPlugin.IsEFamily(aircraft.definition.jsonKey) &&
            !aircraft.disabled && aircraft.cockpit && !aircraft.cockpit.IsDetached() &&
            aircraft.pilots != null && aircraft.pilots.Length == 2 && aircraft.pilots[1] &&
            !aircraft.pilots[1].dead && !aircraft.pilots[1].ejected;

        private sealed class RearCameraState : CameraBaseState
        {
            internal readonly CameraStateManager Manager;
            internal readonly Aircraft Aircraft;
            internal readonly Unit PreviousFollow;
            internal bool DisplacedByMap;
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
            private bool overlayWasEnabled;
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
                Aircraft.SetDoppler(false);
                FlightHud.EnableCanvas(false);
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
                if (display != null && display.Interactive)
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
                pointer?.Dispose();
                pointer = null;
                foreach (var mask in spectatorMasks) mask.Restore();
                spectatorMasks.Clear();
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
                bool freeLook = controlsAvailable && input.GetButton("Free Look");
                bool available = controlsAvailable && Fs20Multicrew.Instance && Fs20Multicrew.Instance.MfdKeysAvailable;
                bool pointing = pointer != null && pointer.Update(manager.mainCamera, available && display.Interactive);
                navigation?.Update(input, available && !freeLook && !pointing);
                if (controlsAvailable && !pointing)
                {
                    if (input.GetButtonDown("Center"))
                    {
                        yaw = 0f;
                        pitch = RestingPitch;
                    }
                    if (freeLook || !PlayerSettings.virtualJoystickEnabled && !Cursor.visible)
                    {
                        float rate = 120f * PlayerSettings.viewSensitivity * Time.unscaledDeltaTime;
                        yaw = Mathf.Clamp(yaw + rate * input.GetAxis("Pan View"), -155f, 155f);
                        float tilt = rate * input.GetAxis("Tilt View") * (PlayerSettings.viewInvertPitch ? -1f : 1f);
                        pitch = Mathf.Clamp(pitch + tilt, -60f, 65f);
                    }
                    fieldOfView = Mathf.Clamp(fieldOfView - 5f * input.GetAxis("Zoom View"), 35f, 100f);
                }
                manager.mainCamera.fieldOfView = Mathf.Lerp(manager.mainCamera.fieldOfView, fieldOfView, .2f);
                manager.cockpitCamRender.fieldOfView = manager.mainCamera.fieldOfView;
                ApplyPose(manager);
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
