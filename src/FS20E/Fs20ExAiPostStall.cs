using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Japensou.NuclearOption.VortexConventional;
using UnityEngine;

// Optional maneuver inside the EX's native combat state. The pilot uses the
// same input filtering, engine and aerodynamic forces as the aircraft.
internal static class Fs20ExAiPostStall
{
    enum Phase { Native, PitchUp, Reversal, Recover }

    sealed class Maneuver
    {
        internal Phase Phase;
        internal bool Assist;
        internal Aircraft Target;
        internal float Started, ReadyAfter, PeakAlpha;
        internal float EntryHeading, HeadingTravel;
    }

    static readonly ConditionalWeakTable<Aircraft,Maneuver> maneuvers =
        new ConditionalWeakTable<Aircraft,Maneuver>();
    static readonly System.Reflection.FieldInfo evadeMode=AccessTools.Field(typeof(AIPilotCombatModes),"evadeMode");

    internal static void Install(Harmony harmony)
    {
        var type=typeof(Fs20ExAiPostStall);
        harmony.Patch(AccessTools.Method(typeof(AIPilotCombatModes),"FixedUpdateState"),
            prefix:new HarmonyMethod(type,nameof(Step)),postfix:new HarmonyMethod(type,nameof(KeepPursuitPower)));
        harmony.Patch(AccessTools.Method(typeof(AIPilotCombatModes),"LeaveState"),
            prefix:new HarmonyMethod(type,nameof(Leave)));
    }

    internal static string State(Aircraft aircraft) =>
        aircraft && maneuvers.TryGetValue(aircraft,out var maneuver) ? maneuver.Phase.ToString() : "Native";

    static void KeepPursuitPower(AIPilotCombatModes __instance, Aircraft ___aircraft, Unit ___currentTarget,
        bool ___targetAccurate, bool ___targetObscured, bool ___followTerrain, bool ___climbing)
    {
        if (!Fs20AiGuidance.IsExCombat(___aircraft) || !___targetAccurate || ___targetObscured ||
            !(___currentTarget is Aircraft contact) || !contact || contact.disabled || !contact.rb ||
            contact.NetworkHQ==___aircraft.NetworkHQ || ___aircraft.radarAlt<450f ||
            (___aircraft.radarAlt<1200f && (___followTerrain || ___climbing)) ||
            Convert.ToInt32(evadeMode.GetValue(__instance))!=0 ||
            maneuvers.TryGetValue(___aircraft,out var maneuver) && maneuver.Phase!=Phase.Native) return;

        string mode=__instance.GetCurrentState();
        if (mode!="Using Guns" && mode!="Flying To Target") return;

        var body=___aircraft.CockpitRB();
        if (!body) return;
        Vector3 offset=contact.GlobalPosition()-___aircraft.GlobalPosition();
        float range=offset.magnitude;
        if (range<65f || range>4200f) return;
        Vector3 line=offset/range;
        if (Vector3.Dot(body.transform.forward,line)<.80f || Vector3.Dot(contact.rb.transform.forward,line)<.65f)
            return;
        float closing=Vector3.Dot(body.velocity-contact.rb.velocity,line);
        float requestedClosure=Mathf.Clamp((range-165f)*.065f,0f,54f);
        // Feed power into an opening gap. A settled chase needs its native
        // throttle to avoid overshooting during the gun pass.
        float opening=1f-Mathf.InverseLerp(-3f,8f,closing);
        float demand=opening*Mathf.InverseLerp(0f,24f,requestedClosure-closing);
        var controls=___aircraft.GetInputs();
        controls.throttle=Mathf.Lerp(controls.throttle,1f,demand);
    }

