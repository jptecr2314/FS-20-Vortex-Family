using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using System;
using System.Linq;

namespace JpT.NuclearOption.VortexConventional
{
    public sealed class Fq20Jamming : MonoBehaviour
    {
        private const float LossThreshold = .15f;
        private const float RecoveryThreshold = .07f;
        private static readonly AccessTools.FieldRef<Aircraft, Autopilot> FlightComputer =
            AccessTools.FieldRefAccess<Aircraft, Autopilot>("autopilot");
        private static readonly AccessTools.FieldRef<CameraStateManager, Unit> ViewedUnit =
            AccessTools.FieldRefAccess<CameraStateManager, Unit>("followingUnit");
        private static readonly AccessTools.FieldRef<WeaponManager, bool> GunsLinked =
            AccessTools.FieldRefAccess<WeaponManager, bool>("gunsLinked");
        private static readonly Action<AIPilotCombatModes> FindTargets =
            AccessTools.MethodDelegate<Action<AIPilotCombatModes>>(AccessTools.Method(typeof(AIPilotCombatModes), "AssessHQTargets"));
        private static readonly Action<AIPilotCombatModes> ChooseCombatMode =
            AccessTools.MethodDelegate<Action<AIPilotCombatModes>>(AccessTools.Method(typeof(AIPilotCombatModes), "AIPilotCombatState_On1sInterval"));
        private static readonly Action<Aircraft> SendExitCommand =
            AccessTools.MethodDelegate<Action<Aircraft>>(AccessTools.Method(typeof(Aircraft), "CmdStartEjectionSequence"));
        private static readonly AccessTools.FieldRef<Aircraft, StatusDisplay> DamageDisplay =
            AccessTools.FieldRefAccess<Aircraft, StatusDisplay>("statusDisplay");

        private Aircraft aircraft;
        private float interference;
        private bool interrupted;
        private bool exitQueued;
        private bool exitRequested;
        private CombatSession combat;
        private bool holdingInputs;
        private float heldThrottle;
        private float heldBrake;
        private Fq20LinkNoise overlay;

        internal static void Install(Harmony harmony)
        {
            harmony.PatchAll(typeof(FlightInputs));
            harmony.PatchAll(typeof(PlayerActions));
        }

        private void OnEnable()
        {
            aircraft = GetComponent<Aircraft>();
            aircraft.onJam += ReceiveInterference;
        }

        private void OnDisable()
        {
            if (aircraft) aircraft.onJam -= ReceiveInterference;
            ReleaseControl();
            interference = 0f;
            interrupted = false;
            exitQueued = exitRequested = false;
            if (overlay) Destroy(overlay.transform.parent.gameObject);
        }

        private void ReceiveInterference(Unit.JamEventArgs hit)
        {
            if (!float.IsFinite(hit.jamAmount) || hit.jamAmount <= 0f || hit.jammingUnit == aircraft) return;

            // CombatHUD and the map use half the event strength and the same decay.
            interference = Mathf.Clamp01(interference + hit.jamAmount * .5f);
            if (interference >= LossThreshold) interrupted = true;
        }

        private void FixedUpdate()
        {
            if (interference > 0f)
                interference = Mathf.Clamp01(interference - Mathf.Max(.25f, interference) * Time.fixedDeltaTime);

            if (interference <= RecoveryThreshold || aircraft.disabled || !CanSimulate())
            {
                if (interference <= RecoveryThreshold || aircraft.disabled) interrupted = false;
                ReleaseControl();
            }
        }

        private void LateUpdate()
        {
            if (GameManager.IsHeadless) return;
            if (GameManager.flightControlsEnabled && CanSimulate() && !aircraft.disabled &&
                (interrupted || !(aircraft.pilots[0].currentState is PilotPlayerState)) &&
                Rewired.ReInput.isReady && Rewired.ReInput.players.GetPlayer(0).GetButtonDown("Eject"))
                QueueExit();

            if (exitQueued)
            {
                exitQueued = false;
                if (!aircraft.disabled && CanSimulate())
                {
                    exitRequested = true;
                    SendExitCommand(aircraft);
                }
            }

            var view = CameraStateManager.i;
            bool visible = interrupted && !aircraft.disabled && GameManager.IsLocalAircraft(aircraft) && view && ViewedUnit(view) == aircraft;
            if (visible)
            {
                if (!overlay) overlay = Fq20LinkNoise.Create();
                overlay.Show(interference, combat != null);
            }
            else if (overlay) overlay.transform.parent.gameObject.SetActive(false);
        }

