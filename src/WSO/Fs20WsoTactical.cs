using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace Vortex.StrikeCrew
{
    internal sealed partial class Fs20WsoDisplay
    {
        private static readonly AccessTools.FieldRef<Radar, float> HalfCone =
            AccessTools.FieldRefAccess<Radar, float>("radarCone");
        private static readonly AccessTools.FieldRef<NavLights, bool> LightsOn =
            AccessTools.FieldRefAccess<NavLights, bool>("isOn");
        private static readonly string[] Azimuths = { "00", "03", "06", "09", "12", "15", "18", "21", "24", "27", "30", "33" };
        private const RearMfdCanvas.Align Center = RearMfdCanvas.Align.Center;
        private const RearMfdCanvas.Align Right = RearMfdCanvas.Align.Right;
        private readonly List<Plot> plots = new List<Plot>(32);
        private NavLights navLights;
        private TargetDetector sensor;
        private float lastScan = float.NegativeInfinity;
        private float sectorHalf, sectorAxis;
        private bool showingSector;
        private int scale;
        private float distanceUnit;
        private string units;
        private bool metricScope;
        private Unit designated;
        private TrackingInfo designation;
        private float heading;
        private Vector3 ownVelocity;

        private readonly struct Plot
        {
            internal readonly Unit Contact;
            internal readonly Vector2 Offset;
            internal readonly bool Selected;
            internal readonly bool Fresh;
            internal Plot(Unit contact, Vector2 offset, bool selected, bool fresh)
            {
                Contact = contact;
                Offset = offset;
                Selected = selected;
                Fresh = fresh;
            }
        }

        private void Scan() => lastScan = Time.time;
        private void BindRadar(TargetDetector next)
        {
            if (ReferenceEquals(sensor, next)) return;
            if (sensor) sensor.onScan -= Scan;
            sensor = next;
            lastScan = float.NegativeInfinity;
            if (sensor) sensor.onScan += Scan;
        }

        // One snapshot for both TAC pages and the side repeater. Use only HQ tracks.
        private void UpdateScope()
        {
            BindRadar(aircraft.radar);
            metricScope = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric;
            scale = metricScope ? RangeKm[rangeIndex] : RangeNm[rangeIndex];
            distanceUnit = metricScope ? 1000f : 1852f;
            units = metricScope ? " KM" : " NM";
            heading = aircraft.transform.eulerAngles.y;
            var scanner = sensor ? sensor.GetScanPoint() : null;
            showingSector = sensor is Radar && scanner && Fs20Multicrew.RearRadar(aircraft) == Fs20WsoControls.RadarMode.On;
            if (showingSector)
            {
                float cone = HalfCone((Radar)sensor);
                sectorHalf = cone > 0 ? Mathf.Min(cone, 180f) : 180f;
                sectorAxis = Mathf.DeltaAngle(heading, scanner.eulerAngles.y);
            }

            plots.Clear();
            var selected = aircraft.weaponManager ? aircraft.weaponManager.GetTargetList() : null;
            designated = selected != null && selected.Count > 0 ? selected[0] : null;
            designation = null;
            if (!aircraft.NetworkHQ) return;
            var body = aircraft.CockpitRB();
            ownVelocity = body ? body.linearVelocity : Vector3.zero;
            var origin = aircraft.GlobalPosition();
            var yaw = Quaternion.Euler(0f, -heading, 0f);
            float range = scale * distanceUnit;
            foreach (var track in aircraft.NetworkHQ.trackingDatabase.Values)
            {
                if (!track.TryGetUnit(out var unit) || !Fs20WsoControls.CanSelectTarget(aircraft, unit)) continue;
                if (unit == designated) designation = track;
                var delta = yaw * (track.GetPosition() - origin);
                var offset = new Vector2(delta.x, -delta.z) / range;
                if (offset.sqrMagnitude <= 1f)
                    plots.Add(new Plot(unit, offset, selected != null && selected.Contains(unit), Recent(track)));
            }
        }

        // TrackingInfo.GetPosition freezes its last known fix after four seconds.
        private static bool Recent(TrackingInfo track) => Time.timeSinceLevelLoad - track.lastSpottedTime < 4f;

        private Vector2 Radial(Vector2 center, float angle, float radius)
        {
            float a = angle * Mathf.Deg2Rad;
            return center + new Vector2(Mathf.Sin(a) * canvas.UnitX, -Mathf.Cos(a)) * radius;
        }

        private void DrawTactical(bool repeater = false, int screen = -1)
        {
            var center = repeater ? new Vector2(281, 157) : new Vector2(251, 155);
            float r = repeater ? 116 : 87;
            if (showingSector)
            {
                var fill = canvas.Green;
                fill.a = 64;
                canvas.Sector(center, r, sectorAxis - sectorHalf, sectorAxis + sectorHalf, fill);
                if (sectorHalf < 180)
                {
                    foreach (int side in Sides)
                        canvas.Line(center, Radial(center, sectorAxis + side * sectorHalf, r), canvas.Dim, 1.5f);
                }
                // The pulse is keyed to the detector, not an independent animation.
                float age = (Time.time - lastScan) / .55f;
                if (age >= 0f && age < 1f)
                    canvas.Arc(center.x, center.y, r * age, sectorAxis - sectorHalf, sectorAxis + sectorHalf, canvas.Dim, 1.8f);
            }

            for (int ring = 1; ring <= 4; ring++)
            {
                float radius = r * ring / 4f;
                float gap = 0;
                if (!repeater && ring < 4 && ClearLabel(radius, r))
                {
                    // Interrupt the ring behind the number. A nearby contact takes precedence.
                    string text = Number(scale * ring / 4f, "0.##");
                    gap = Mathf.Asin(Mathf.Min(.9f, (text.Length * 4.2f + 3f) / radius)) * Mathf.Rad2Deg;
                    canvas.Text(center.x - 27, center.y + radius - 8, 54, 16, text, 12, canvas.Green, Center);
                }
                canvas.Arc(center.x, center.y, radius, -180 + gap, 180 - gap, ring == 4 ? canvas.Green :
                    ring == 2 ? canvas.Dim : canvas.Rule, ring == 4 ? 2f : 1.2f);
            }
            if(!repeater){
                canvas.Box(114,45,276,223,canvas.Rule);
                canvas.Text(120,47,92,23,Bearing(heading),16,canvas.Green);
                canvas.Text(275,47,108,23,scale+units,16,canvas.Green,Right);
                canvas.Text(118,241,110,22,"TRK "+plots.Count,15,canvas.Green);
                canvas.Text(275,241,110,22,RadarState(),15,canvas.Green,Right);
            }
            Ownship(center, repeater ? .85f : 1f);
            foreach (var plot in plots)
            {
                var p = center + new Vector2(plot.Offset.x * canvas.UnitX, plot.Offset.y) * r;
                ContactSymbol(plot, p);
            }
            if (repeater)
            {
                
                return;
            }

            DrawRangeKey(RangePlus, true, rangeIndex < RangeKm.Length - 1);
            DrawRangeKey(RangeMinus, false, rangeIndex > 0);
            TargetPanel(screen);
        }

        private bool ClearLabel(float radius, float rangeRadius)
        {
            foreach (var plot in plots)
                if (Mathf.Abs(plot.Offset.x * rangeRadius) < 30f && Mathf.Abs(plot.Offset.y * rangeRadius - radius) < 17f)
                    return false;
            return true;
        }

        private static readonly int[] Sides = { -1, 1 };
        private void Ownship(Vector2 at, float size)
        {
            foreach (int side in Sides)
            {
                Vector2 P(float x, float y) => at + size * new Vector2(side * x * canvas.UnitX, y);
                canvas.Line(P(0,-10), P(1.6f,-3), canvas.Green, 2f);
                canvas.Line(P(1.6f,-3), P(8,4), canvas.Green, 2f);
                canvas.Line(P(8,4), P(2,2), canvas.Green, 2f);
                canvas.Line(P(2,2), P(3,7), canvas.Green, 2f);
                canvas.Line(P(3,7), P(0,5), canvas.Green, 2f);
            }
            canvas.Line(at.x, at.y - 6 * size, at.x, at.y + 5 * size, canvas.Green, 2f);
        }


        private void ContactSymbol(Plot plot, Vector2 p)
        {
            var unit = plot.Contact;
            var color = plot.Selected ? canvas.Amber : !plot.Fresh ? canvas.Dim : unit is Missile ? canvas.Red : canvas.Green;
            float x = p.x, y = p.y, w = 5f * canvas.UnitX;
            if (!plot.Fresh) canvas.Arc(x, y, 4, 0, 360, color, 1.5f);
            else if (unit is Missile)
            {
                float bearing = unit.transform.eulerAngles.y - heading;
                var tip = Radial(p, bearing, 6);
                canvas.Line(tip, Radial(p, bearing - 145, 6), color, 2);
                canvas.Line(tip, Radial(p, bearing + 145, 6), color, 2);
            }
            else if (unit is Aircraft)
            {
                canvas.Line(x, y-5, x+w, y, color, 2);
                canvas.Line(x+w, y, x, y+5, color, 2);
                canvas.Line(x, y+5, x-w, y, color, 2);
                canvas.Line(x-w, y, x, y-5, color, 2);
            }
            else if (unit is Ship)
            {
                canvas.Line(x-w, y-2, x+w, y-2, color, 2);
                canvas.Line(x-w, y-2, x, y+4, color, 2);
                canvas.Line(x+w, y-2, x, y+4, color, 2);
            }
            else canvas.Fill(Mathf.RoundToInt(x)-2, Mathf.RoundToInt(y)-2, 5, 5, color);
            if (plot.Selected)
                canvas.Arc(x, y, 9, 0, 360, color, 1.5f);
        }

        private void TargetPanel(int screen)
        {

            bool valid = designation != null && designated;
            canvas.Text(400, 44, 184, 27, valid ? designated.unitName.ToUpperInvariant() :
                designated ? "TRACK LOST" : "NO TARGET", 19, valid ? canvas.Amber : canvas.Dim);
            bool fresh = valid && Recent(designation);
            string kind = designated is Missile ? "MSL" : designated is Aircraft ? "AIR" : designated is Ship ? "SEA" : "GND";
            canvas.Text(400, 70, 165, 21, valid ? kind + (fresh ? " LIVE" : " LAST") : "--", 15, canvas.Green);
            canvas.Line(400,96,586,96,canvas.Rule);
            var pos = valid ? designation.GetPosition() : default;
            var delta = pos - aircraft.GlobalPosition();
            var body = fresh ? designated.rb : null;
            bool airborne = designated is Aircraft || designated is Missile;
            float closure = body ? Vector3.Dot(ownVelocity - body.linearVelocity, delta.normalized) : float.NaN;
            string radial = valid ? Bearing(Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg) : "--";
            Data(101, "RNG", valid ? Number(delta.magnitude / distanceUnit, "0.0") + units : "--");
            Data(129, "BRG", radial);
            Data(157, "ALT", valid ? Number(pos.y * (metricScope ? 1f : FeetPerMetre)) + (metricScope ? " M" : " FT") : "--");
            Data(185, "HDG", fresh && (airborne || designated is Ship) ? Bearing(designated.transform.eulerAngles.y) : "--");
            Data(213, "CLS", body ? Number(closure * (metricScope ? 3.6f : KnotsPerMetrePerSecond), "+0;-0;0") +
                (metricScope ? " KM/H" : " KT") : "--");

            var laser = aircraft.GetLaserDesignator();
            var cm = aircraft.countermeasureManager;
            Flag(119, "LSR", laser && laser.LasedTargetCount() > 0);
            Flag(237, "RDR", Fs20Multicrew.RearRadar(aircraft) == Fs20WsoControls.RadarMode.On);
            Flag(355, "FLA", cm != null && cm.TryGetFlareEjector(out var bank) && bank && bank.GetAmmo() > 0);
            Flag(473, "NAV", navLights && LightsOn(navLights));

            void Data(int y, string key, string value)
            {
                canvas.Text(400, y, 52, 25, key, 16, canvas.Green);
                canvas.Text(455, y, 129, 25, value, 17, RearMfdCanvas.White, Right);
                canvas.Line(400, y + 26, 584, y + 26, canvas.Rule);
            }
            void Flag(int x, string key, bool on)
            {
                canvas.Fill(x, 280, 109, 32, on ? canvas.Green : RearMfdCanvas.Rail);
                canvas.Text(x, 280, 109, 32, key, 15, on ? RearMfdCanvas.Black : canvas.Dim, Center);
            }
        }
    }
}
