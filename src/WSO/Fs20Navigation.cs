using System.Collections.Generic;
using HarmonyLib;
using Vortex.StrikeCrew.Networking;
using NuclearOption;
using UnityEngine;

namespace Vortex.StrikeCrew
{
    public sealed partial class Fs20Multicrew
    {
        private enum Order : byte { Direct, Append, Orbit, Hold, Return, Auto, Altitude, Speed, Heading, Radius, Turn, Climb, Descent, Advance, Landing, Rejected }
        private sealed class Profile
        {
            internal int Id, Altitude, Speed;
        }
        private sealed class Route
        {
            internal const int Capacity = 12;
            internal readonly List<Vector2> Points = new List<Vector2>(Capacity);
            internal readonly List<Profile> Legs = new List<Profile>(Capacity);
            internal readonly Profile Defaults = new Profile();
            private int nextId;
            internal int Course = -1, Radius = 4500, Turn = 1, Climb = 40, Descent = 30;
            internal float CommandHeight, SpeedTrim;
            internal int TargetAltitude => Height > 0 ? Height :
                Legs.Count > 0 && Legs[0].Altitude != 0 ? Legs[0].Altitude : Defaults.Altitude;
            internal int TargetSpeed => Legs.Count > 0 && Legs[0].Speed != 0 ? Legs[0].Speed : Defaults.Speed;
            internal Profile Find(int id) => id == 0 ? Defaults : Legs.Find(p => p.Id == id);
            internal bool Orbit, Returning, Landing;
            internal int Height;
            internal Vector2 Heading;
            internal float Best, CruiseHeight;
            internal bool Active => Points.Count > 0 || Height > 0 || Course >= 0 || Defaults.Altitude > 0 || Defaults.Speed > 0;
            internal void Clear(bool newSeat = true)
            {
                Points.Clear();
                Legs.Clear();
                if (newSeat) nextId = 0;
                Defaults.Speed = Defaults.Altitude = 0;
                Course = -1;
                Radius = 4500;
                Turn = 1;
                Climb = 40;
                Descent = 30;
                CommandHeight = SpeedTrim = 0;
                Orbit = Returning = Landing = false;
                Height = 0;
                CruiseHeight = 0;
                Best = float.PositiveInfinity;
            }

            internal void Apply(Order op, Vector2 point, int alt)
            {
                if (IsSetting(op))
                {
                    var profile = Find((int)point.y);
                    int value = (int)point.x;
                    switch (op)
                    {
                        case Order.Altitude:
                            if (profile == null) return;
                            profile.Altitude = value;
                            if (profile == Defaults || Legs.Count > 0 && profile == Legs[0]) Height = 0;
                            break;
                        case Order.Speed: if (profile != null) profile.Speed = value; break;
                        case Order.Heading: Course = value; Best = float.PositiveInfinity; break;
                        case Order.Radius: Radius = value; break;
                        case Order.Turn: Turn = value; break;
                        case Order.Climb: Climb = value; break;
                        case Order.Descent: Descent = value; break;
                    }
                    return;
                }
                if (op == Order.Hold) { Height = alt; return; }
                if (op == Order.Append && Points.Count > 0 && !Returning)
                {
                    if (Points.Count >= Capacity) return;
                    Points.Add(point);
                    Legs.Add(new Profile { Id = ++nextId });
                    Orbit = false;
                    return;
                }
                Best = float.PositiveInfinity;
                if (op == Order.Advance)
                {
                    if (Points.Count > 0) { Points.RemoveAt(0); Legs.RemoveAt(0); }
                    return;
                }
                if (op == Order.Auto || op == Order.Landing)
                {
                    Clear(false);
                    Landing = op == Order.Landing;
                    return;
                }
                var keep = op == Order.Orbit && Legs.Count > 0 && !Returning ? Legs[0] : null;
                Course = -1;
                Points.Clear();
                Legs.Clear();
                Points.Add(point);
                Legs.Add(keep ?? new Profile { Id = ++nextId });
                Landing = false;
                Orbit = op == Order.Orbit;
                Returning = op == Order.Return;
                if (Returning) Height = Defaults.Altitude = Defaults.Speed = 0;
            }
        }

        private readonly Route rearRoute = new Route(), pilotRoute = new Route();
        private readonly NavPage navigation = new NavPage();
        private bool rearHasAi;

        private void InstallNavigation(Harmony harmony)
        {
            NavPage.Install(harmony);
            harmony.Patch(AccessTools.Method(typeof(AIPilotCombatModes), "ChooseCombatMode"),
                prefix: new HarmonyMethod(typeof(Fs20Multicrew), nameof(AllowCombatChoice)));
            harmony.Patch(AccessTools.Method(typeof(AIPilotCombatModes), "RunAttackMode"),
                prefix: new HarmonyMethod(typeof(Fs20Multicrew), nameof(FlyRoute)));
        }

