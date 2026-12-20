using UnityEngine;

namespace Vortex.StrikeCrew
{
    internal sealed class Fs20WsoHmd : MonoBehaviour
    {
        private const float Knots = 1.9438445f;
        private const float Feet = 3.28084f;
        private static readonly Color Primary = new Color32(171, 245, 172, 255);
        private static readonly Color Data = new Color32(146, 213, 151, 255);
        private static readonly Color Alert = new Color32(255, 203, 111, 255);
        private static readonly Color Shadow = new Color32(7, 17, 14, 225);
        private Aircraft aircraft;
        private Camera worldView;
        private Camera cockpitView;
        private MeshFilter panel;
        private GUIStyle left, center, right;
        private readonly GUIContent labelContent = new GUIContent();
        private Unit target;
        private TrackingInfo track;
        private float nextReadout, previousRange, previousTime, scale, opacity;
        private Rect panelArea;
        private string sensorStatus, store, storeStatus, countermeasures, flight, targetName, targetData;
        private bool safeStore, missileWarning;

        internal static Fs20WsoHmd Attach(CameraStateManager manager, Aircraft aircraft)
        {
            var hmd = manager.gameObject.AddComponent<Fs20WsoHmd>();
            hmd.aircraft = aircraft;
            hmd.worldView = manager.mainCamera;
            hmd.cockpitView = manager.cockpitCamRender;
            foreach (var mesh in aircraft.cockpit.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mesh.name != Fs20WsoDisplay.PanelName) continue;
                hmd.panel = mesh;
                break;
            }
            return hmd;
        }

        internal void Release()
        {
            enabled = false;
            Destroy(this);
        }

        private void Update()
        {
            if (!aircraft || !Fs20WsoView.IsActive || Time.unscaledTime < nextReadout) return;
            nextReadout = Time.unscaledTime + .2f;

            int tracks = 0;
            foreach (Unit contact in Fs20WsoControls.Targets(aircraft)) ++tracks;
            string radar = !aircraft.radar ? "RDR N/A" : aircraft.radar.activated ? "RDR ON" : "RDR STBY";
            sensorStatus = $"{radar}   TRK {tracks:00}";
            bool flares = Fs20WsoControls.CanUseCountermeasure(aircraft, Fs20WsoAction.Flare);
            bool chaff = Fs20WsoControls.CanUseCountermeasure(aircraft, Fs20WsoAction.Chaff);
            bool jammer = Fs20WsoControls.CanUseCountermeasure(aircraft, Fs20WsoAction.JammerOn);
            string ecm = aircraft.GetECMIntensity() > .001f ? "ECM TX" : jammer ? "ECM STBY" : "ECM —";
            countermeasures = $"FLR {(flares ? "AVL" : "—")}   CHF {(chaff ? "AVL" : "—")}   {ecm}";

            var warning = aircraft.GetMissileWarningSystem();
            missileWarning = warning && warning.IsWarning();
            var weapons = aircraft.weaponManager;
            var station = weapons ? weapons.currentWeaponStation : null;
            if (Fs20WsoControls.CanSelectStation(station))
            {
                safeStore = station.SafetyIsOn(aircraft);
                string shortName = station.WeaponInfo.shortName;
                store = $"{Limit(shortName, 18)} ×{station.GetAmmoLoaded()}";
                storeStatus = safeStore ? "SAFE" : station.SalvoInProgress ? "RELEASING" :
                    station.Ready() ? "READY" : "NOT READY";
            }
            else
            {
                store = null;
                storeStatus = null;
            }

            bool metric = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric;
            string speed = Number(aircraft.speed * (metric ? 3.6f : Knots)) + (metric ? " KM/H" : " KT");
            string altitude = Number(aircraft.radarAlt * (metric ? 1f : Feet)) + (metric ? " M" : " FT");
            flight = $"{speed}   RA {altitude}";
            var nativeTargets = weapons ? weapons.GetTargetList() : null;
            Unit assigned = nativeTargets != null && nativeTargets.Count != 0 ? nativeTargets[0] : station?.GetStationTarget();
            UpdateTrack(assigned, metric);
        }

