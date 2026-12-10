using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Japensou.NuclearOption.VortexConventional
{
    internal static class Fs20QuadRail
    {
        internal static void ExtendNativeAdapter(GameObject rack)
        {
            var upper = rack.transform.Find("doubleAdapter");
            if (!upper || !upper.TryGetComponent<MeshFilter>(out var mesh) ||
                !upper.TryGetComponent<MeshRenderer>(out var renderer) || !mesh.sharedMesh ||
                upper.GetComponentsInChildren<MountedMissile>(true).Length != 2)
                throw new InvalidOperationException("The game's AAM4_double adapter has a different layout.");

            var lower = Object.Instantiate(upper.gameObject, upper.parent, false).transform;
            lower.name = "Outboard lateral rail pair";
            renderer.enabled = false;
            lower.GetComponent<MeshRenderer>().enabled = false;
            var frame = rack.transform;
            PlaceSideRails(frame, upper, .38f, -.32f, .16f);
            PlaceSideRails(frame, lower, .88f, -.54f, .04f);

            NativeSurface("Central adapter", frame, mesh, renderer, new Vector3(0f, -.24f, -.04f),
                new Vector3(.22f, .53f, 1.04f));
            NativeSurface("Inboard rail support", frame, mesh, renderer, new Vector3(0f, -.32f, -.04f),
                new Vector3(.44f, .13f, .93f));
            NativeSurface("Outboard rail support", frame, mesh, renderer, new Vector3(0f, -.54f, -.16f),
                new Vector3(1.42f, .15f, 1.05f));
        }

        private static void PlaceSideRails(Transform frame, Transform adapter, float lateral, float height, float depth)
        {
            foreach (var missile in adapter.GetComponentsInChildren<MountedMissile>(true))
            {
                var round = missile.transform;
                var rail = round.parent;
                float side = Mathf.Sign(frame.InverseTransformPoint(round.position).x);
                Quaternion yawIndependentRoll = Quaternion.AngleAxis(90f * side, frame.forward);
                Vector3 roundOffset = round.position - rail.position;
                Quaternion roundRotation = round.rotation;
                Vector3 target = frame.TransformPoint(new Vector3(side * lateral, height, depth));
                rail.SetPositionAndRotation(target - yawIndependentRoll * roundOffset, yawIndependentRoll * rail.rotation);
                round.SetPositionAndRotation(target, roundRotation);
            }
        }

        private static void NativeSurface(string name, Transform parent, MeshFilter mesh, MeshRenderer renderer,
            Vector3 center, Vector3 dimensions)
        {
            var surface = new GameObject(name) { layer = renderer.gameObject.layer };
            surface.transform.SetParent(parent, false);
            var bounds = mesh.sharedMesh.bounds;
            var size = bounds.size;
            var scale = new Vector3(dimensions.x / size.x, dimensions.y / size.y, dimensions.z / size.z);
            surface.transform.localScale = scale;
            surface.transform.localPosition = center - Vector3.Scale(bounds.center, scale);
            surface.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
            surface.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
        }
    }
}
