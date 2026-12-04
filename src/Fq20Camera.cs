using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Japensou.NuclearOption.VortexConventional
{
    internal static class Fq20Camera
    {
        internal static void Install(Aircraft aircraft, Transform seat)
        {
            var cockpit = aircraft.transform.Find("liftFan/cockpit");
            if (!cockpit || !seat.IsChildOf(cockpit) || !cockpit.TryGetComponent<UnitPart>(out var owner))
                throw new InvalidOperationException("FQ-20A needs the original seat attached to the cockpit part.");

            var seatRenderer = seat.GetComponent<Renderer>();
            if (!seatRenderer) throw new InvalidOperationException("FQ-20A seat renderer is missing.");
            var groups = aircraft.GetComponentsInChildren<LODGroup>(true);
            var reference = seatRenderer;
            var detail = groups.FirstOrDefault(group => group.GetLODs().Any(lod => lod.renderers.Contains(reference)));
            if (!detail)
            {
                reference = cockpit.GetComponent<Renderer>();
                if (reference) detail = groups.FirstOrDefault(group => group.GetLODs().Any(lod => lod.renderers.Contains(reference)));
            }
            if (!detail) throw new InvalidOperationException("FQ-20A cockpit detail LOD is missing.");

            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("FQ-20A camera shader is unavailable.");
            var graphite = Finish(shader, "FQ-20A camera graphite", new Color(.078f, .087f, .100f), .35f, .40f);
            var alloy = Finish(shader, "FQ-20A camera anodized alloy", new Color(.23f, .24f, .25f), .59f, .44f);
            var mountMetal = Finish(shader, "FQ-20A seat bracket satin alloy", new Color(.118f, .132f, .145f), .56f, .35f);
            var rubber = Finish(shader, "FQ-20A seat isolator", new Color(.033f, .031f, .029f), .02f, .22f);
            var bezel = Finish(shader, "FQ-20A optical bezel", new Color(.125f, .138f, .151f), .64f, .49f);
            var optic = Finish(shader, "FQ-20A camera coated optic", new Color(.041f, .094f, .108f), .26f, .92f);

            // The original headrest face is inclined twelve degrees at this position.
            var mount = Child(seat, "FQ-20A seat camera", Vector3.zero);
            mount.SetPositionAndRotation(aircraft.transform.TransformPoint(new Vector3(0f, .766f, 4.142f)), aircraft.transform.rotation);
            var plate = Child(mount, "Headrest saddle", Vector3.zero);
            plate.localRotation = Quaternion.Euler(-12f, 0f, 0f);
            var yaw = Child(mount, "Camera yaw", new Vector3(0f, -.033f, .108f));
            var pitch = Child(yaw, "Camera pitch", new Vector3(0f, .088f, 0f));
            var vertical = Quaternion.Euler(-90f, 0f, 0f);
            var lateral = Quaternion.Euler(0f, 90f, 0f);
            var renderers = new List<Renderer>(21)
            {
                Housing(plate, "Seat contact pad", Vector3.zero, rubber, false,
                    (-.003f, .078f, .058f), (.004f, .078f, .058f)),
                Housing(plate, "Saddle face", Vector3.zero, mountMetal, true,
                    (.004f, .076f, .056f), (.010f, .076f, .056f), (.013f, .073f, .053f)),
                Housing(mount, "Bearing shoe", new Vector3(0f, -.041f, 0f), mountMetal, true,
                    (.011f, .048f, .022f), (.028f, .052f, .012f), (.065f, .043f, .012f),
                    (.108f, .037f, .011f), (.126f, .034f, .010f), (.140f, .027f, .0085f)),
                // Hide the spindle beneath the bridge that joins the two tilt arms.
                TurnedMesh(mount, "Pan spindle", new Vector3(0f, -.036f, .108f), vertical, graphite, 16, 1f,
                    (.002f, .021f), (.006f, .021f), (.008f, .017f), (.016f, .017f)),
                Housing(yaw, "Pan bridge", new Vector3(0f, .014f, 0f), graphite, true,
                    (-.020f, .060f, .0055f), (-.016f, .070f, .0085f), (.012f, .070f, .0085f), (.018f, .061f, .0055f)),
                Housing(pitch, "Rear cover", Vector3.zero, bezel, true,
                    (-.044f, .036f, .026f), (-.041f, .040f, .029f), (-.038f, .040f, .029f), (-.036f, .039f, .028f)),
                Housing(pitch, "Optical housing", Vector3.zero, graphite, true,
                    (-.038f, .039f, .029f), (-.033f, .046f, .033f), (-.026f, .049f, .036f),
                    (.026f, .049f, .036f), (.036f, .046f, .033f), (.041f, .040f, .030f)),
                TurnedMesh(pitch, "Lens retaining ring", Vector3.zero, Quaternion.identity, bezel, 24, 1f, true,
                    (.038f, .0275f), (.042f, .0312f), (.049f, .0312f), (.053f, .0285f),
                    (.053f, .024f), (.050f, .022f), (.042f, .0218f), (.038f, .022f)),
                TurnedMesh(pitch, "Coated lens", Vector3.zero, Quaternion.identity, optic, 24, 1f,
                    (.044f, .023f), (.047f, .023f), (.0488f, .021f), (.0496f, .013f), (.050f, .004f))
            };
            foreach (int side in new[] { -1, 1 })
            {
                foreach (float height in new[] { -.016f, .016f })
                    renderers.Add(TurnedMesh(pitch, "Optical face fastener", new Vector3(side * .034f, height, 0f), Quaternion.identity,
                        bezel, 6, 1f, (.0405f, .0021f), (.0426f, .0021f), (.043f, .0014f), (.0423f, .0008f)));
                foreach (float height in new[] { -.032f, .032f })
                    renderers.Add(TurnedMesh(plate, "Saddle fastener", new Vector3(side * .056f, height, 0f), Quaternion.identity,
                        alloy, 6, 1f, (.0115f, .0047f), (.0131f, .0047f), (.0145f, .0039f), (.0145f, .00255f), (.0135f, .0022f)));
                renderers.Add(TurnedMesh(yaw, "Tilt cradle arm", new Vector3(side * .051f, 0f, 0f), vertical, graphite, 8, .79f,
                    (.020f, .023f), (.038f, .023f), (.082f, .013f), (.098f, .010f)));
                renderers.Add(TurnedMesh(yaw, "Tilt pivot cap", new Vector3(side * .057f, .088f, 0f), lateral, alloy, 12, 1f,
                    (-.008f, .016f), (-.004f, .020f), (.004f, .020f), (.008f, .016f)));
            }

            var lods = detail.GetLODs();
            for (int i = 0; i < lods.Length; i++)
                if (lods[i].renderers.Contains(reference)) lods[i].renderers = lods[i].renderers.Concat(renderers).ToArray();
            detail.SetLODs(lods);
            detail.RecalculateBounds();

            mount.gameObject.AddComponent<Fq20CameraGimbal>().Bind(aircraft, owner, yaw, pitch);
        }

        private static Material Finish(Shader shader, string name, Color color, float metallic, float smoothness)
        {
            var material = new Material(shader) { name = name };
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Smoothness", smoothness);
            return material;
        }

        private static Transform Child(Transform parent, string name, Vector3 offset)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            child.localPosition = offset;
            child.gameObject.layer = parent.gameObject.layer;
            return child;
        }

        private static Renderer TurnedMesh(Transform parent, string name, Vector3 offset, Quaternion rotation,
            Material material, int sides, float widthScale, params (float depth, float radius)[] profile)
            => TurnedMesh(parent, name, offset, rotation, material, sides, widthScale, false, profile);

        private static Renderer TurnedMesh(Transform parent, string name, Vector3 offset, Quaternion rotation,
            Material material, int sides, float widthScale, bool closedSection, params (float depth, float radius)[] profile)
        {
            var rings = profile.Select(ring => Enumerable.Range(0, sides).Select(i =>
            {
                float angle = (i + .5f) * Mathf.PI * 2f / sides;
                return new Vector3(Mathf.Cos(angle) * ring.radius * widthScale, Mathf.Sin(angle) * ring.radius, ring.depth);
            }).ToArray()).ToArray();
            return Loft(parent, name, offset, rotation, material, rings, closedSection: closedSection);
        }

        private static Renderer Housing(Transform parent, string name, Vector3 offset, Material material, bool faceted,
            params (float depth, float halfWidth, float halfHeight)[] profile)
        {
            Vector2[] corners = { new Vector2(1f,.68f), new Vector2(.68f,1f), new Vector2(-.68f,1f), new Vector2(-1f,.68f),
                new Vector2(-1f,-.68f), new Vector2(-.68f,-1f), new Vector2(.68f,-1f), new Vector2(1f,-.68f) };
            var rings = profile.Select(ring => corners.Select(corner =>
                new Vector3(corner.x * ring.halfWidth, corner.y * ring.halfHeight, ring.depth)).ToArray()).ToArray();
            return Loft(parent, name, offset, Quaternion.identity, material, rings, faceted);
        }

        private static Renderer Loft(Transform parent, string name, Vector3 offset, Quaternion rotation, Material material, Vector3[][] rings,
            bool faceted = false, bool closedSection = false)
        {
            var piece = Child(parent, name, offset);
            piece.localRotation = rotation;
            int sides = rings[0].Length;
            var profile = rings.SelectMany(ring => ring);
            var vertices = closedSection ? profile.ToArray() : profile.Concat(new[]
                { Vector3.forward * rings[0][0].z, Vector3.forward * rings[rings.Length - 1][0].z }).ToArray();
            var indices = new List<int>(rings.Length * sides * 6);
            for (int ring = 0; ring < rings.Length; ring++)
            {
                int after = ((ring + 1) % rings.Length) * sides;
                for (int i = 0; i < sides; i++)
                {
                    int here = ring * sides + i;
                    int next = ring * sides + (i + 1) % sides;
                    if (!closedSection && ring == 0) { indices.Add(vertices.Length - 2); indices.Add(next); indices.Add(here); }
                    if (!closedSection && ring == rings.Length - 1) { indices.Add(vertices.Length - 1); indices.Add(here); indices.Add(next); }
                    else
                    {
                        int above = after + i;
                        int aboveNext = after + (i + 1) % sides;
                        indices.Add(here); indices.Add(next); indices.Add(above);
                        indices.Add(next); indices.Add(aboveNext); indices.Add(above);
                    }
                }
            }
            var triangles = indices.ToArray();
            if (faceted)
            {
                vertices = triangles.Select(index => vertices[index]).ToArray();
                triangles = Enumerable.Range(0, vertices.Length).ToArray();
            }
            var mesh = new Mesh { name = "FQ-20A " + name, vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            piece.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = piece.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }
    }

    public sealed class Fq20CameraGimbal : MonoBehaviour
    {
        [SerializeField] private Aircraft aircraft;
        [SerializeField] private UnitPart owner;
        [SerializeField] private Transform yaw, pitch;
        private float yawTarget, pitchTarget;

        internal void Bind(Aircraft plane, UnitPart cockpit, Transform yawPivot, Transform pitchPivot)
        {
            aircraft = plane;
            owner = cockpit;
            yaw = yawPivot;
            pitch = pitchPivot;
        }

        internal void SetAim(float azimuth, float elevation)
        {
            if (!float.IsFinite(azimuth) || !float.IsFinite(elevation)) return;
            yawTarget = Mathf.Clamp(azimuth, -80f, 80f);
            pitchTarget = Mathf.Clamp(elevation, -45f, 50f);
        }

        private void LateUpdate()
        {
            if (!aircraft || !owner || owner.IsDetached()) return;
            if (GameManager.GetLocalAircraft(out var local) && local == aircraft && Camera.main is Camera view && view)
            {
                var forward = transform.InverseTransformDirection(view.transform.forward);
                SetAim(Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg,
                    -Mathf.Atan2(forward.y, new Vector2(forward.x, forward.z).magnitude) * Mathf.Rad2Deg);
            }
            yaw.localRotation = Quaternion.RotateTowards(yaw.localRotation, Quaternion.Euler(0f, yawTarget, 0f), 90f * Time.deltaTime);
            pitch.localRotation = Quaternion.RotateTowards(pitch.localRotation, Quaternion.Euler(pitchTarget, 0f, 0f), 60f * Time.deltaTime);
        }
    }
}