        private void UpdateTrack(Unit assigned, bool metric)
        {
            var observed = Fs20WsoControls.CanSelectTarget(aircraft, assigned)
                ? aircraft.NetworkHQ.GetTrackingData(assigned.persistentID) : null;
            if (assigned != target || observed != track)
            {
                target = assigned;
                track = observed;
                previousTime = -1f;
            }
            if (track == null)
            {
                targetName = null;
                targetData = null;
                return;
            }

            targetName = target.definition ? Limit(target.definition.unitName, 20) : "SENSOR TRACK";
            float range = (track.GetPosition() - aircraft.GlobalPosition()).magnitude;
            float now = Time.timeSinceLevelLoad;
            float elapsed = now - previousTime;
            string closure = previousTime >= 0f && elapsed > .05f
                ? "   CLS " + Number((previousRange - range) / elapsed * (metric ? 3.6f : Knots), "+0;-0;0") +
                    (metric ? " KM/H" : " KT") : string.Empty;
            targetData = Number(range / (metric ? 1000f : 1852f), "0.0") + (metric ? " KM" : " NM") + closure;
            previousRange = range;
            previousTime = now;
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || !aircraft || !worldView || !Fs20WsoView.IsActive ||
                DynamicMap.mapMaximized || GameplayUI.GameIsPaused || sensorStatus == null) return;