        private static Vector2 Ground(Aircraft plane)
        {
            var p = plane.GlobalPosition();
            return new Vector2(p.x, p.z);
        }

        private static Vector2 Forward(Aircraft plane)
        {
            var f = plane.transform.forward;
            return new Vector2(f.x, f.z).normalized;
        }

        // The two existing 32-bit packet words carry signed global metres, never local Unity coordinates.
        private static uint Metres(float value) => unchecked((uint)Mathf.RoundToInt(value));
        private static Vector2 DecodePoint(Fs20CrewMessage msg) =>
            new Vector2(unchecked((int)msg.Target), unchecked((int)msg.ExpectedTarget));

        private void IssueOrder(Order op, Vector2 point = default)
        {
            var plane = WsoAircraft;
            if (!LiveSeat(plane) || !Fs20WsoView.IsActive || !DynamicMap.mapMaximized || guestBoarding) return;
            if (SinglePlayerWsoAircraft)
            {
                var ai = ControlledSortie(plane);
                if (ai == null) return;
                ExecuteOrder(plane, ai.Plan, null, op, point);
            }
            else if (guestLease != 0 && Send(Fs20CrewOp.NavOrder, guestAircraft, guestLease,
                (byte)op, Metres(point.x), Metres(point.y))) navigation.Status("SENDING");
        }

        private void AcceptOrder(Seat seat, Fs20CrewMessage msg)
        {
            if (msg.Action > (byte)Order.Descent) return;
            float now = Time.unscaledTime;
            if (now >= seat.NavWindow) { seat.NavWindow = now + 1; seat.NavCount = 0; }
            if (++seat.NavCount > 16) return;
            ExecuteOrder(seat.Aircraft, seat.Plan, seat, (Order)msg.Action, DecodePoint(msg));
        }

        private void ExecuteOrder(Aircraft plane, Route plan, Seat seat, Order op, Vector2 point)
        {
            int alt = 0;
            var here = Ground(plane);
            if (plan.Landing) { Reject(); return; }
            if (IsSetting(op))
            {
                if (!ResolveSetting(plane, plan, op, ref point)) { Reject(); return; }
            }
            else if (op == Order.Direct || op == Order.Append)
            {
                if ((point - here).sqrMagnitude > 250000f * 250000f ||
                    (op == Order.Append && plan.Points.Count >= Route.Capacity))
                { Reject(); return; }
            }
            else if (op == Order.Orbit)
                point = plan.Points.Count > 0 && !plan.Returning ? plan.Points[0] : here;
            else if (op == Order.Hold)
            {
                if (plan.Returning || plan.Landing || (plan.Height == 0 && plane.radarAlt < 30f))
                { Reject(); return; }
                alt = plan.Height == 0 ? Mathf.Max(1, Mathf.RoundToInt(plane.GlobalPosition().y)) : 0;
            }
            else if (op == Order.Return)
            {
                var p = plane.GetAircraftParameters();
                var runway = new RunwayQuery { RunwayType = RunwayQueryType.Landing,
                    MinSize = p.takeoffDistance, LandingSpeed = p.takeoffSpeed, TailHook = plane.weaponManager.HasTailHook() };
                var home = plane.NetworkHQ.GetNearestAirbase(plane.transform.position, runway);
                if (!home || !home.center) { Reject(); return; }
                var pos = home.center.GlobalPosition();
                point = new Vector2(pos.x, pos.z);
            }
            if (!plan.Active)
            {
                plan.Heading = Forward(plane);
                plan.CommandHeight = plan.SpeedTrim = 0;
            }
            if (!plan.Active || op == Order.Orbit || op == Order.Return || op == Order.Hold)
                plan.CruiseHeight = Mathf.Max(plane.GlobalPosition().y, 900f);
            ApplyOrder(plan, seat, op, point, alt);

            void Reject()
            {
                if (seat == null) navigation.Status("UNAVAILABLE");
                else Reply(seat.Guest, Message(Fs20CrewOp.NavUpdate, plane.NetId, seat.Lease, (byte)Order.Rejected));
            }
        }

        private static bool IsSetting(Order op) => op >= Order.Altitude && op <= Order.Descent;
        private static int Bearing(Vector2 d) =>
            Mathf.RoundToInt(Mathf.Atan2(d.x,d.y) * Mathf.Rad2Deg + 360) % 360;

