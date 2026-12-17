using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Japensou.NuclearOption.VortexConventional;
using NuclearOption.Jobs;
using UnityEngine;

public sealed class Fs20ExSplitControl : MonoBehaviour
{
    const float BrakeReferenceSpeed = 135f;
    const float YawReferenceSpeed = 115f;
    const float IdleTransition = .16f;

    [SerializeField] float side;
    [SerializeField] float yawAuthority;

    internal static void Bind(ControlSurface surface, float side, bool outer)
    {
        var panel = surface.gameObject.AddComponent<Fs20ExSplitControl>();
        panel.side = side;
        panel.yawAuthority = outer ? 1f : .65f;
    }

    sealed class DefenceState
    {
        internal float IrWarningTime=-100f;
        internal Missile Threat;
        internal float BreakSide;
    }
    static readonly ConditionalWeakTable<Aircraft,DefenceState> defence = new ConditionalWeakTable<Aircraft,DefenceState>();
    static readonly System.Reflection.MethodInfo chooseEvadeMode = AccessTools.Method(typeof(AIPilotCombatModes),"ChooseEvadeMode");

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(AIPilotCombatModes),"AICombat_OnMissileAlert"),
            postfix:new HarmonyMethod(typeof(Fs20ExSplitControl),nameof(ReactToWarning)));
        harmony.Patch(AccessTools.Method(typeof(AIPilotCombatModes),"RunEvadeMode"),
            postfix:new HarmonyMethod(typeof(Fs20ExSplitControl),nameof(BreakFromIr)));
        harmony.Patch(AccessTools.Method(typeof(ControlSurface), "UpdateJobFields"),
            postfix: new HarmonyMethod(typeof(Fs20ExSplitControl), nameof(MixInputs)));
    }

    static void ReactToWarning(AIPilotCombatModes __instance, MissileWarning.OnMissileWarning __0,
        Aircraft ___aircraft, List<Missile> ___missileAlerts, ref float ___missileReactTime)
    {
        if (!Fs20AiGuidance.IsExCombat(___aircraft) || !__0.missile ||
            __0.missile.targetID!=___aircraft.persistentID || __0.missile.GetSeekerType()!="IR" ||
            ___missileAlerts==null || chooseEvadeMode==null) return;

        // Use the warning from the aircraft's native sensors. Keep the game's
        // choice of countermeasure, ammunition, evade state and cleanup.
        if (!___missileAlerts.Contains(__0.missile)) ___missileAlerts.Add(__0.missile);
        var state=defence.GetValue(___aircraft,_=>new DefenceState());
        var body=___aircraft.CockpitRB();
        if (!body) return;
        float threatSide=Vector3.Dot(__0.missile.transform.position-body.position,body.transform.right);
        state.BreakSide=Mathf.Abs(threatSide)>5f ? -Mathf.Sign(threatSide) : -Mathf.Sign(body.transform.right.y);
        state.Threat=__0.missile;
        state.IrWarningTime=Time.time;
        ___missileReactTime=Mathf.Max(___missileReactTime,.8f);
        chooseEvadeMode.Invoke(__instance,null);
    }

    static void BreakFromIr(ref GlobalPosition __0, Aircraft ___aircraft, Missile ___reactingToMissiles)
    {
        if (!Fs20AiGuidance.IsExCombat(___aircraft) ||
            !defence.TryGetValue(___aircraft,out var state) || !___reactingToMissiles ||
            ___reactingToMissiles!=state.Threat || ___reactingToMissiles.targetID!=___aircraft.persistentID) return;

        var body=___aircraft.CockpitRB();
        if (!body || !___reactingToMissiles.rb) return;
        float age=Time.time-state.IrWarningTime;
        float speed=(body.velocity-___aircraft.GetWindVelocity()).magnitude;
        float height=___aircraft.radarAlt;
        if (age<0f || age>2.5f || height<450f || speed<105f || Mathf.Abs(body.transform.forward.y)>.82f) return;

        Vector3 offset=___reactingToMissiles.transform.position-body.position;
        float range=offset.magnitude;
        float closure=Vector3.Dot(body.velocity-___reactingToMissiles.rb.velocity,offset.normalized);
        if (range<40f || closure<35f) return;

        // Bias the existing native evade destination during the close approach
        // of the identified threat. AutoAim and the flight envelope perform the turn.
        float closing=1f-Mathf.InverseLerp(1.2f,3.2f,range/closure);
        float margin=Mathf.InverseLerp(450f,850f,height)*Mathf.InverseLerp(105f,140f,speed);
        float weight=closing*margin*(1f-Mathf.InverseLerp(1.8f,2.5f,age));
        Vector3 forward=Vector3.ProjectOnPlane(body.velocity,Vector3.up).normalized;
        if (forward.sqrMagnitude<.5f || weight<=0f) return;
        Vector3 right=Vector3.Cross(Vector3.up,forward);
        Vector3 turn=(forward*.55f+right*state.BreakSide+Vector3.up*.13f).normalized;
        var aim=___aircraft.GlobalPosition()+turn*800f;
        __0=__0+(aim-__0)*weight;
    }

    internal static float DefenceAlpha(Aircraft aircraft,float nominal,float speed,float alpha)
    {
        if (!Fs20AiGuidance.IsExCombat(aircraft) || !defence.TryGetValue(aircraft,out var state))
            return nominal;
        float age=Time.time-state.IrWarningTime;
        if (age<0f || age>2.5f || !float.IsFinite(speed) || !float.IsFinite(alpha))
            return nominal;

        float altitude=Mathf.InverseLerp(500f,950f,aircraft.radarAlt);
        float energy=Mathf.InverseLerp(105f,140f,speed) * (1f-Mathf.InverseLerp(180f,235f,speed));
        float recovery=Mathf.InverseLerp(2.5f,1f,age);
        return nominal+14f*altitude*energy*recovery;
    }

    internal static float DifferentialGain(Aircraft aircraft) =>
        Mathf.Lerp(.5f, 1f, PressureGain(EquivalentAirspeed(aircraft), YawReferenceSpeed));

    static float EquivalentAirspeed(Aircraft aircraft)
    {
        float speed = aircraft.rb ? (aircraft.rb.velocity - aircraft.GetWindVelocity()).magnitude : aircraft.speed;
        return Fs20FlightEnvelope.EquivalentSpeed(speed, aircraft.airDensity);
    }

    static float PressureGain(float equivalentAirspeed, float reference)
    {
        float ratio = reference / Mathf.Max(reference, equivalentAirspeed);
        return ratio * ratio;
    }

    static void MixInputs(ControlSurface __instance, Aircraft ___aircraft,
        ref PtrAllocation<ControlSurfaceFields> ___JobFields)
    {
        if (!___aircraft || !___JobFields.IsCreated ||
            !__instance.TryGetComponent<Fs20ExSplitControl>(out var panel)) return;
        ref var fields = ref ___JobFields.Ref();
        if (fields.IsDetached) return;

        float eas = EquivalentAirspeed(___aircraft);
        ref var inputs = ref fields.controlInputs;
        if (!float.IsFinite(eas) || !float.IsFinite(inputs.throttle) ||
            !float.IsFinite(inputs.yaw) || !float.IsFinite(inputs.brake)) return;

        float idleOpening = 1f - Mathf.SmoothStep(0f, 1f, inputs.throttle / IdleTransition);
        float brake = Mathf.Max(idleOpening, Mathf.Clamp01(inputs.brake));
        if (___aircraft.gearDeployed) brake *= .35f;
        float symmetric = brake * PressureGain(eas, BrakeReferenceSpeed);
        float yaw = Mathf.Clamp(inputs.yaw, -1f, 1f) * panel.side;
        float authority = panel.yawAuthority * PressureGain(eas, YawReferenceSpeed);
        // Keep differential drag available while both sides are already open.
        float opening = yaw >= 0f
            ? Mathf.Lerp(symmetric, 1f, yaw * authority)
            : symmetric * (1f + .45f * yaw * authority);

        // Feed the native split servo through its per-surface input copy.
        // Pitch, roll, the real throttle and the native brake are unmodified.
        inputs.throttle = 1f;
        inputs.yaw = panel.side * opening;
    }
}
