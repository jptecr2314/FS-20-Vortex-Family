using System;
using System.Linq;
using HarmonyLib;
using Japensou.NuclearOption.VortexConventional;
using UnityEngine;

public sealed class Fs20EDifferentialThrust : MonoBehaviour
{
    [SerializeField] Turbojet left, right;
    internal Turbojet Left => left;
    internal Turbojet Right => right;
    internal static bool RunningHardware(Turbojet jet) => jet && Operable(jet);
    internal static bool Failed(Turbojet jet) => !RunningHardware(jet) || jet.engineFire;
    static readonly AccessTools.FieldRef<Turbojet, bool> Operable = AccessTools.FieldRefAccess<Turbojet, bool>("operable");
    static readonly AccessTools.FieldRef<Turbojet, bool> HasFuel = AccessTools.FieldRefAccess<Turbojet, bool>("hasFuel");

    static readonly AccessTools.FieldRef<Turbojet,Vector3> Vectoring =
        AccessTools.FieldRefAccess<Turbojet,Vector3>("thrustVectoring");
    static readonly AccessTools.FieldRef<Turbojet,Vector3> VectoringGain =
        AccessTools.FieldRefAccess<Turbojet,Vector3>("thrustVectoringGain");

    struct JetInput
    {
        internal float? Throttle;
        internal Vector3? Vector, Gain;
    }

    internal static void Bind(Transform root, Turbojet left, Turbojet right)
    {
        var mixer = root.gameObject.AddComponent<Fs20EDifferentialThrust>();
        mixer.left = left;
        mixer.right = right;
    }

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(Turbojet), "FixedUpdate"),
            prefix: new HarmonyMethod(typeof(Fs20EDifferentialThrust), nameof(Mix)),
            finalizer: new HarmonyMethod(typeof(Fs20EDifferentialThrust), nameof(Restore)));
    }

    static void Mix(Turbojet __instance, Aircraft ___aircraft, ControlInputs ___controlInputs, out JetInput __state)
    {
        __state = default;
        if (!___aircraft || !___aircraft.TryGetComponent<Fs20EDifferentialThrust>(out var mixer) ||
            (mixer.left!=__instance && mixer.right!=__instance) || !___aircraft.Ignition ||
            ___aircraft.gearDeployed || !(bool)Fs20Tuning.Airborne.GetValue(___aircraft) ||
            ___controlInputs==null || !Available(mixer.left) || !Available(mixer.right)) return;

        bool ex=___aircraft.definition && ___aircraft.definition.jsonKey==Fs20EPlugin.ExKey;
        if (ex) MixVectoring(__instance,___aircraft,___controlInputs,__instance==mixer.left,ref __state);
        if (!___aircraft.GetControlsFilter().GetFlyByWire().Enabled) return;

        float throttle = ___controlInputs.throttle;
        float yaw = ___controlInputs.yaw;
        if (___aircraft.TryGetComponent<Fs20EEnvelopeProtection>(out var protection))
            yaw = protection.GetRequestedYaw(___aircraft, yaw);
        if (!float.IsFinite(throttle) || !float.IsFinite(yaw) ||
            throttle < .2f || Mathf.Abs(yaw) < .02f) return;

        // Positive yaw uses the left engine's greater forward force.
        float delta = Mathf.Clamp(yaw, -1f, 1f) * .08f;
        if (ex)
            delta *= Fs20ExSplitControl.DifferentialGain(___aircraft) / Fs20EPlugin.ExThrustMultiplier;
        const float burnerStart = .9f; // FS-20E's inherited nozzle stage
        float floor = throttle > burnerStart ? burnerStart : 0f;
        float ceiling = throttle > burnerStart ? 1f : burnerStart;
        __state.Throttle = throttle;
        ___controlInputs.throttle = Mathf.Clamp(throttle + (__instance == mixer.left ? delta : -delta), floor, ceiling);
    }

    static void MixVectoring(Turbojet jet, Aircraft aircraft, ControlInputs inputs, bool left, ref JetInput state)
    {
        if (!float.IsFinite(aircraft.speed) || !float.IsFinite(inputs.pitch) ||
            !float.IsFinite(inputs.roll) || Mathf.Abs(inputs.roll)<.005f) return;

        Vector3 vector=Vectoring(jet);
        Vector3 gain=VectoringGain(jet);
        float roll=Mathf.Clamp(inputs.roll,-1f,1f);
        float authority=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(125f,205f,aircraft.speed));
        float pitch=-Mathf.Clamp(inputs.pitch*gain.x,-1f,1f)*vector.x;
        float deflection=Mathf.Clamp(pitch-roll*(left ? 5f : -5f)*authority,-10f,10f);

        // The game's own nozzle update applies this differential roll term to
        // its driven hinges, exhaust and thrust transform during this jet's tick.
        state.Vector=vector;
        state.Gain=gain;
        vector.z=(pitch-deflection)/roll;
        gain.z=1f;
        Vectoring(jet)=vector;
        VectoringGain(jet)=gain;
    }

    static Exception Restore(Turbojet __instance, Exception __exception, ControlInputs ___controlInputs, JetInput __state)
    {
        if (__state.Throttle.HasValue) ___controlInputs.throttle=__state.Throttle.Value;
        if (__state.Vector.HasValue) Vectoring(__instance)=__state.Vector.Value;
        if (__state.Gain.HasValue) VectoringGain(__instance)=__state.Gain.Value;
        return __exception;
    }

    static bool Available(Turbojet jet) => jet && jet.isActiveAndEnabled &&
        Operable(jet) && HasFuel(jet) && !jet.GetComponent<UnitPart>().IsDetached();
}

