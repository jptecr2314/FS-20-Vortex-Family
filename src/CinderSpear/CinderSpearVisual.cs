using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Japensou.NuclearOption.Aam98i
{
    internal static class CinderSpearVisual
    {
        private const string Model = "assets/aam98ivisual/aam98ioptica.prefab";
        private const string Decal = "assets/aam98ivisual/aam98i-decal.png";
        private const string Name = "AAM-98i";

        internal static void Apply(GameObject missile)
        {
            // Blueprinter may already have loaded the identical legacy visual.
            var bundle = AssetBundle.GetAllLoadedAssetBundles().FirstOrDefault(visual =>
                visual.Contains(Model) && visual.Contains(Decal));
            bool ownsBundle = !bundle;
            if (ownsBundle)
            {
                using var stream = typeof(CinderSpearVisual).Assembly.GetManifestResourceStream("Aam98iVisual.bundle");
                if (stream == null)
                    throw new InvalidDataException("Missing embedded CinderSpear visual.");
                using var bytes = new MemoryStream();
                stream.CopyTo(bytes);
                bundle = AssetBundle.LoadFromMemory(bytes.ToArray());
            }
            if (!bundle)
                throw new InvalidDataException("Cannot load the CinderSpear visual bundle.");

            try { Apply(missile, bundle); }
            finally { if (ownsBundle) bundle.Unload(false); }
        }

        private static void Apply(GameObject missile, AssetBundle bundle)
        {
            var opticAsset = bundle.LoadAsset<GameObject>(Model);
            var decal = bundle.LoadAsset<Texture2D>(Decal);
            if (!opticAsset || !decal)
                throw new InvalidDataException("The CinderSpear bundle is missing its optic or decal.");
            var body = missile.GetComponent<MeshRenderer>();
            var resolved = body.sharedMaterial;
            if (!resolved || resolved.name != "Weapons5")
                throw new InvalidOperationException("The NL-98 no longer uses the Weapons5 material.");

            const string colorProperty = "_BaseColor";
            var source = resolved.GetTexture(colorProperty) as Texture2D;
            if (!source || source.width != 512 || source.height != 512)
                throw new InvalidOperationException("The current NL-98 texture atlas does not match the CinderSpear decal layout.");

            var bodyMaterial = new Material(resolved) { name = Name + " | local NL-98 paint" };
            bodyMaterial.SetTexture(colorProperty, Paint(source, decal));
            body.sharedMaterial = bodyMaterial;

            var filter = missile.GetComponent<MeshFilter>();
            filter.sharedMesh = ShapeNose(filter.sharedMesh);
            var optic = Object.Instantiate(opticAsset, missile.transform, false);
            optic.name = Name + " optic";
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader)
                throw new InvalidOperationException("The game's URP Lit shader is missing.");
            optic.GetComponent<MeshRenderer>().sharedMaterials = new[]
            {
                Finish(shader, Name + " graphite", new Color(.026f,.036f,.044f), .62f, .70f),
                Finish(shader, Name + " rim", new Color(.14f,.19f,.21f), .78f, .73f),
                Finish(shader, Name + " optical window", new Color(.142f,.061f,.024f), .14f, .82f)
            };
        }

        private static Material Finish(Shader shader, string name, Color color, float metallic, float smoothness)
        {
            var material = new Material(shader) { name = name };
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Smoothness", smoothness);
            return material;
        }

        private static Texture2D Paint(Texture2D source, Texture2D decal)
        {
            const int size = 2048;
            var previous = RenderTexture.active;
            var previousSrgb = GL.sRGBWrite;
            var target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
            var result = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = Name + " locally composed" };
            try
            {
                GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear;
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                result.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
            }
            catch
            {
                Object.Destroy(result);
                throw;
            }
            finally
            {
                GL.sRGBWrite = previousSrgb;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }

            const int left = 20 * 4, bottom = (512 - 394) * 4, width = 14 * 4, height = 42 * 4;
            var area = result.GetPixels(left, bottom, width, height);
            var clean = result.GetPixels(4 * 4, bottom, width, height);
            var ink = decal.GetPixels();
            int inkX = 27 * 4 - decal.width / 2 - left;
            int inkY = (512 - 372) * 4 - decal.height / 2 - bottom;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int offset = x + y * width;
                float edge = Mathf.Min(Mathf.Min(x, width - 1 - x), Mathf.Min(y, height - 1 - y));
                var pixel = Color.Lerp(area[offset], clean[offset], Mathf.SmoothStep(0, 1, edge / 9f));
                int dx = x - inkX, dy = y - inkY;
                if (dx >= 0 && dx < decal.width && dy >= 0 && dy < decal.height)
                {
                    var mark = ink[dx + dy * decal.width];
                    pixel = Color.Lerp(pixel, mark, mark.a);
                }
                area[offset] = pixel;
            }
            result.SetPixels(left, bottom, width, height, area);
            result.Apply(true, true);
            return result;
        }

        private static Mesh ShapeNose(Mesh source)
        {
            if (!SystemInfo.supportsAsyncGPUReadback || !source || source.subMeshCount != 1)
                throw new InvalidOperationException("Cannot read the graphics mesh for this NL-98.");
            var layout = source.GetVertexAttributes();
            int positionStream = source.GetVertexAttributeStream(VertexAttribute.Position);
            int positionOffset = source.GetVertexAttributeOffset(VertexAttribute.Position);
            int positionStride = source.GetVertexBufferStride(positionStream);
            if (source.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32 ||
                source.GetVertexAttributeDimension(VertexAttribute.Position) != 3)
                throw new InvalidOperationException("Unexpected NL-98 vertex format.");

            var mesh = new Mesh { name = Name + " body from installed NL-98" };
            mesh.SetVertexBufferParams(source.vertexCount, layout);
            float[] originalDepth = new float[source.vertexCount];
            for (int stream = 0; stream < source.vertexBufferCount; stream++)
            {
                byte[] bytes;
                using (var buffer = source.GetVertexBuffer(stream))
                    bytes = ReadBuffer(buffer);
                if (stream == positionStream)
                {
                    for (int v = 0; v < source.vertexCount; v++)
                    {
                        int offset = v * positionStride + positionOffset;
                        float depth = originalDepth[v] = BitConverter.ToSingle(bytes, offset + 8);
                        if (depth < 1.29f || depth > 1.824f)
                            continue;
                        float newDepth = Mathf.Lerp(1.292f, 1.8f, Mathf.InverseLerp(1.292f, 1.823f, depth));
                        float scale = Radius(newDepth, 1.316f, .1115f, 1.515f, .100f, 1.708f, .081f, 1.8f, .071f)
                            / Radius(depth, 1.292f, .1115f, 1.485f, .0951f, 1.598f, .076f, 1.823f, .0377f);
                        WriteFloat(bytes, offset, BitConverter.ToSingle(bytes, offset) * scale);
                        WriteFloat(bytes, offset + 4, BitConverter.ToSingle(bytes, offset + 4) * scale);
                        WriteFloat(bytes, offset + 8, newDepth);
                    }
                }
                mesh.SetVertexBufferData(bytes, 0, 0, bytes.Length, stream,
                    MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            }
            byte[] indexData;
            using (var buffer = source.GetIndexBuffer())
                indexData = ReadBuffer(buffer);
            bool wide = source.indexFormat == IndexFormat.UInt32;
            int stride = wide ? 4 : 2;
            var indices = new List<int>(source.GetSubMesh(0).indexCount);
            var sub = source.GetSubMesh(0);
            int Index(int i) => (wide ? BitConverter.ToInt32(indexData, i * stride)
                : BitConverter.ToUInt16(indexData, i * stride)) + sub.baseVertex;
            for (int i = sub.indexStart; i < sub.indexStart + sub.indexCount; i += 3)
            {
                int a = Index(i), b = Index(i + 1), c = Index(i + 2);
                if (originalDepth[a] > 1.824f || originalDepth[b] > 1.824f || originalDepth[c] > 1.824f)
                    continue;
                indices.Add(a);
                indices.Add(b);
                indices.Add(c);
            }
            if (indices.Count == sub.indexCount || indices.Count == 0)
                throw new InvalidOperationException("The NL-98 nose geometry no longer matches the visual kit.");
            mesh.SetTriangles(indices, 0, false);
            mesh.bounds = source.bounds;
            return mesh;
        }

        private static float Radius(float z, float a, float ra, float b, float rb, float c, float rc, float d, float rd)
        {
            if (z <= b) return Mathf.Lerp(ra, rb, Mathf.InverseLerp(a, b, z));
            if (z <= c) return Mathf.Lerp(rb, rc, Mathf.InverseLerp(b, c, z));
            return Mathf.Lerp(rc, rd, Mathf.InverseLerp(c, d, z));
        }

        private static void WriteFloat(byte[] buffer, int offset, float value) =>
            Buffer.BlockCopy(BitConverter.GetBytes(value), 0, buffer, offset, 4);

        private static byte[] ReadBuffer(GraphicsBuffer buffer)
        {
            var read = AsyncGPUReadback.Request(buffer);
            read.WaitForCompletion();
            if (read.hasError)
                throw new InvalidOperationException("Unity could not read the native NL-98 graphics buffer.");
            return read.GetData<byte>().ToArray();
        }
    }
}