        internal void QueueExit()
        {
            if (!aircraft.disabled && CanSimulate()) exitQueued = true;
        }

        internal bool CompleteExit(bool lostAn=false)
        {
            var player = aircraft.Player;
            if (lostAn && GameManager.GetLocalPlayer(out global::NuclearOption.Networking.Player local) && local.Aircraft==aircraft)
                player=local;
            if ((!exitRequested && !lostAn) || !player || player.Aircraft != aircraft || !GameManager.IsLocalAircraft(aircraft))
                return false;

            exitRequested = false;
            var heldPlayerState = combat?.PlayerState;
            ReleaseControl(allowReturn: false);
            heldPlayerState?.LeaveState();
            aircraft.pilots[0].SwitchState(null);
            if (overlay) overlay.transform.parent.gameObject.SetActive(false);
            player.RemoveAircraft(aircraft);
            if (CombatHUD.i) CombatHUD.i.RemoveAircraft();
            if (DamageDisplay(aircraft))
            {
                // StatusDisplay is still subscribed to the drone's disable event.
                // Hide it at link release and let its native callback dispose it.
                if (lostAn) DamageDisplay(aircraft).gameObject.SetActive(false);
                else Destroy(DamageDisplay(aircraft).gameObject);
            }
            if (aircraft.TryGetComponent<AnBay>(out var an))
                an.ExitView(player,CameraStateManager.i);
            else
            {
                // Remote release skips the normal ejection camera transition.
                // Leave the drone's cockpit before despawn, without stealing another view.
                var view = CameraStateManager.i;
                if (view && ViewedUnit(view) == aircraft)
                    view.SetFollowingUnit(null);
                player.ShowMap(0f);
            }
            return true;
        }

        private bool CanSimulate() => aircraft && aircraft.LocalSim && GameManager.IsLocalAircraft(aircraft);

        private void RunTakeover(Pilot pilot, PilotPlayerState playerState)
        {
            if (aircraft.IsLanded() || !aircraft.NetworkHQ || !FlightComputer(aircraft) ||
                !aircraft.GetMissileWarningSystem() || !aircraft.weaponManager)
            {
                HoldInputs();
                return;
            }

            ReleaseControl();
            combat = new CombatSession(aircraft, pilot, playerState);
            try
            {
                combat.Start();
                pilot.currentState?.FixedUpdateState(pilot);
            }
            catch (Exception)
            {
                ReleaseControl();
                throw;
            }
        }

        private void HoldInputs()
        {
            var inputs = aircraft.GetInputs();
            if (!holdingInputs)
            {
                heldThrottle = inputs.throttle;
                heldBrake = inputs.brake;
                holdingInputs = true;
            }
            inputs.pitch = inputs.roll = inputs.yaw = inputs.customAxis1 = 0f;
            if (aircraft.IsLanded())
            {
                inputs.brake = 1f;
                inputs.throttle = -1f;
            }
            aircraft.FilterInputs();
        }

        private void ReleaseControl(bool allowReturn = true)
        {
            if (combat == null && !holdingInputs) return;
            bool returnControl = allowReturn && CanSimulate() && !aircraft.disabled;
            var previous = combat;
            combat = null;
            previous?.Finish(returnControl);
            if (holdingInputs && returnControl)
            {
                var inputs = aircraft.GetInputs();
                inputs.throttle = heldThrottle;
                inputs.brake = heldBrake;
            }
            holdingInputs = false;
        }

        private static bool TryGetInterrupted(Pilot pilot, out Fq20Jamming link)
        {
            link = null;
            return pilot.GetUnit() is Aircraft plane && plane && !plane.disabled && !pilot.dead && !pilot.ejected &&
                plane.TryGetComponent(out link) && link.interrupted && link.CanSimulate();
        }

