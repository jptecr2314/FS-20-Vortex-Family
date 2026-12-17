using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

internal static class Fs20ESystems
{
    const float EngineOffset = .485f;
    const float SeatSpacing = 1.60f;

    internal static float Configure(Aircraft aircraft)
    {
        var root = aircraft.transform;
        float before = root.GetComponentsInChildren<UnitPart>(true).Sum(p => p.mass);
        ConfigureEngines(root);
        var flareEjector = root.GetComponentsInChildren<FlareEjector>(true).Single();
        AccessTools.Field(typeof(Countermeasure), "ammo").SetValue(flareEjector, 164);
        ConfigureCrew(aircraft);
        ConfigureWheels(root);
        return root.GetComponentsInChildren<UnitPart>(true).Sum(p => p.mass) - before;
    }

    static void ConfigureEngines(Transform root)
    {
        var left = root.Find("engine");
        if (!left || left.GetComponents<Turbojet>().Length != 1 || !left.Find("nozzle"))
            throw new InvalidOperationException("Unexpected Vortex propulsion hierarchy.");

        // The donor parks wings, fins and the airbrake under the engine part.
        // Keep their world poses and references while duplicating only propulsion.
        var fixedChildren = left.Cast<Transform>().Where(t => t.name != "nozzle" &&
            t.name != "engine_LOD1").Select(t => new { child=t, index=t.GetSiblingIndex() }).ToArray();
        foreach (var item in fixedChildren) item.child.SetParent(root, true);
        var right = Object.Instantiate(left.gameObject, left.parent, false).transform;
        right.name = "engine_R";

        // Keep the donor hull collider in aircraft coordinates under its original
        // damage owner. A copy on the opposite engine would duplicate the hull.
        var originalCollider = left.GetComponent<MeshCollider>();
        var copiedCollider = right.GetComponent<MeshCollider>();
        if (!originalCollider || !copiedCollider) throw new MissingComponentException("FS-20 engine collider");
        var hull = new GameObject("FS-20E fixed aft hull collider");
        hull.layer = left.gameObject.layer;
        hull.transform.SetParent(left, false);
        var retained = hull.AddComponent<MeshCollider>();
        retained.convex = originalCollider.convex;
        retained.sharedMesh = originalCollider.sharedMesh;
        retained.isTrigger = originalCollider.isTrigger;
        retained.sharedMaterial = originalCollider.sharedMaterial;
        Object.DestroyImmediate(originalCollider);
        Object.DestroyImmediate(copiedCollider);
        var hullPosition = hull.transform.position;

        left.position -= root.right * EngineOffset;
        right.position += root.right * EngineOffset;
        hull.transform.position = hullPosition;
        foreach (var item in fixedChildren)
        {
            item.child.SetParent(left, true);
            item.child.SetSiblingIndex(item.index);
        }

        Fs20EDifferentialThrust.Bind(root, left.GetComponent<Turbojet>(), right.GetComponent<Turbojet>());
        foreach (var engine in new[] { left, right })
        {
            var jet = engine.GetComponent<Turbojet>();
            var nozzles = (JetNozzle[])AccessTools.Field(typeof(Turbojet), "nozzles").GetValue(jet);
            if (nozzles.Length != 1 || !nozzles[0] || !nozzles[0].transform.IsChildOf(engine))
                throw new InvalidOperationException("Native nozzle is not attached to its engine.");
            // The E has two smaller engines. Keep the donor combined baseline
            // until a separate flight calibration provides variant-specific data.
            jet.maxThrust *= .5f;
            ScaleNativeFloat(jet, "fuelConsumptionMin", .5f);
            ScaleNativeFloat(jet, "fuelConsumptionMax", .5f);
            foreach (var nozzle in nozzles)
            {
                var burners = (Array)AccessTools.Field(typeof(JetNozzle), "afterburners").GetValue(nozzle);
                for (int i = 0; i < burners.Length; i++)
                {
                    var burner = burners.GetValue(i);
                    ScaleNativeFloat(burner, "thrust", .5f);
                    ScaleNativeFloat(burner, "fuelConsumption", .5f);
                    burners.SetValue(burner, i);
                }
            }
        }
    }