            float lookDown = -Vector3.Dot(worldView.transform.forward, aircraft.transform.up);
            opacity = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.29f, .46f, lookDown));
            if (opacity <= .01f) return;
            scale = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), .65f, 2f);
            if (left == null)
            {
                left = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
                center = new GUIStyle(left) { alignment = TextAnchor.MiddleCenter };
                right = new GUIStyle(left) { alignment = TextAnchor.MiddleRight };
            }

            var originalColor = GUI.color;
            int originalDepth = GUI.depth;
            try
            {
                GUI.depth = 20;
                float width = Screen.width / scale;
                float height = Screen.height / scale;
                panelArea = ProjectPanel(width, height);
                float x = width * .5f, y = height * .09f;
                DrawAzimuth(x, y);
                DrawSystems(x, y, Mathf.Min(330f, width * .37f));
                if (track != null) DrawTrack(width, height);
                if (missileWarning) Label(x - 98f, y + 44f, 196f, "MISSILE", Alert, center, 15);
            }
            finally
            {
                GUI.color = originalColor;
                GUI.depth = originalDepth;
            }
        }

        private void DrawAzimuth(float x, float y)
        {
            Vector3 forward = worldView.transform.forward;
            float bearing = Mathf.Repeat(Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg, 360f);
            Label(x - 40f, y - 23f, 80f, $"{Mathf.RoundToInt(bearing) % 360:000}°", Primary, center, 15);
            int first = Mathf.CeilToInt((bearing - 20f) / 5f) * 5;
            for (int heading = first; heading <= bearing + 20f; heading += 5)
            {
                float tick = x + (heading - bearing) * 3.4f;
                Line(tick, y, tick, y + (heading % 10 == 0 ? 6f : 3f), Data);
            }
            Line(x - 3f, y - 5f, x, y - 1f, Primary);
            Line(x, y - 1f, x + 3f, y - 5f, Primary);
            Label(x - 102f, y + 11f, 204f, flight, Data, center, 12);
        }

        private void DrawSystems(float x, float y, float flank)
        {
            float leftX = x - flank, rightX = x + flank;
            Label(leftX, y - 15f, 205f, sensorStatus, Primary, left, 13);
            Label(leftX, y + 3f, 205f, countermeasures, Data, left, 12);
            Label(rightX - 205f, y - 15f, 205f, store, Primary, right, 13);
            Label(rightX - 205f, y + 3f, 205f, storeStatus, safeStore ? Alert : Data, right, 12);
        }

        private void DrawTrack(float width, float height)
        {
            float centerX = width * .5f, centerY = height * .5f;
            Vector3 world = track.GetPosition().ToLocalPosition();
            Vector3 point = worldView.WorldToViewportPoint(world);
            Vector2 offset = new Vector2((point.x - .5f) * width, (.5f - point.y) * height);
            if (Mathf.Abs(point.z) < .01f || float.IsNaN(offset.sqrMagnitude) || float.IsInfinity(offset.sqrMagnitude))
            {
                Vector3 local = worldView.transform.InverseTransformPoint(world);
                offset = new Vector2(local.x, -local.y).normalized * width;
            }
            else if (point.z < 0f) offset = -offset;
            Vector2 edge = new Vector2(width * .37f, height * .31f);
            float stretch = Mathf.Max(Mathf.Abs(offset.x) / edge.x, Mathf.Abs(offset.y) / edge.y);
            if (point.z > 0f && stretch <= 1f)
            {
                Vector2 p = new Vector2(centerX, centerY) + offset;
                const float r = 9f;
                if (panelArea.Overlaps(new Rect(p.x - r, p.y - r, 2f * r, 2f * r))) return;
                Line(p.x, p.y - r, p.x + r, p.y, Primary);
                Line(p.x + r, p.y, p.x, p.y + r, Primary);
                Line(p.x, p.y + r, p.x - r, p.y, Primary);
                Line(p.x - r, p.y, p.x, p.y - r, Primary);
                bool useLeft = p.x > width * .64f;
                float labelX = useLeft ? p.x - 174f : p.x + 14f;
                var alignment = useLeft ? right : left;
                Label(labelX, p.y - 18f, 160f, targetName, Primary, alignment, 12);
                Label(labelX, p.y, 160f, targetData, Data, alignment, 12);
                return;
            }

            Vector2 direction = offset.sqrMagnitude > .01f ? offset.normalized : Vector2.down;
            if (stretch < .01f) offset = Vector2.down * edge.y;
            else offset /= stretch;
            Vector2 tip = new Vector2(centerX, centerY) + offset;
            Vector2 tail = tip - direction * 12f;
            Vector2 across = new Vector2(direction.y, -direction.x) * 6f;
            Line(tail.x + across.x, tail.y + across.y, tip.x, tip.y, Alert);
            Line(tip.x, tip.y, tail.x - across.x, tail.y - across.y, Alert);
        }

        private void Label(float x, float y, float width, string text, Color color, GUIStyle style, int size = 15)
        {
            if (string.IsNullOrEmpty(text)) return;
            style.fontSize = Mathf.RoundToInt(size * scale);
            labelContent.text = text;
            float ink = Mathf.Min(width, style.CalcSize(labelContent).x / scale);
            float inset = style.alignment == TextAnchor.MiddleRight ? width - ink :
                style.alignment == TextAnchor.MiddleCenter ? (width - ink) * .5f : 0f;
            if (panelArea.Overlaps(new Rect(x + inset, y + 2f, ink, 19f))) return;
            style.normal.textColor = Shadow;
            Rect rect = new Rect(x * scale, y * scale, width * scale, 23f * scale);
            GUI.color = new Color(1f, 1f, 1f, opacity);
            GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), labelContent, style);
            style.normal.textColor = color;
            GUI.Label(rect, labelContent, style);
        }

        private void Line(float x1, float y1, float x2, float y2, Color color)
        {
            if (panelArea.Overlaps(Rect.MinMaxRect(Mathf.Min(x1, x2) - 1f, Mathf.Min(y1, y2) - 1f,
                Mathf.Max(x1, x2) + 1f, Mathf.Max(y1, y2) + 1f))) return;
            var start = new Vector2(x1, y1) * scale;
            var delta = new Vector2(x2 - x1, y2 - y1) * scale;
            var matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, start);
            GUI.color = new Color(Shadow.r, Shadow.g, Shadow.b, Shadow.a * opacity);
            GUI.DrawTexture(new Rect(start.x, start.y - 1.25f * scale, delta.magnitude, 2.5f * scale), Texture2D.whiteTexture);
            GUI.color = new Color(color.r, color.g, color.b, color.a * opacity);
            GUI.DrawTexture(new Rect(start.x, start.y - .5f * scale, delta.magnitude, scale), Texture2D.whiteTexture);
            GUI.matrix = matrix;
        }

        private Rect ProjectPanel(float width, float height)
        {
            if (!panel || !panel.sharedMesh || !cockpitView) return default;
            var bounds = panel.sharedMesh.bounds;
            float leftEdge = float.PositiveInfinity, topEdge = leftEdge;
            float rightEdge = float.NegativeInfinity, bottomEdge = rightEdge;
            for (int corner = 0; corner < 8; ++corner)
            {
                var offset = bounds.extents;
                if ((corner & 1) == 0) offset.x = -offset.x;
                if ((corner & 2) == 0) offset.y = -offset.y;
                if ((corner & 4) == 0) offset.z = -offset.z;
                Vector3 point = cockpitView.WorldToViewportPoint(panel.transform.TransformPoint(bounds.center + offset));
                if (point.z <= cockpitView.nearClipPlane) continue;
                float x = point.x * width, y = (1f - point.y) * height;
                leftEdge = Mathf.Min(leftEdge, x);
                rightEdge = Mathf.Max(rightEdge, x);
                topEdge = Mathf.Min(topEdge, y);
                bottomEdge = Mathf.Max(bottomEdge, y);
            }
            return leftEdge <= rightEdge && topEdge <= bottomEdge
                ? Rect.MinMaxRect(leftEdge - 5f, topEdge - 5f, rightEdge + 5f, bottomEdge + 5f) : default;
        }

        private static string Limit(string text, int width) => string.IsNullOrEmpty(text) ? "—" :
            text.Length > width ? text.Substring(0, width - 1) + "…" : text;

        private static string Number(float value, string format = "0") => float.IsNaN(value) || float.IsInfinity(value)
            ? "—" : value.ToString(format);
    }
}
