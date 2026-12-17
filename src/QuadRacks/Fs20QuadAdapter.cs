using NativeMount = global::NuclearOption.SavedMission.Loadout.Mount;
using System;
using System.Collections.Generic;
using UnityEngine.Rendering;
using HarmonyLib;
using UnityEngine;

namespace Japensou.NuclearOption.VortexConventional
{
    internal static class Fs20QuadAdapter
    {
        private const float Lift = .170f;
        private const float Seating = .003f;
        private const string AdapterName = "FS-20 quad pylon flange";

        // Outline measured in FS-20E inner hardpoint space, in metres.
        private static readonly Vector2[] Crown =
        {
            new Vector2(-.043f, -.779f), new Vector2(-.083f, -.675f),
            new Vector2(-.093f, -.340f), new Vector2(-.088f,  .272f),
            new Vector2(-.064f,  .452f), new Vector2(-.033f,  .552f),
            new Vector2( .033f,  .552f), new Vector2( .064f,  .452f),
            new Vector2( .088f,  .272f), new Vector2( .093f, -.340f),
            new Vector2( .083f, -.675f), new Vector2( .043f, -.779f)
        };
        private static readonly Dictionary<(Mesh mesh, Matrix4x4 toSocket, float offset, float drop), Mesh> Flanges = new();

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Hardpoint), nameof(Hardpoint.SpawnMount)),
                postfix: new HarmonyMethod(typeof(Fs20QuadAdapter), nameof(AfterSpawn)));
        }

        private static void AfterSpawn(Hardpoint __instance, Aircraft __0, NativeMount __1, GameObject __result)
        {
            if (!__result || !__0 || !__1.WeaponMount ||
                !Fs20QuadRack.Owns(__1.WeaponMount) || !__instance.Pylon || __result.transform.Find(AdapterName))
                return;

            var rack = __result.transform;
            var oldBody = rack.Find("Central adapter")?.GetComponent<MeshRenderer>();
            if (!oldBody || !oldBody.sharedMaterial)
                return;

            var pylon = __instance.Pylon.GetComponent<MeshFilter>();
            if (!pylon || !pylon.sharedMesh)
                return;

            var toSocket = __instance.transform.worldToLocalMatrix * pylon.transform.localToWorldMatrix;
            var cacheMatrix = toSocket;
            for (int i = 0; i < 16; i++)
                cacheMatrix[i] = Mathf.Round(cacheMatrix[i] * 100000f) * .00001f;
            float offset = 0, drop = 0;
            if (__0.definition.jsonKey == "JP_FS20_T")
            {
                // Measured in the T's inner socket frame on Cold Front. Clear both
                // the swinging tyre and the neighbouring loaded middle station.
                // Only the two wider combinations need the extra vertical reach.
                (offset, drop) = __1.WeaponMount.jsonKey switch
                {
                    Fs20QuadRack.Prefix + "JP_AAM98i" => (.380f, .705f),
                    Fs20QuadRack.Prefix + "AAM2" => (.390f, .655f),
                    Fs20QuadRack.Prefix + "AAM1" => (.270f, .325f),
                    Fs20QuadRack.Prefix + "AAM4" => (.340f, .325f),
                    _ => (.150f, .325f)
                };
                offset *= Mathf.Sign(__0.transform.InverseTransformPoint(__instance.transform.position).x);
            }
            var key = (pylon.sharedMesh, cacheMatrix, offset, drop);
            if (!Flanges.TryGetValue(key, out var flange))
            {
                try
                {
                    var crown = MeasureCrown(pylon.sharedMesh, toSocket);
                    if (crown == null)
                        return;
                    Flanges[key] = flange = BuildFlange(crown, offset, drop);
                }
                catch (InvalidOperationException)
                {
                    return;
                }
            }
            var adapter = new GameObject(AdapterName) { layer = oldBody.gameObject.layer };
            adapter.transform.SetParent(rack, false);
            adapter.AddComponent<MeshFilter>().sharedMesh = flange;
            adapter.AddComponent<MeshRenderer>().sharedMaterial = oldBody.sharedMaterial;
            oldBody.enabled = false;
            rack.position += __instance.transform.TransformVector(new Vector3(offset, Lift - drop, 0));
        }

        // Hardpoint.SpawnMount registers each weapon before its postfix fits the flange.
        // Fit the rails here, before MountedMissile caches localPosition for rearming.
        internal static bool FitCinderRail(MountedMissile round, Aircraft aircraft, Hardpoint point, WeaponMount mount)
        {
            if (!mount || mount.jsonKey != Fs20QuadRack.Prefix + "JP_AAM98i" ||
                !aircraft || !aircraft.definition || aircraft.definition.jsonKey != "JP_FS20_T" ||
                point == null || !point.GetSpawnedPrefab() || !Fs20QuadRack.Owns(mount))
                return false;

            var rack = point.GetSpawnedPrefab().transform;
            var body = round.transform;
            var rail = body.parent;
            if (!rail || !rail.parent || rail.parent.parent != rack)
                return false;
            if (rack.Find(AdapterName))
                return true; // Already fitted on this live mount.

            // Match the upper fins' diagonal orientation. Widen the lower row so
            // neighbouring fins clear each other without lowering the crossbeam.
            var lateral = rack.TransformVector(Vector3.right) * Mathf.Sign(rack.InverseTransformPoint(body.position).x);
            if (rail.parent.name == "Outboard lateral rail pair")
            {
                rail.position += lateral * .065f;
                body.Rotate(Vector3.forward, 45f, Space.Self);
            }

            // Seat the native rail against the narrower cylindrical body.
            var center = body.position;
            rail.position += lateral * .005f;
            body.position = center;
            return true;
        }

        private static float[] MeasureCrown(Mesh mesh, Matrix4x4 toSocket)
        {
            if (mesh.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32 ||
                mesh.GetVertexAttributeDimension(VertexAttribute.Position) != 3)
                return null;
            int stream = mesh.GetVertexAttributeStream(VertexAttribute.Position);
            int offset = mesh.GetVertexAttributeOffset(VertexAttribute.Position);
            int stride = mesh.GetVertexBufferStride(stream);
            var data = Fs20QuadRack.NativeMesh.ReadBuffer(mesh.GetVertexBuffer(stream));
            var indices = Fs20QuadRack.NativeMesh.ReadBuffer(mesh.GetIndexBuffer());
            int indexSize = mesh.indexFormat == IndexFormat.UInt16 ? 2 : 4;
            int Index(int i) => indexSize == 2 ? BitConverter.ToUInt16(indices, i * 2) : BitConverter.ToInt32(indices, i * 4);
            var vertices = new Vector3[mesh.vertexCount];
            for (int i = 0; i < vertices.Length; i++)
            {
                int address = i * stride + offset;
                vertices[i] = toSocket.MultiplyPoint3x4(new Vector3(BitConverter.ToSingle(data, address),
                    BitConverter.ToSingle(data, address + 4), BitConverter.ToSingle(data, address + 8)));
            }

            // Project the crown onto the lowest face at each of its corners.
            var heights = new float[Crown.Length];
            for (int corner = 0; corner < Crown.Length; corner++)
            {
                var probe = Crown[corner];
                float y = float.PositiveInfinity;
                for (int surface = 0; surface < mesh.subMeshCount; surface++)
                {
                    var sub = mesh.GetSubMesh(surface);
                    if (sub.topology != MeshTopology.Triangles)
                        continue;
                    for (int index = sub.indexStart; index < sub.indexStart + sub.indexCount; index += 3)
                    {
                        var a = vertices[sub.baseVertex + Index(index)];
                        var b = vertices[sub.baseVertex + Index(index + 1)];
                        var c = vertices[sub.baseVertex + Index(index + 2)];
                        var ab = b - a;
                        var ac = c - a;
                        float denominator = ab.x * ac.z - ab.z * ac.x;
                        if (Mathf.Abs(denominator) < .0000001f)
                            continue;
                        float x = probe.x - a.x, z = probe.y - a.z;
                        float u = (x * ac.z - z * ac.x) / denominator;
                        float v = (ab.x * z - ab.z * x) / denominator;
                        if (u >= -.0001f && v >= -.0001f && u + v <= 1.0001f)
                            y = Mathf.Min(y, a.y + u * ab.y + v * ac.y);
                    }
                }
                if (y < -.020f || y > .024f)
                    return null;
                heights[corner] = y;
            }

            return heights;
        }

        private static Mesh BuildFlange(float[] pylonUnderside, float offset, float drop)
        {
            int count = Crown.Length;
            var vertices = new List<Vector3>(count * 6);
            var uv = new List<Vector2>(count * 6);
            var triangles = new List<int>(140 * 3);

            void Ring(float height, float width, float aft, float forward, bool seat = false)
            {
                float blend = 1 - Mathf.SmoothStep(0, 1, -height / .30f);
                for (int i = 0; i < count; i++)
                {
                    var point = Crown[i];
                    float x = point.x * width;
                    float y = (seat ? pylonUnderside[i] + Seating : height) - Lift + drop * blend;
                    float z = Mathf.Lerp(aft, forward, (point.y + .779f) / 1.331f);
                    vertices.Add(new Vector3(x - offset * blend, y, z));
                    // Unmarked grey metal in the native Missiles1 atlas.
                    uv.Add(new Vector2(.157f + (z + .75f) * .109f + x * .11f,
                        .927f + (y + .79f) * .043f));
                }
            }

            Ring(0, 1f, -.779f, .552f, seat: true);
            Ring(-.055f, 1.02f, -.722f, .503f);
            Ring(-.185f, 1.13f, -.544f, .340f);
            Ring(-.276f, .92f, -.455f, .219f);
            Ring(-.459f, .86f, -.407f, .179f);
            Ring(-.613f, .91f, -.371f, .157f);

            for (int level = 0; level < 5; level++)
            {
                for (int i = 0; i < count; i++)
                {
                    int a = level * count + i;
                    int b = level * count + (i + 1) % count;
                    triangles.AddRange(new[] { a, b + count, b, a, a + count, b + count });
                }
            }

            int bottom = 5 * count;
            for (int i = 1; i < count - 1; i++)
            {
                triangles.AddRange(new[] { 0, i, i + 1, bottom, bottom + i + 1, bottom + i });
            }

            var mesh = new Mesh { name = AdapterName };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