    internal static void BindPropulsionColliders(Transform root)
    {
        var filters = root.GetComponentsInChildren<MeshFilter>(true);
        foreach (string side in new[]{"L","R"})
        {
            var engine = root.Find(side=="L" ? "engine" : "engine_R");
            var nozzle = engine.Find("nozzle");
            // Both cloned nozzles inherited the full-width, single-engine
            // Vortex collision hull. Replace it with the actual E artwork.
            Object.DestroyImmediate(nozzle.GetComponent<MeshCollider>());
            string prefix = "FS-20E FS-20E Engine "+side+" | ";
            MeshFilter Mesh(string name) => filters.Single(f => f.sharedMesh && f.sharedMesh.name == prefix+name);
            AddCapsule(engine, new[]{Mesh("engine core")});
            AddCapsule(nozzle, new[]{Mesh("swivelDuct1"),Mesh("swivelDuct2"),Mesh("swivelDuct3")});
            foreach(string vane in new[]{"nozzle_vane_upper","nozzle_vane_lower"})
            {
                var skin = Mesh(vane);
                var plate = skin.gameObject.AddComponent<MeshCollider>();
                plate.convex = true;
                plate.sharedMesh = skin.sharedMesh;
            }
        }
        root.gameObject.AddComponent<Fs20EAssemblyContacts>().Configure(root);
    }

    static void AddCapsule(Transform owner, MeshFilter[] sources)
    {
        var points = sources.SelectMany(f => f.sharedMesh.vertices.Select(v =>
            owner.InverseTransformPoint(f.transform.TransformPoint(v)))).ToArray();
        var bounds = new Bounds(points[0], Vector3.zero);
        foreach(var point in points) bounds.Encapsulate(point);
        var hull = owner.gameObject.AddComponent<CapsuleCollider>();
        var size = bounds.size;
        hull.direction = size.z >= size.x && size.z >= size.y ? 2 : size.x > size.y ? 0 : 1;
        int axis = hull.direction;
        hull.center = bounds.center;
        hull.height = size[axis];
        hull.radius = .5f * Mathf.Min(size[(axis+1)%3],size[(axis+2)%3]);
    }

    static void ScaleNativeFloat(object component, string name, float fraction)
    {
        var field = AccessTools.Field(component.GetType(), name);
        field.SetValue(component, (float)field.GetValue(component) * fraction);
    }

    static void ConfigureCrew(Aircraft aircraft)
    {
        // The E inserts 1.60 m between its two stations. Its forward canopy
        // bearing moved with the nose, while the donor hinge stayed mid-glass.
        var canopyHinge = aircraft.transform.Find("liftFan/cockpit/canopyHinge");
        var canopyFrame = canopyHinge ? canopyHinge.Find("canopyFrame") : null;
        if (!canopyFrame || !canopyFrame.GetComponent<Canopy>())
            throw new MissingReferenceException("FS-20 front-hinged canopy");
        var forward = aircraft.transform.forward * SeatSpacing;
        canopyHinge.position += forward;
        var ladder = aircraft.transform.Find("ladder");
        if (!ladder) throw new MissingReferenceException("FS-20 native ground support ladder");
        // ShowGroundEquipment snaps this prop to the actual runway/deck.
        ladder.position += forward;

        var front = aircraft.GetComponentsInChildren<Pilot>(true).Single();
        var rear = Object.Instantiate(front.gameObject, front.transform.parent, false).GetComponent<Pilot>();
        rear.name = "pilot_rear";
        rear.AssignPilotNumber(new PilotIndex(1));
        front.AssignPilotNumber(new PilotIndex(0));
        if (!aircraft.cockpitViewPoint) throw new MissingReferenceException("Missing FS-20 cockpit camera");
        if (!aircraft.cockpitViewPoint.IsChildOf(front.transform)) aircraft.cockpitViewPoint.position += forward;
        front.transform.position += forward;
        aircraft.pilots = new[] { front, rear };
    }