        // Send steps, not client-side values. The authority resolves consecutive clicks
        // against the current profile. A completed leg can never edit its successor.
        private static bool ResolveSetting(Aircraft plane, Route plan, Order op, ref Vector2 command)
        {
            int step = (int)command.x, id = (int)command.y;
            if (plan.Returning || step < -1 || step > 1 || id < 0 || id > 16000000) return false;
            var p = plan.Find(id);
            if (p == null || id != 0 && op != Order.Altitude && op != Order.Speed) return false;
            int value;
            switch (op)
            {
                case Order.Altitude:
                    int height = p.Altitude > 0 ? p.Altitude : plan.Defaults.Altitude;
                    if (height == 0) height = Mathf.Max(1000, Mathf.RoundToInt(plane.GlobalPosition().y/500f)*500);
                    value = step == 0 ? 0 : Mathf.Clamp(height + step*500,500,16000);
                    break;
                case Order.Speed:
                    int speed = p.Speed > 0 ? p.Speed : plan.Defaults.Speed;
                    value = step == 0 ? 0 : Mathf.Clamp((speed > 0 ? speed : 800) + step*50,450,1600);
                    break;
                case Order.Heading:
                    int course = plan.Course < 0 ? Bearing(Forward(plane)) : plan.Course;
                    value = step == 0 ? -1 : (course + step*5 + 360)%360;
                    break;
                case Order.Radius: value = step == 0 ? 4500 : Mathf.Clamp(plan.Radius + step*500,3000,20000); break;
                case Order.Turn: value = step < 0 ? -1 : 1; break;
                case Order.Climb: value = step == 0 ? 40 : Mathf.Clamp(plan.Climb + step*5,5,120); break;
                case Order.Descent: value = step == 0 ? 30 : Mathf.Clamp(plan.Descent + step*5,5,100); break;
                default: return false;
            }
            command.x = value;
            return true;
        }

        private void ApplyOrder(Route plan, Seat seat, Order op, Vector2 point = default, int height = 0)
        {
            plan.Apply(op, point, height);
            if (seat == null) { navigation.Status(OrderText(op)); return; }
            var msg = Message(Fs20CrewOp.NavUpdate, seat.Aircraft.NetId, seat.Lease,
                (byte)op, op == Order.Hold ? (uint)height : Metres(point.x));
            msg.ExpectedTarget = Metres(point.y);
            Reply(seat.Guest, msg);
            if (seat.Pilot != null) Reply(seat.Pilot, msg);
        }

        private void ReceiveNav(Route route, Fs20CrewMessage msg)
        {
            var op = (Order)msg.Action;
            if (op != Order.Rejected) route.Apply(op, DecodePoint(msg), (int)msg.Target);
            navigation.Status(OrderText(op));
        }

        private static string OrderText(Order op)
        {
            switch (op)
            {
                case Order.Direct: return "DIRECT";
                case Order.Append: return "WAYPOINT ADDED";
                case Order.Orbit: return "ORBIT";
                case Order.Hold: return "ALTITUDE UPDATED";
                case Order.Return: return "RETURN TO BASE";
                case Order.Advance: return "WAYPOINT REACHED";
                case Order.Landing: return "NATIVE APPROACH";
                case Order.Auto: return "ROUTE CLEARED";
                case Order.Altitude: return "ALTITUDE SET";
                case Order.Speed: return "SPEED SET";
                case Order.Heading: return "COURSE UPDATED";
                case Order.Radius: case Order.Turn: return "ORBIT UPDATED";
                case Order.Climb: case Order.Descent: return "RATE UPDATED";
                default: return "UNAVAILABLE";
            }
        }

        private void AdvanceRoute(Aircraft plane, Route route, Seat seat)
        {
            bool ai = seat == null || seat.Ai != null;
            if (!route.Active && !route.Landing) return;
            var pilot = plane.pilots[0];
            if (ai && pilot.currentState != pilot.AICombatState)
            {
                if (pilot.currentState == pilot.AILandingState && !route.Landing)
                    ApplyOrder(route, seat, Order.Landing);
                return; // Native taxi, takeoff and final approach always keep control.
            }
            if (route.Landing) { ApplyOrder(route, seat, Order.Auto); return; }
            if (route.Points.Count == 0 || route.Orbit || route.Course >= 0) return;
            float range = Vector2.Distance(route.Points[0], Ground(plane));
            if (route.Returning && ai)
            {
                if (range < 12000f && plane.radarAlt > 40f && pilot.AILandingState != null &&
                    plane.GetMissileWarningSystem().knownMissiles.Count == 0)
                {
                    ApplyOrder(route, seat, Order.Landing);
                    pilot.SwitchState(pilot.AILandingState);
                }
                return;
            }
            if (route.Returning) return;
            route.Best = Mathf.Min(route.Best, range);
            if (range < Mathf.Clamp(plane.speed * 4, 500, 1400) ||
                (route.Best < 1800 && range > route.Best + 150))
            {
                route.Heading = Forward(plane);
                ApplyOrder(route, seat, Order.Advance);
            }
        }

