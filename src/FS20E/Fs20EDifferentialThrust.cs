using System;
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
    readonly Fs20PitchGovernor governor = new Fs20PitchGovernor();

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(ControlsFilter), "Filter"),
            prefix: new HarmonyMethod(typeof(Fs20EEnvelopeProtection), nameof(Prepare)));
    }

    static void Prepare(ControlsFilter __instance, ControlInputs __0, Rigidbody __2, bool __4, Aircraft ___aircraft,
        float ___minSpeed, float ___minAlt)
    {
        if (!___aircraft || !___aircraft.TryGetComponent<Fs20EEnvelopeProtection>(out var protection)) return;
        if (!__4 || !__instance.GetFlyByWire().Enabled || !__2 || ___aircraft.gearDeployed ||
            ___aircraft.speed < ___minSpeed || ___aircraft.radarAlt < ___minAlt)
        {
            protection.governor.Reset();
            return;
        }

        Vector3 flow = __2.velocity - ___aircraft.GetWindVelocity();
        Vector3 localFlow = Quaternion.Inverse(__2.rotation) * flow;
        float speed = flow.magnitude;
        if (!float.IsFinite(speed) || speed < 30f || localFlow.z <= 0f)
        {
            protection.governor.Reset();
            return;
        }

        float alpha = -Mathf.Atan2(localFlow.y, localFlow.z) * Mathf.Rad2Deg;
        Vector3 up = __2.rotation * Vector3.up;
        float normalG = Vector3.Dot(___aircraft.accel - Physics.gravity / 9.81f, up);
        float limit = 10f * 13000f / Mathf.Max(13000f, ___aircraft.GetMass());
        const float maxAlpha = 32f;
        float knob = Fs20Tuning.NativeRatePerG(__instance, ___aircraft, limit);
        float pitchRate = -Vector3.Dot(__2.angularVelocity, __2.rotation * Vector3.right);
        float gravityG = Vector3.Dot(-Physics.gravity / 9.81f, up);
        float alongFlow = Vector3.Dot(___aircraft.accel * 9.81f, flow / speed);
        __0.pitch = protection.governor.Step(__0.pitch, speed, normalG, alpha, limit, maxAlpha,
            Time.fixedDeltaTime, knob, pitchRate, gravityG, alongFlow);
        Fs20Tuning.TrackProtection(__instance, ___aircraft, normalG, alpha, limit, maxAlpha, 1f, protection.governor.LoadRate);
    }
}
