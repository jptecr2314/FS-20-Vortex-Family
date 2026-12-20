using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Vortex.StrikeCrew
{
    // Reuse the authored deck and both existing render layers. All coordinates
    // are those of the pilot deck translated by the native seat spacing.
    internal static class Fs20WsoCockpitGeometry
    {
        internal const string Face = "FS-20E | rear display faces";
        internal const string CameraPrefix = "FS-20E cockpit camera ";
        internal static void Fit(Aircraft craft, MeshFilter front, Mesh glass)
        {
            var parts = craft.GetComponentsInChildren<MeshFilter>(true);
            var housing = Pair("FS-20E | rear panel and controls");
            var displays = Pair(Face);
            var delta = craft.pilots[1].transform.position - craft.pilots[0].transform.position;
            var materials = front.GetComponent<MeshRenderer>().sharedMaterials;
            foreach (var part in housing)
            {
                Align(part);
                part.sharedMesh = front.sharedMesh;
                part.GetComponent<MeshRenderer>().sharedMaterials = materials;
            }

            // Keep the actual curved glass and its UV seams. Split by atlas
            // aperture without adding the pilot-only camera overlay quads.
            var uv = glass.uv;
            var indices = glass.triangles;
            var faces = new[] {new List<int>(), new List<int>(), new List<int>()};
            for (int k = 0; k < indices.Length; k += 3)
            {
                int slot = Region(uv[indices[k]]);
                for (int j = k; j < k + 3; j++)
                {
                    if (Region(uv[indices[j]]) != slot)
                        throw new InvalidOperationException("FS-20 display crosses an aperture");
                    faces[slot].Add(indices[j]);
                }
            }
            glass.subMeshCount = faces.Length;
            for (int slot = 0; slot < faces.Length; slot++)
            {
                if (faces[slot].Count == 0) throw new InvalidOperationException("Missing FS-20 display");
                glass.SetTriangles(faces[slot], slot, false);
            }
            foreach (var part in displays)
            {
                Align(part);
                part.sharedMesh = glass;
                var renderer = part.GetComponent<MeshRenderer>();
                var off = renderer.sharedMaterial;
                renderer.sharedMaterials = new[] {off, off, off};
            }

            MeshFilter[] Pair(string name)
            {
                var pair = parts.Where(f => f.sharedMesh && f.sharedMesh.name == "FS-20E " + name).ToArray();
                if (pair.Length != 2) throw new InvalidOperationException("Missing cockpit layers for " + name);
                return pair;
            }
            void Align(MeshFilter part)
            {
                if (part.name.StartsWith(CameraPrefix, StringComparison.Ordinal)) return; // identity child
                part.transform.SetPositionAndRotation(front.transform.position + delta, front.transform.rotation);
                part.transform.localScale = front.transform.localScale;
            }
        }
        private static int Region(Vector2 uv) => uv.y > .5f ? 2 : uv.x < .5f ? 0 : 1;
    }
}