        [HarmonyPatch(typeof(PilotPlayerState), nameof(PilotPlayerState.FixedUpdateState))]
        private static class FlightInputs
        {
            private static bool Prefix(PilotPlayerState __instance, Pilot __0)
            {
                if (!TryGetInterrupted(__0, out var link)) return true;
                link.RunTakeover(__0, __instance);
                return false;
            }
        }

        [HarmonyPatch(typeof(PilotPlayerState), nameof(PilotPlayerState.UpdateState))]
        private static class PlayerActions
        {
            private static bool Prefix(Pilot __0) => !TryGetInterrupted(__0, out _);
        }

        private sealed class CombatSession
        {
            private readonly Aircraft aircraft;
            private readonly Pilot pilot;
            private readonly PilotPlayerState playerState;
            private readonly AIPilotCombatModes previousCombatState;
            private readonly AIPilotCombatModes nativeCombatState;
            private readonly bool assist;
            private readonly bool gunsLinked;
            private readonly float throttle;
            private readonly float brake;
            private readonly WeaponStation selectedStation;
            private readonly PersistentID[] selectedTargets;
            internal PilotPlayerState PlayerState => playerState;

            internal CombatSession(Aircraft aircraft, Pilot pilot, PilotPlayerState playerState)
            {
                this.aircraft = aircraft;
                this.pilot = pilot;
                this.playerState = playerState;
                assist = aircraft.flightAssist;
                var inputs = aircraft.GetInputs();
                throttle = inputs.throttle;
                brake = inputs.brake;
                var weapons = aircraft.weaponManager;
                gunsLinked = GunsLinked(weapons);
                selectedStation = weapons.currentWeaponStation;
                selectedTargets = weapons.GetTargetList().Where(target => target && !target.disabled)
                    .Select(target => target.persistentID).ToArray();
                previousCombatState = pilot.AICombatState;
                nativeCombatState = new AIPilotCombatModes(aircraft);
            }

            internal void Start()
            {
                // Leave the player HUD and input initialization intact while the native AI owns the seat's ticks.
                pilot.AICombatState = nativeCombatState;
                pilot.currentState = nativeCombatState;
                nativeCombatState.EnterState(pilot);
                FindTargets(nativeCombatState);
                ChooseCombatMode(nativeCombatState);
            }

            internal void Finish(bool returnControl)
            {
                if (!pilot) return;
                returnControl = returnControl && !pilot.dead && !pilot.ejected;
                var current = pilot.currentState;
                if (current != null && (current == nativeCombatState || current == pilot.AILandingState ||
                    current == pilot.parkedState))
                {
                    current.LeaveState();
                    pilot.currentState = returnControl ? playerState : null;
                }
                if (pilot.AICombatState == nativeCombatState) pilot.AICombatState = previousCombatState;

                if (!returnControl || pilot.currentState != playerState) return;
                if (aircraft.flightAssist != assist) aircraft.SetFlightAssist(assist);
                var inputs = aircraft.GetInputs();
                inputs.pitch = inputs.roll = inputs.yaw = 0f;
                inputs.throttle = throttle;
                inputs.brake = brake;
                var weapons = aircraft.weaponManager;
                weapons.SetGunsLinked(gunsLinked);
                weapons.SetTargetList(selectedTargets);
                if (selectedStation != null && aircraft.weaponStations.Contains(selectedStation))
                    weapons.SetActiveStation(selectedStation.Number);
            }
        }
    }

    public sealed class Fq20LinkNoise : MaskableGraphic
    {
        private const int BurstSamples = 13;
        private int sample = -1;
        private float corruption;
        private float cutStrength;
        private Text status;