public sealed class Fs20EEnvelopeProtection : MonoBehaviour
{
    const float ReferenceG = 10f;
    const float MaxAlpha = 32f;
    const float PlayerAxisDeadband = .001f;
    static readonly AccessTools.FieldRef<ControlsFilter.FlyByWire, float> YawTightness =
        AccessTools.FieldRefAccess<ControlsFilter.FlyByWire, float>("yawTightness");
    readonly Fs20PitchGovernor governor = new Fs20PitchGovernor();
    readonly Fs20EPlayerLaw playerLaw = new Fs20EPlayerLaw();
    float pathRateUp;
    Vector3 levelRight;
    float pilotBank, bankWeight;
    Vector3 pilotDemand;
    [SerializeField] LandingGear leftMain, rightMain;
    [ThreadStatic] static Fs20EEnvelopeProtection rollout;
    const float RecontactSeconds = .5f;
    const float RecontactAltitude = .75f;
    float runwayGrade;
    float lastMainContact = float.NegativeInfinity;
    AIPilotLandingState touchdownState;
    Airbase.Runway touchdownRunway;

    internal static void Bind(Aircraft aircraft)
    {
        var protection = aircraft.gameObject.AddComponent<Fs20EEnvelopeProtection>();
        var gear = aircraft.GetComponentsInChildren<LandingGear>(true);
        protection.leftMain = gear.Single(wheel => wheel.name == "gear_L_sprung");
        protection.rightMain = gear.Single(wheel => wheel.name == "gear_R_sprung");
    }

