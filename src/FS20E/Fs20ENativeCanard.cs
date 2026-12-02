using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.Jobs;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class Fs20ENativeCanard : MonoBehaviour
{
    [SerializeField] int side;

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(ControlSurface), "UpdateJobFields"),
            postfix: new HarmonyMethod(typeof(Fs20ENativeCanard), nameof(MixInputs)));
    }

    static void MixInputs(ControlSurface __instance, ref PtrAllocation<ControlSurfaceFields> ___JobFields)
    {
        if (!___JobFields.IsCreated || !__instance.TryGetComponent<Fs20ENativeCanard>(out var panel)) return;
        ref var fields = ref ___JobFields.Ref();
        if (fields.IsDetached) return;
        // The authored pivot uses one combined ±15° stop with ±6° of roll.
        // Feed that single demand to the native servo before its physics job.
        fields.controlInputs.pitch = Mathf.Clamp(-fields.controlInputs.pitch -
            .4f * panel.side * fields.controlInputs.roll, -1f, 1f);
    }

    internal static float Bind(Aircraft aircraft)
    {
        var markers = aircraft.GetComponentsInChildren<Fs20ECanardVisual>(true);
        if (markers.Length != 2) throw new InvalidOperationException("Missing authored FS-20E canard pair.");
        float addedMass = 0f;
        foreach (var marker in markers)
        {
            var pivot = marker.transform;
            var supportingPart = pivot.GetComponentInParent<AeroPart>(true);
            var suffix = pivot.name.EndsWith(" L", StringComparison.Ordinal) ? "L" : "R";
            var donor = aircraft.transform.Find("engine/wing1b_"+suffix+"/wing2b_"+suffix+
                "/elevator_"+suffix).GetComponent<AeroPart>();
            var filters = pivot.GetComponentsInChildren<MeshFilter>(true)
                .Where(f => f.sharedMesh).OrderByDescending(f => f.sharedMesh.vertexCount).ToArray();
            if (!supportingPart || filters.Length == 0) throw new InvalidOperationException("Unbound E foreplane.");

            var go = new GameObject("FS-20E canard " + suffix) {layer = supportingPart.gameObject.layer};
            go.transform.SetParent(supportingPart.transform, false);
            go.transform.SetPositionAndRotation(pivot.position, pivot.rotation);
            pivot.SetParent(go.transform, true);
            Object.DestroyImmediate(marker);
            var owner = go.AddComponent<AeroPart>();
            owner.parentUnit = aircraft;
            foreach (var field in new[]{"airfoil","streamlining","wingEffectiveness","airflowChanneling","buoyancy","simplePhysics",
                "armorProperties","hitSound","disintegrationEffects","structuralThreshold","integrityThreshold","hitPoints"})
            {
                var descriptor = AccessTools.Field(typeof(AeroPart), field);
                descriptor.SetValue(owner, descriptor.GetValue(donor));
            }
            var donorEffects = (List<DamageEffect>)AccessTools.Field(typeof(UnitPart),"damageEffects").GetValue(donor);
            AccessTools.Field(typeof(UnitPart),"damageEffects").SetValue(owner, donorEffects == null ?
                new List<DamageEffect>() : new List<DamageEffect>(donorEffects));
            const float panelArea = 3.375f / 2; // saved FS-20E canard-design.json
            float ratio = panelArea / donor.GetWingArea();
            owner.SetWingArea(panelArea);
            owner.mass = donor.mass * ratio;
            owner.dragArea = donor.dragArea * ratio;
            AccessTools.Field(typeof(UnitPart),"baseMass").SetValue(owner,owner.mass);
            AccessTools.Field(typeof(AeroPart),"liftNormal").SetValue(owner,pivot);

            var hi = filters[0];
            var center = go.transform.InverseTransformPoint(hi.transform.TransformPoint(hi.sharedMesh.bounds.center));
            AccessTools.Field(typeof(AeroPart),"centerOfLift").SetValue(owner,center);
            var cg = new GameObject("Canard mass center").transform;
            cg.SetParent(go.transform,false);
            cg.localPosition = center;
            AccessTools.Field(typeof(UnitPart),"centerOfMass").SetValue(owner,cg);
            var joint = donor.Joints.First();
            owner.Joints = new[]{new PartJoint { connectedPart=supportingPart,anchor=pivot,
                breakForce=joint.breakForce,breakTorque=joint.breakTorque,breakSound=joint.breakSound,
                solverIterations=joint.solverIterations }};
            var collider = hi.gameObject.AddComponent<MeshCollider>();
            collider.convex = true;
            collider.sharedMesh = hi.sharedMesh;
            var renderers = filters.Select(f=>f.GetComponent<Renderer>()).Where(r=>r).ToList();
            var damage = AccessTools.Field(typeof(UnitPart),"damageMaterial");
            var supportDamage = (DamageMaterial)damage.GetValue(supportingPart);
            supportDamage?.renderers?.RemoveAll(r=>renderers.Contains(r));
            var template = (DamageMaterial)damage.GetValue(donor);
            damage.SetValue(owner,new DamageMaterial { threshold=template?.threshold??0f,
                renderers=renderers, indices=Array.Empty<byte>() });

            var actuator = go.AddComponent<ControlSurface>();
            var type = typeof(ControlSurface);
            AccessTools.Field(type,"attachedSurface").SetValue(actuator,owner);
            AccessTools.Field(type,"visibleMesh").SetValue(actuator,pivot.gameObject);
            AccessTools.Field(type,"pitchRange").SetValue(actuator,15f);
            var speed = AccessTools.Field(type,"servoSpeed");
            speed.SetValue(actuator,speed.GetValue(donor.GetComponent<ControlSurface>()));
            go.AddComponent<Fs20ENativeCanard>().side = suffix == "L" ? -1 : 1;
            addedMass += owner.mass;
        }
        return addedMass;
    }
}
