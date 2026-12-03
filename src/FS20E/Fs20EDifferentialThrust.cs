using System;
using System.Linq;
using HarmonyLib;
using Japensou.NuclearOption.VortexConventional;
using UnityEngine;

public sealed class Fs20EDifferentialThrust : MonoBehaviour
{
    [SerializeField] Turbojet left, right;
    static readonly AccessTools.FieldRef<Turbojet, bool> Operable = AccessTools.FieldRefAccess<Turbojet, bool>("operable");
    static readonly AccessTools.FieldRef<Turbojet, bool> HasFuel = AccessTools.FieldRefAccess<Turbojet, bool>("hasFuel");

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

    static void Mix(Turbojet __instance, Aircraft ___aircraft, ControlInputs ___controlInputs, out float? __state)
    {
        __state = null;
        if (!___aircraft || !___aircraft.TryGetComponent<Fs20EDifferentialThrust>(out var mixer) ||
            !___aircraft.Ignition || ___aircraft.gearDeployed || !(bool)Fs20Tuning.Airborne.GetValue(___aircraft) ||
            !___aircraft.GetControlsFilter().GetFlyByWire().Enabled || ___controlInputs == null ||
            !Available(mixer.left) || !Available(mixer.right)) return;

        float throttle = ___controlInputs.throttle;
        float yaw = ___controlInputs.yaw;
        if (!float.IsFinite(throttle) || !float.IsFinite(yaw) ||
            throttle < .2f || Mathf.Abs(yaw) < .02f) return;

        // Positive yaw uses the left engine's greater forward force.
        float delta = Mathf.Clamp(yaw, -1f, 1f) * .08f;
        const float burnerStart = .9f; // FS-20E's inherited nozzle stage
        float floor = throttle > burnerStart ? burnerStart : 0f;
        float ceiling = throttle > burnerStart ? 1f : burnerStart;
        __state = throttle;
        ___controlInputs.throttle = Mathf.Clamp(throttle + (__instance == mixer.left ? delta : -delta), floor, ceiling);
    }

    static Exception Restore(Exception __exception, ControlInputs ___controlInputs, float? __state)
    {
        if (__state.HasValue) ___controlInputs.throttle = __state.Value;
        return __exception;
    }

    static bool Available(Turbojet jet) => jet && jet.isActiveAndEnabled &&
        Operable(jet) && HasFuel(jet) && !jet.GetComponent<UnitPart>().IsDetached();
}

public sealed class Fs20EEnvelopeProtection : MonoBehaviour
{
    const float ReferenceG = 10f;
    const float MaxAlpha = 32f;
    readonly Fs20PitchGovernor governor = new Fs20PitchGovernor();
    float pathRateUp;
    Vector3 levelRight;
    float pilotBank, bankWeight;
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

    void HoldBank(ControlInputs inputs, Quaternion rotation, float alpha, float dt)
    {
        float rollDemand = Mathf.Abs(inputs.roll);
        if (rollDemand >= .04f || Mathf.Abs(inputs.yaw) >= .04f)
        {
            levelRight = Vector3.zero;
            bankWeight = 0f;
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
        pathRateUp = 0f;
        levelRight = Vector3.zero;
        bankWeight = 0f;
    }

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(AIPilotLandingState), "TouchedDown"),
            prefix: new HarmonyMethod(typeof(Fs20EEnvelopeProtection), nameof(BeginRunwayRoll)),
            finalizer: new HarmonyMethod(typeof(Fs20EEnvelopeProtection), nameof(EndRunwayRoll)));
        harmony.Patch(AccessTools.Method(typeof(ControlsFilter), "Filter"),
            prefix: new HarmonyMethod(typeof(Fs20EEnvelopeProtection), nameof(Prepare)));
    }

    static void Prepare(ControlsFilter __instance, ControlInputs __0, Rigidbody __2, bool __4, Aircraft ___aircraft,
        float ___minSpeed, float ___minAlt)
    {
        if (!___aircraft || !___aircraft.TryGetComponent<Fs20EEnvelopeProtection>(out var protection)) return;
        // The gear can be down during an assisted flare or go-around. Keep
        // the same envelope in the air and leave ground rotation to the game.
        if (__2 && protection == rollout)
        {
            protection.DeRotate(__instance, __0, __2, ___aircraft, __4, ___minSpeed, ___minAlt);
            return;
        }
        bool groundRoll = ___aircraft.gearDeployed && !(bool)Fs20Tuning.Airborne.GetValue(___aircraft);
        if (!__4 || !__instance.GetFlyByWire().Enabled || !__2 || groundRoll ||
            ___aircraft.speed < ___minSpeed || ___aircraft.radarAlt < ___minAlt)
        {
            protection.ResetProtection();
            return;
        }

        Vector3 flow = __2.velocity - ___aircraft.GetWindVelocity();
        Vector3 localFlow = Quaternion.Inverse(__2.rotation) * flow;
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
        Vector3 localAcceleration = Quaternion.Inverse(__2.rotation) * acceleration;
        float longitudinalSpeedSquared = localFlow.y * localFlow.y + localFlow.z * localFlow.z;
        float pathRate = (localFlow.z * localAcceleration.y - localFlow.y * localAcceleration.z) /
            Mathf.Max(900f, longitudinalSpeedSquared);
        protection.pathRateUp = Mathf.Lerp(protection.pathRateUp, pathRate, 1f - Mathf.Exp(-dt / .12f));
        float incidenceRate = pitchRate - protection.pathRateUp;
        float incidenceError = (MaxAlpha - alpha) * Mathf.Deg2Rad;
        float rateCeiling = protection.pathRateUp + .95f * incidenceError - .25f * incidenceRate;
        protection.HoldBank(__0, __2.rotation, alpha, dt);
        __0.pitch = protection.governor.Step(__0.pitch, speed, normalG, alpha, limit, MaxAlpha,
            dt, fullRate / limit, pitchRate, gravityG, alongFlow, alphaRateCeiling: rateCeiling);
        Fs20Tuning.TrackProtection(__instance, ___aircraft, normalG, alpha, limit, MaxAlpha, 1f, protection.governor.LoadRate);
    }
}