    static void BeginRunwayRoll(AIPilotLandingState __instance, Aircraft ___aircraft,
        Airbase.Runway.RunwayUsage ___runwayUsage,
        out Fs20EEnvelopeProtection __state)
    {
        __state = rollout;
        rollout = null;
        var runway = ___runwayUsage.Runway;
        if (!___aircraft || !___aircraft.gearDeployed || runway == null || !runway.airbase ||
            runway.airbase.AttachedAirbase ||
            !___aircraft.TryGetComponent<Fs20EEnvelopeProtection>(out var protection)) return;

        var left = protection.leftMain;
        var right = protection.rightMain;
        if (!left || !right || !left.isActiveAndEnabled || !right.isActiveAndEnabled) return;

        float now = Time.fixedTime;
        if (left.WeightOnWheel(.02f) || right.WeightOnWheel(.02f))
        {
            protection.lastMainContact = now;
            protection.touchdownState = __instance;
            protection.touchdownRunway = runway;
        }
        // A short unload is still part of this touchdown. Bridge it only near
        // the runway, after real main-wheel contact in the current landing.
        else if (protection.touchdownState != __instance || protection.touchdownRunway != runway ||
            ___aircraft.radarAlt > RecontactAltitude || now - protection.lastMainContact > RecontactSeconds)
            return;

        // Keep the runway attitude reference through an asymmetric first touch.
        Vector3 direction = runway.GetDirection(___runwayUsage.Reverse).normalized;
        protection.runwayGrade = Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f));
        rollout = protection;
    }

    static Exception EndRunwayRoll(Exception __exception, Fs20EEnvelopeProtection __state)
    {
        rollout = __state;
        return __exception;
    }

    void DeRotate(ControlsFilter filter, ControlInputs inputs, Rigidbody body, Aircraft aircraft,
        bool assisted, float minSpeed, float minAlt)
    {
        float noseHeight = (body.rotation * Vector3.forward).y;
        float pitchAboveRunway = Mathf.Asin(Mathf.Clamp(noseHeight, -1f, 1f)) - runwayGrade;
        float error = pitchAboveRunway - .7f * Mathf.Deg2Rad;
        bool rateControlled = assisted && filter.GetFlyByWire().Enabled &&
            aircraft.speed >= minSpeed && aircraft.radarAlt >= minAlt;
        if (rateControlled)
        {
            const float maxRate = 6f * Mathf.Deg2Rad;
            float downwardRate = Mathf.Clamp(1.6f * error, -maxRate, maxRate);
            float fullRate = Fs20Tuning.NativeRatePerG(filter, aircraft, ReferenceG) * ReferenceG;
            inputs.pitch = Mathf.Clamp(downwardRate / Mathf.Max(.05f, fullRate), -.2f, .35f);
        }
        else
        {
            float downwardRate = Vector3.Dot(body.angularVelocity, body.rotation * Vector3.right);
            inputs.pitch = Mathf.Clamp(2.7f * error - .45f * downwardRate, -.12f, .18f);
        }
        ResetProtection();
    }

    static bool HasPlayerPilot(Aircraft aircraft)
    {
        foreach (var pilot in aircraft.pilots)
            if (pilot && pilot.currentState is PilotPlayerState) return true;
        return false;
    }

    internal float GetRequestedYaw(Aircraft aircraft, float stabilizedYaw) =>
        HasPlayerPilot(aircraft) ? pilotDemand.y : stabilizedYaw;

    void HoldBank(ControlInputs inputs, Quaternion rotation, float alpha, float dt, bool playerSteering)
    {
        float rollDemand = Mathf.Abs(inputs.roll);
        if (playerSteering || rollDemand >= .04f || Mathf.Abs(inputs.yaw) >= .04f)
        {
            ReleaseBank();
            return;
        }

        bool pulling = inputs.pitch < -.15f;
        if (!pulling && levelRight == Vector3.zero) return;

        // Releasing pitch leaves the lateral stabilization engaged while
        // airflow is still at high incidence. Fade it out as the flow returns.
        float releaseWeight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(12f, 25f, alpha));
        bankWeight = pulling ? 1f : Mathf.MoveTowards(bankWeight, releaseWeight, 1.4f * dt);
        if (bankWeight <= 0f)
        {
            levelRight = Vector3.zero;
            return;
        }

        Vector3 right = rotation * Vector3.right;
        Vector3 forward = rotation * Vector3.forward;
        Vector3 horizonRight = Vector3.Cross(Vector3.up, forward);
        float horizonStrength = horizonRight.magnitude;
        if (levelRight == Vector3.zero)
        {
            levelRight = horizonStrength < .25f ? right : horizonRight / horizonStrength;
            pilotBank = Vector3.SignedAngle(levelRight, right, forward);
        }

        // Follow heading changes without changing bank. Near vertical, carry
        // the horizon axis through the loop and resume on the nearest side.
        Vector3 reference = Vector3.ProjectOnPlane(levelRight, forward).normalized;
        if (horizonStrength > .2f)
        {
            horizonRight /= horizonStrength;
            if (Vector3.Dot(reference, horizonRight) < 0f) horizonRight = -horizonRight;
            reference = Vector3.Slerp(reference, horizonRight, Mathf.InverseLerp(.2f, .45f, horizonStrength));
        }
        levelRight = reference.sqrMagnitude > .5f ? reference : right;
        Vector3 desiredRight = Quaternion.AngleAxis(pilotBank, forward) * levelRight;
        float error = Vector3.SignedAngle(right, desiredRight, forward);
        float correction = Mathf.Clamp(-.022f * error, -.38f, .38f);
        inputs.roll += correction * bankWeight * (1f - Mathf.InverseLerp(.015f, .04f, rollDemand));
    }

    void ResetProtection()
    {
        governor.Reset();
        playerLaw.Reset();
        pathRateUp = 0f;
        ReleaseBank();
    }

    void ReleaseBank()
    {
        levelRight = Vector3.zero;
        bankWeight = 0f;
    }

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(AIPilotLandingState), "TouchedDown"),
            prefix: new HarmonyMethod(typeof(Fs20EEnvelopeProtection), nameof(BeginRunwayRoll)),
            finalizer: new HarmonyMethod(typeof(Fs20EEnvelopeProtection), nameof(EndRunwayRoll)));
        harmony.Patch(AccessTools.Method(typeof(ControlsFilter), "Filter"),
            prefix: new HarmonyMethod(typeof(Fs20EEnvelopeProtection), nameof(Prepare)),
            postfix: new HarmonyMethod(typeof(Fs20EEnvelopeProtection), nameof(AllocateYaw)));
    }

    static void Prepare(ControlsFilter __instance, ControlInputs __0, Vector3 __1, Rigidbody __2, bool __4, Aircraft ___aircraft,
        float ___minSpeed, float ___minAlt, out float __state)
    {
        __state = 0f;
        if (!___aircraft || !___aircraft.TryGetComponent<Fs20EEnvelopeProtection>(out var protection)) return;
        bool player = HasPlayerPilot(___aircraft);
        protection.pilotDemand = player ? __1 : Vector3.zero;
        // The gear can be down during an assisted flare or go-around. Keep
        // the same envelope in the air and leave ground rotation to the game.
        if (__2 && protection == rollout)
        {
            protection.DeRotate(__instance, __0, __2, ___aircraft, __4, ___minSpeed, ___minAlt);
            return;
        }
        bool groundRoll = ___aircraft.gearDeployed && !(bool)Fs20Tuning.Airborne.GetValue(___aircraft);
        if ((!__4 && !player) || !__instance.GetFlyByWire().Enabled || !__2 || groundRoll ||
            ___aircraft.speed < ___minSpeed || ___aircraft.radarAlt < ___minAlt)
        {
            protection.ResetProtection();
            return;
        }

        Vector3 flow = __2.velocity - ___aircraft.GetWindVelocity();
        var inverse = Quaternion.Inverse(__2.rotation);
        Vector3 localFlow = inverse * flow;
        float speed = flow.magnitude;
        if (!float.IsFinite(speed) || speed < 30f || localFlow.z <= 0f)
        {
            protection.ResetProtection();
            return;
        }

        float alpha = -Mathf.Atan2(localFlow.y, localFlow.z) * Mathf.Rad2Deg;
        Vector3 up = __2.rotation * Vector3.up;
        float normalG = Vector3.Dot(___aircraft.accel - Physics.gravity / 9.81f, up);
        float limit = ReferenceG * 13000f / Mathf.Max(13000f, ___aircraft.GetMass());
        float fullRate = Fs20Tuning.NativeRatePerG(__instance, ___aircraft, ReferenceG) * ReferenceG;
        float pitchRate = -Vector3.Dot(__2.angularVelocity, __2.rotation * Vector3.right);
        float gravityG = Vector3.Dot(-Physics.gravity / 9.81f, up);
        Vector3 acceleration = ___aircraft.accel * 9.81f;
        float alongFlow = Vector3.Dot(acceleration, flow / speed);
        float dt = Time.fixedDeltaTime;

        // Track the flight path and ease the rate command toward the AoA limit.
        Vector3 localAcceleration = inverse * acceleration;
        float longitudinalSpeedSquared = localFlow.y * localFlow.y + localFlow.z * localFlow.z;
        float pathRate = (localFlow.z * localAcceleration.y - localFlow.y * localAcceleration.z) /
            Mathf.Max(900f, longitudinalSpeedSquared);
        protection.pathRateUp = Mathf.Lerp(protection.pathRateUp, pathRate, 1f - Mathf.Exp(-dt / .12f));
        float incidenceRate = pitchRate - protection.pathRateUp;
        float alphaLimit = player ? MaxAlpha : Fs20ExSplitControl.DefenceAlpha(___aircraft, MaxAlpha, speed, alpha);
        float incidenceError = (alphaLimit - alpha) * Mathf.Deg2Rad;
        float rateCeiling = protection.pathRateUp + .95f * incidenceError - .25f * incidenceRate;
        float demand = __0.pitch;
        if (player)
        {
            Vector3 angular = inverse * __2.angularVelocity;
            rateCeiling = protection.playerLaw.ObserveIncidence(localFlow, localAcceleration, angular, alpha, MaxAlpha, dt);
            bool gearUp = !___aircraft.gearDeployed;
            if (__4 && gearUp)
                demand = Fs20EPlayerLaw.PitchDemand(demand, speed, ___aircraft.airDensity, limit, gravityG, normalG, fullRate, localFlow);
            __state = protection.playerLaw.CoordinateYaw(localFlow, angular, inverse * Physics.gravity,
                __4 && gearUp && Mathf.Abs(__1.y) <= PlayerAxisDeadband, dt);
        }
        else protection.playerLaw.Reset();

        // Track available pull authority even in manual flight. Limiting the
        // stick amplitude itself makes input pick-up depend on the last pull.
        float governed = protection.governor.Step(player ? -1f : demand, speed, normalG, alpha, limit, alphaLimit,
            dt, fullRate / limit, pitchRate, gravityG, alongFlow, alphaRateCeiling: rateCeiling);
        if (!__4)
        {
            protection.ReleaseBank();
            return;
        }

        // Inputs here have already passed the game's input-device dead zones.
        bool playerSteering = player && (Mathf.Abs(__1.y) > PlayerAxisDeadband || Mathf.Abs(__1.z) > PlayerAxisDeadband);
        protection.HoldBank(__0, __2.rotation, alpha, dt, playerSteering);
        // The pilot asks for a maneuver. Reduce its magnitude near the limit;
        // leave the native rate loop to brake the actual rotation.
        __0.pitch = player ? Mathf.Max(demand, Mathf.Min(0f, governed)) : governed;
        // In player flight the rate ceiling already handles incidence. Adding
        // a second AoA correction to native trim causes a dive on FA re-entry.
        float trimAlpha = player ? Mathf.Min(alpha, MaxAlpha) : alpha;
        Fs20Tuning.TrackProtection(__instance, ___aircraft, normalG, trimAlpha, limit, alphaLimit, 1f, protection.governor.LoadRate);
    }

    static void AllocateYaw(ControlsFilter __instance, ControlInputs __0, float __state)
    {
        if (__state == 0f) return;
        var fbw = __instance.GetFlyByWire();
        // Add the coordinated rate to the native yaw loop's output. The same
        // input drives the attached rudders and the nozzles still able to vector.
        // Keep the pilot's own yaw and throttle available to the engine mixer.
        float correction = __state * YawTightness(fbw) * fbw.GetRemapFactor();
        __0.yaw = Mathf.Clamp(__0.yaw + Mathf.Clamp(correction, -.45f, .45f), -1f, 1f);
    }
}