        internal static Fq20LinkNoise Create()
        {
            var root = new GameObject("FQ-20A link overlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);

            var raster = new GameObject("Jamming interference", typeof(RectTransform), typeof(Fq20LinkNoise)).GetComponent<Fq20LinkNoise>();
            raster.transform.SetParent(root.transform, false);
            raster.rectTransform.anchorMin = Vector2.zero;
            raster.rectTransform.anchorMax = Vector2.one;
            raster.rectTransform.offsetMin = raster.rectTransform.offsetMax = Vector2.zero;
            raster.raycastTarget = false;

            var status = new GameObject("Link status", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            status.transform.SetParent(root.transform, false);
            status.rectTransform.anchorMin = new Vector2(.5f, .89f);
            status.rectTransform.anchorMax = new Vector2(.5f, .89f);
            status.rectTransform.sizeDelta = new Vector2(400f, 32f);
            status.alignment = TextAnchor.MiddleCenter;
            status.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            status.fontSize = 23;
            status.fontStyle = FontStyle.Bold;
            status.color = new Color(.83f, .95f, .89f, 1f);
            status.raycastTarget = false;
            var shadow = status.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, .04f, .04f, .95f);
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
            raster.status = status;
            return raster;
        }

        internal void Show(float interference, bool combatActive)
        {
            if (!transform.parent.gameObject.activeSelf) transform.parent.gameObject.SetActive(true);
            var message = combatActive ? "LINK LOST  /  COMBAT AI" : "LINK LOST  /  HOLDING";
            if (status.text != message) status.text = message;
            int tick = Mathf.FloorToInt(Time.unscaledTime * 12f);
            if (sample == tick) return;
            sample = tick;

            uint pulse = unchecked((uint)(tick / BurstSamples) * 747796405u + 2891336453u);
            float peak = Mathf.Lerp(4f, 8f, Noise(ref pulse));
            float radius = Mathf.Lerp(2.5f, 4.1f, Noise(ref pulse));
            int phase = tick % BurstSamples;
            float burst = 1f - Mathf.Abs(phase - peak) / radius;
            burst = Mathf.SmoothStep(0f, 1f, burst);
            corruption = Mathf.Clamp01(.18f + Mathf.Clamp01(interference) * (.23f + .80f * burst));
            cutStrength = phase == Mathf.RoundToInt(peak) ? Mathf.InverseLerp(.52f, .90f, interference) : 0f;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect screen = rectTransform.rect;
            uint layout = unchecked((uint)(sample / BurstSamples) * 277803737u + 1099087573u);
            uint detail = unchecked((uint)sample * 747796405u + 2891336453u);
            AddStrip(mesh, screen.xMin, screen.yMin, screen.width, screen.height,
                new Color(.028f, .055f, .076f, corruption * corruption * .43f));
            int patches = 3 + Mathf.RoundToInt(corruption * 8f);
            for (int patch = 0; patch < patches; patch++)
            {
                float x = screen.xMin + screen.width * Mathf.Lerp(-.09f, .88f, Noise(ref layout));
                float y = screen.yMin + screen.height * Mathf.Lerp(-.04f, .88f, Noise(ref layout));
                float width = screen.width * Mathf.Lerp(.10f, .38f, Noise(ref layout)) * Mathf.Lerp(.55f, 1.1f, corruption);
                float height = screen.height * Mathf.Lerp(.05f, .23f, Noise(ref layout)) * Mathf.Lerp(.38f, 1f, corruption);
                Color shadow = Color.Lerp(new Color(.025f, .044f, .067f), new Color(.19f, .245f, .28f), Noise(ref layout));

                // Each area loses a different set of neighboring blocks. Rows end inside the affected area.
                for (float row = 0f; row < height;)
                {
                    float rowHeight = Mathf.Min(height - row, height * Mathf.Lerp(.14f, .33f, Noise(ref detail)));
                    float rowX = x + width * Mathf.Lerp(-.34f, .35f, Noise(ref detail));
                    float rowWidth = width * Mathf.Lerp(.34f, 1f, Noise(ref detail));
                    shadow.a = corruption * Mathf.Lerp(.42f, .88f, Noise(ref detail));
                    AddFragment(mesh, screen, rowX, y + row, rowWidth, rowHeight, shadow);

                    Color fragment = Color.Lerp(new Color(.27f, .32f, .40f), new Color(.42f, .66f, .61f), Noise(ref detail));
                    fragment.a = corruption * Mathf.Lerp(.28f, .55f, Noise(ref detail));
                    float split = rowX + rowWidth * Noise(ref detail);
                    AddFragment(mesh, screen, split, y + row + rowHeight * .18f,
                        rowWidth * Mathf.Lerp(.08f, .36f, Noise(ref detail)), rowHeight * .46f, fragment);
                    row += rowHeight;
                }
            }

            if (cutStrength > 0f) DrawSignalCut(mesh, screen, ref detail);
        }

        private void DrawSignalCut(VertexHelper mesh, Rect screen, ref uint detail)
        {
            const int segments = 7;
            float startY = Mathf.Lerp(.23f, .37f, Noise(ref detail));
            float endY = Mathf.Lerp(.62f, .76f, Noise(ref detail));
            if (Noise(ref detail) < .5f) (startY, endY) = (endY, startY);
            var previous = new Vector2(screen.xMin, screen.yMin + screen.height * startY);

            for (int segment = 1; segment <= segments; segment++)
            {
                float along = (float)segment / segments;
                float y = Mathf.Lerp(startY, endY, along);
                if (segment < segments)
                {
                    along += Mathf.Lerp(-.052f, .052f, Noise(ref detail));
                    y += Mathf.Lerp(-.12f, .12f, Noise(ref detail));
                }
                var next = new Vector2(screen.xMin + screen.width * along, screen.yMin + screen.height * y);
                float width = screen.height * Mathf.Lerp(.0028f, .004f, Noise(ref detail));
                Vector2 bend = Vector2.Lerp(previous, next, Mathf.Lerp(.24f, .79f, Noise(ref detail)));
                bend.y += screen.height * Mathf.Lerp(-.052f, .052f, Noise(ref detail));
                DrawCutSpan(mesh, previous, bend, width);
                DrawCutSpan(mesh, bend, next, width * Mathf.Lerp(.63f, .95f, Noise(ref detail)));
                previous = next;
            }
        }

        private void DrawCutSpan(VertexHelper mesh, Vector2 from, Vector2 to, float width)
        {
            AddCutSegment(mesh, from, to, width * 4f, new Color(.20f, .53f, .83f, cutStrength * .22f));
            AddCutSegment(mesh, from, to, width * 2f, new Color(.40f, .72f, .96f, cutStrength * .54f));
            AddCutSegment(mesh, from, to, width, new Color(.85f, .94f, 1f, cutStrength * .98f));
        }

        private static void AddCutSegment(VertexHelper mesh, Vector2 from, Vector2 to, float width, Color32 shade)
        {
            Vector2 axis = (to - from).normalized;
            Vector2 side = new Vector2(-axis.y, axis.x) * (width * .5f);
            // Slight overlap keeps sharp corners joined across the three widths.
            Vector2 join = axis * (width * .55f);
            AddQuad(mesh, from - join - side, from - join + side, to + join + side, to + join - side, shade);
        }

        private static void AddFragment(VertexHelper mesh, Rect screen, float x, float y, float width, float height, Color shade)
        {
            float left = Mathf.Max(screen.xMin, x);
            float bottom = Mathf.Max(screen.yMin, y);
            float right = Mathf.Min(screen.xMax, x + width);
            float top = Mathf.Min(screen.yMax, y + height);
            if (right > left && top > bottom) AddStrip(mesh, left, bottom, right - left, top - bottom, shade);
        }

        private static float Noise(ref uint state)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            return (state >> 8) * (1f / 16777216f);
        }

        private static void AddStrip(VertexHelper mesh, float x, float y, float width, float height, Color32 shade)
        {
            AddQuad(mesh, new Vector2(x, y), new Vector2(x, y + height),
                new Vector2(x + width, y + height), new Vector2(x + width, y), shade);
        }

        private static void AddQuad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 shade)
        {
            int first = mesh.currentVertCount;
            mesh.AddVert(a, shade, Vector2.zero);
            mesh.AddVert(b, shade, Vector2.zero);
            mesh.AddVert(c, shade, Vector2.zero);
            mesh.AddVert(d, shade, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }
    }
}