    internal static void FitCanopyCollider(Transform root)
    {
        var frame = root.Find("liftFan/cockpit/canopyHinge/canopyFrame");
        var canopy = frame.GetComponent<Canopy>();
        var hull = AccessTools.Field(typeof(Canopy),"ejectionCollider").GetValue(canopy) as MeshCollider;
        var glass = frame.Find("canopy").GetComponent<MeshFilter>();
        if (!hull || hull.transform != frame || !glass || !glass.sharedMesh)
            throw new MissingReferenceException("FS-20E canopy collision shell");
        // Both stock meshes share the frame's coordinate system. Keep the
        // native collider and its ejection binding, and fit the longer shell.
        if (glass.transform.localPosition.sqrMagnitude > .000001f ||
            Quaternion.Angle(glass.transform.localRotation,Quaternion.identity) > .01f ||
            (glass.transform.localScale-Vector3.one).sqrMagnitude > .000001f)
            throw new InvalidOperationException("Unexpected FS-20E glass-to-frame transform");
        hull.sharedMesh = glass.sharedMesh;
    }

    internal static void FitCockpitControls(Aircraft aircraft)
    {
        var cockpit=aircraft.GetComponentsInChildren<Cockpit>(true).Single();
        var forward=aircraft.transform.forward*SeatSpacing;
        // The E's control meshes were translated to the forward station in the
        // visual payload. Their native animation pivots still belonged to the
        // donor's rearward station. Move the pivots, then rebase the meshes so
        // their neutral world positions and UVs remain exactly as authored.
        foreach(string field in new[]{"joysticks","throttles"})
        {
            var controls=(Array)AccessTools.Field(typeof(Cockpit),field).GetValue(cockpit);
            if(controls.Length!=1)throw new InvalidOperationException("FS-20E native front controls: "+field);
            foreach(var control in controls)
            {
                var type=control.GetType();
                if(field=="throttles" && (bool)AccessTools.Field(type,"motion").GetValue(control))
                    throw new InvalidOperationException("FS-20E throttle expects the native rotation-only track");
                var pivot=(Transform)AccessTools.Field(type,"transform").GetValue(control);
                var meshes=pivot.GetComponentsInChildren<MeshFilter>(true).Where(f=>f.sharedMesh).ToArray();
                if(meshes.Length==0)throw new MissingReferenceException("FS-20E control mesh: "+pivot.name);
                pivot.position+=forward;
                foreach(var filter in meshes)
                {
                    var mesh=Object.Instantiate(filter.sharedMesh);
                    mesh.name=filter.sharedMesh.name+" / E station pivot";
                    var offset=filter.transform.InverseTransformVector(forward);
                    mesh.vertices=mesh.vertices.Select(v=>v-offset).ToArray();
                    mesh.RecalculateBounds();
                    filter.sharedMesh=mesh;
                }
            }
        }
    }

    static void ConfigureWheels(Transform root)
    {
        var gears = root.GetComponentsInChildren<LandingGear>(true);
        if (gears.Length != 3) throw new InvalidOperationException("Expected three native landing gears.");
        foreach (var gear in gears)
        {
            var type = typeof(LandingGear);
            var hinge = (Transform)AccessTools.Field(type, "gearHinge").GetValue(gear);
            var origin = (Transform)AccessTools.Field(type, "castPoint").GetValue(gear);
            var travel = (float)AccessTools.Field(type, "suspensionTravel").GetValue(gear);
            // LandingGear.Awake uses bumpStop for the front unit. The serialized
            // template is still inactive and has not resolved that reference.
            if (!origin) origin = ((GameObject)AccessTools.Field(type, "bumpStop").GetValue(gear))?.transform;
            if (!origin || !hinge || !origin.IsChildOf(hinge))
                throw new InvalidOperationException("Unresolved landing gear cast or hinge: " + gear.name);
            bool nose = hinge.name.EndsWith("_F", StringComparison.Ordinal);
            int side = hinge.name.EndsWith("_L", StringComparison.Ordinal) ? -1 : 1;
            var contact = new Vector3(nose ? 0 : side * 1.8835f, -2.372f, nose ? 4.4335f : -1.898f);
            // Native ground forces cast along the strut over its suspension
            // travel. Place that endpoint at the bottom of the authored tire.
            var endpoint = origin.position - origin.up * travel;
            hinge.position += root.TransformPoint(contact) - endpoint;
            AccessTools.Field(type, "wheelRadius").SetValue(gear, nose ? .2545f : .338f);
            // The combined bay can carry several tonnes above the donor's gross mass.
            // Scale the matched spring/damper pair while retaining travel and break logic.
            const float loadScale = 1.5f;
            ScaleNativeFloat(gear, "springRate", loadScale);
            ScaleNativeFloat(gear, "dampingRate", loadScale);
        }
    }
}