        internal static bool NavBearing(Aircraft plane,out float bearing,out float range)
        {
            bearing=0;range=-1;
            var owner=Instance;
            if(!owner||plane!=owner.WsoAircraft||owner.guestBoarding)return false;
            var plan=owner.SinglePlayerWsoAircraft?ControlledSortie(plane)?.Plan:owner.rearRoute;
            if(plan==null)return false;
            if(plan.Course>=0){bearing=plan.Course;return true;}
            if(plan.Points.Count==0)return false;
            var offset=plan.Points[0]-Ground(plane);
            range=offset.magnitude;
            bearing=Mathf.Atan2(offset.x,offset.y)*Mathf.Rad2Deg;
            return true;
        }

        private void UpdateNavigation()
        {
            var plane = WsoAircraft;
            var solo = SinglePlayerWsoAircraft ? ControlledSortie(plane) : null;
            if (solo != null) AdvanceRoute(plane, solo.Plan, null);
            if (plane && !guestBoarding && Fs20WsoView.IsActive)
                navigation.Tick(plane, solo?.Plan ?? rearRoute, true, solo != null || rearHasAi);
            else if (pilotLease != 0 && GameManager.GetLocalAircraft(out var human) && human && human.NetId == pilotAircraft)
                navigation.Tick(human, pilotRoute, false, false);
            else navigation.Hide();
        }

        // Only replace the combat destination. Native evasion, terrain avoidance, autopilot,
        // fuel decisions, takeoff and landing remain in the game's own pilot states.
        private static Route Flying(Aircraft a)
        {
            var plan = ControlledSortie(a)?.Plan;
            if (plan == null || !plan.Active || a.Player || !a.LocalSim || a.disabled ||
                a.GetFuelLevel() < a.GetAircraftParameters().lowFuelThreshold) return null;
            return plan;
        }

        private static bool AllowCombatChoice(AIPilotCombatModes __instance) =>
            Flying(CombatAircraft(__instance)) == null;

        private static bool FlyRoute(AIPilotCombatModes __instance, ref GlobalPosition ___destination,
            ref bool ___aimVelocity, ref bool ___followTerrain, ref float ___targetHeight,
            ref float ___aimEffort, ref Vector3 ___aimTargetVel, ref float ___timeWithoutTarget)
        {
            var a = CombatAircraft(__instance);
            var plan = Flying(a);
            if (plan == null) return true;
            var here = Ground(a);
            Vector2 dir = plan.Heading;
            if (plan.Course >= 0)
            {
                float angle = plan.Course * Mathf.Deg2Rad;
                dir = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
            }
            else if (plan.Points.Count > 0)
            {
                Vector2 to = plan.Points[0] - here;
                dir = to.normalized;
                if (plan.Orbit)
                {
                    float radius = plan.Radius;
                    if (to.sqrMagnitude < 100) dir = Forward(a);
                    else
                    {
                        var tangent = new Vector2(-dir.y, dir.x) * plan.Turn;
                        dir = (tangent + dir * Mathf.Clamp((to.magnitude - radius) / 1600f, -1.5f, 3)).normalized;
                    }
                }
            }
            var pos = a.GlobalPosition();
            // Do not feed the climb from each turn back into the next altitude request.
            float target = plan.TargetAltitude > 0 ? plan.TargetAltitude : plan.CruiseHeight;
            // Slew the vertical reference in simulation time. Limit accumulated error
            // when native terrain avoidance, takeoff or evasive manoeuvres take over.
            if (plan.CommandHeight <= 0) plan.CommandHeight = pos.y;
            plan.CommandHeight = Mathf.Clamp(plan.CommandHeight, pos.y - 350, pos.y + 350);
            plan.CommandHeight = Mathf.MoveTowards(plan.CommandHeight, target,
                (target > plan.CommandHeight ? plan.Climb : plan.Descent) * Time.fixedDeltaTime);
            float height = plan.CommandHeight;
            ___destination = new GlobalPosition(pos.x + dir.x * 7000f, height, pos.z + dir.y * 7000f);
            ___aimVelocity = true;
            ___aimEffort = 1f;
            ___aimTargetVel = Vector3.zero;
            ___followTerrain = true;
            ___targetHeight = Mathf.Clamp(a.radarAlt + height - pos.y, 160f, 16500f);
            ___timeWithoutTarget = 0;
            float speed = plan.TargetSpeed > 0 ? plan.TargetSpeed / 3.6f : 225f;
            float error = speed - a.speed;
            float nominal = a.GetAircraftParameters().cruiseThrottle + error * .018f;
            float throttle = nominal + plan.SpeedTrim;
            if (error > 0 ? throttle < 1f : throttle > 0f)
                plan.SpeedTrim = Mathf.Clamp(plan.SpeedTrim + error * .0018f * Time.fixedDeltaTime,-.95f,.9f);
            a.GetInputs().throttle = Mathf.Clamp(throttle,.01f,1f);
            return false;
        }
    }
}
