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