    static bool Step(Pilot __0, Aircraft ___aircraft, Unit ___currentTarget, bool ___targetAccurate)
    {
        if (!Fs20AiGuidance.IsExCombat(___aircraft)) return true;
        var body=___aircraft.CockpitRB();
        if (!body) return true;

        Vector3 wind=body.velocity-___aircraft.GetWindVelocity();
        Vector3 flow=body.transform.InverseTransformDirection(wind);
        float speed=wind.magnitude;
        float alpha=Mathf.Atan2(-flow.y,flow.z)*Mathf.Rad2Deg;
        Vector3 nose=body.transform.forward;
        float attitude=Mathf.Asin(Mathf.Clamp(nose.y,-1f,1f))*Mathf.Rad2Deg;
        float bank=Vector3.SignedAngle(Vector3.Cross(Vector3.up,nose),body.transform.right,nose);
        Vector3 rates=body.transform.InverseTransformDirection(body.angularVelocity)*Mathf.Rad2Deg;
        float pitchRate=-rates.x;

        if (!maneuvers.TryGetValue(___aircraft,out var maneuver) || maneuver.Phase==Phase.Native)
        {
            if (maneuver!=null && Time.time<maneuver.ReadyAfter) return true;
            var contact=___currentTarget as Aircraft;
            if (!contact || !___targetAccurate)
            {
                contact=__0.GetPrimaryTarget() as Aircraft;
                if (!contact || !___aircraft.NetworkHQ ||
                    !___aircraft.NetworkHQ.IsTargetPositionAccurate(contact,2f)) return true;
            }
            if (!CanEnter(___aircraft,body,contact,speed,alpha,attitude,bank)) return true;

            maneuver=maneuvers.GetValue(___aircraft,_=>new Maneuver());
            maneuver.Assist=___aircraft.flightAssist;
            maneuver.Target=contact;
            maneuver.Phase=Phase.PitchUp;
            maneuver.Started=Time.time;
            maneuver.PeakAlpha=0f;
            maneuver.EntryHeading=body.rotation.eulerAngles.y;
            maneuver.HeadingTravel=0f;
            ___aircraft.SetFlightAssist(false);
        }

        float age=Time.time-maneuver.Started;
        float clearance=___aircraft.radarAlt;
        maneuver.PeakAlpha=Mathf.Max(maneuver.PeakAlpha,alpha);
        maneuver.HeadingTravel=Mathf.Max(maneuver.HeadingTravel,
            Mathf.Abs(Mathf.DeltaAngle(maneuver.EntryHeading,body.rotation.eulerAngles.y)));
        if (age>7f || clearance<300f || !float.IsFinite(speed))
        {
            Finish(___aircraft,maneuver);
            return true;
        }

        if (clearance<550f || body.velocity.y<-65f || speed<61f ||
            !maneuver.Target || maneuver.Target.disabled)
            maneuver.Phase=Phase.Recover;

        var controls=___aircraft.GetInputs();
        controls.brake=0f;
        if (maneuver.Phase==Phase.PitchUp)
        {
            if (alpha>=48f && attitude>38f)
                maneuver.Phase=Phase.Reversal;
            else if (age>=2.9f || attitude>78f)
                maneuver.Phase=Phase.Recover;
            else
            {
                controls.pitch=-1f;
                controls.yaw=0f;
                controls.roll=Mathf.Clamp(bank*.016f,-.42f,.42f);
                controls.throttle=attitude<10f && age<.7f ? .06f : .48f;
            }
        }

        if (maneuver.Phase==Phase.Reversal)
        {
            Vector3 target=(maneuver.Target.GlobalPosition()-___aircraft.GlobalPosition()).normalized;
            Vector3 horizontalNose=Vector3.ProjectOnPlane(nose,Vector3.up).normalized;
            Vector3 horizontalTarget=Vector3.ProjectOnPlane(target,Vector3.up).normalized;
            float turn=Vector3.SignedAngle(horizontalNose,horizontalTarget,Vector3.up);
            float yaw=Mathf.Clamp(turn/60f,-1f,1f);
            if (Mathf.Abs(turn)<24f || maneuver.HeadingTravel>135f || age>4.5f || alpha>76f)
                maneuver.Phase=Phase.Recover;
            else
            {
                controls.pitch=-.64f;
                controls.yaw=yaw*.85f;
                controls.roll=yaw*.26f;
                controls.throttle=.63f;
            }
        }

        if (maneuver.Phase==Phase.Recover)
        {
            if (flow.z>92f && Mathf.Abs(alpha)<19f && Mathf.Abs(bank)<46f &&
                Mathf.Abs(pitchRate)<27f && attitude<24f)
            {
                Finish(___aircraft,maneuver);
                return true;
            }

            // Follow the exit track only after forward flow and usable bank
            // have returned. Keep an incidence margin while accelerating.
            float pitchTarget=Mathf.Clamp(-.25f*body.velocity.y-2f,-8f,14f);
            if (maneuver.Target && !maneuver.Target.disabled && flow.z>55f && Mathf.Abs(bank)<40f)
            {
                Vector3 offset=maneuver.Target.GlobalPosition()-___aircraft.GlobalPosition();
                if (Vector3.Dot(nose,offset.normalized)>.85f)
                {
                    float elevation=Mathf.Atan2(offset.y,Vector3.ProjectOnPlane(offset,Vector3.up).magnitude)*Mathf.Rad2Deg;
                    pitchTarget=Mathf.Clamp(Mathf.Max(pitchTarget,elevation),-8f,22f);
                }
            }
            float requestedRate=Mathf.Clamp(2.1f*(pitchTarget-attitude),-24f,Mathf.Clamp(2.2f*(26f-alpha),-12f,26f));
            controls.pitch=Mathf.Clamp(.022f*(pitchRate-requestedRate),-.60f,.72f);
            controls.roll=Mathf.Clamp(.017f*bank,-.66f,.66f);
            controls.yaw=Mathf.Clamp(-rates.y*.012f,-.30f,.30f);
            controls.throttle=1f;
        }

        ___aircraft.FilterInputs();
        return false;
    }

    static bool CanEnter(Aircraft own,Rigidbody body,Aircraft target,float speed,float alpha,float attitude,float bank)
    {
        if (target.disabled || !target.rb || target.NetworkHQ==own.NetworkHQ || own.radarAlt<850f ||
            body.velocity.y<-23f || speed<91f || speed>156f || Mathf.Abs(alpha)>21f ||
            Mathf.Abs(attitude)>19f || Mathf.Abs(bank)>45f) return false;

        Vector3 delta=target.GlobalPosition()-own.GlobalPosition();
        float range=delta.magnitude;
        if (range<170f || range>870f || Mathf.Abs(delta.y)>175f) return false;
        Vector3 line=delta/range;
        float closure=Vector3.Dot(body.velocity-target.rb.velocity,line);
        if (closure<36f || Vector3.Dot(-body.transform.forward,line)<.74f) return false;
        float passTime=range/closure;
        return passTime>=1.0f && passTime<=7.3f;
    }

    static void Leave(Aircraft ___aircraft)
    {
        if (___aircraft && maneuvers.TryGetValue(___aircraft,out var phase) && phase.Phase!=Phase.Native)
            Finish(___aircraft,phase);
    }

    static void Finish(Aircraft aircraft,Maneuver maneuver)
    {
        aircraft.SetFlightAssist(maneuver.Assist);
        maneuver.Phase=Phase.Native;
        maneuver.Target=null;
        maneuver.ReadyAfter=Time.time+17f;
    }
}
