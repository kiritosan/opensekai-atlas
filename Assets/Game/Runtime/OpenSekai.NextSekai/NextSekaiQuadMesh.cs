using System;
using Sekai;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenSekai.NextSekai.Live
{
    /// <summary>
    /// One mesh of quads in Sonolus screen units, drawn with the dynamic stage's perspective shader: each quad's
    /// corners (bl, tl, tr, br), its texture rectangle (left, bottom, right, top) and its RGBA colour, as
    /// <see cref="SonolusQuadBatch"/> and <see cref="SonolusParticles"/> lay them out. Allocates only when a frame has
    /// more quads than any frame before it.
    /// </summary>
    internal sealed class NextSekaiQuadMesh : IDisposable
    {
        private readonly Mesh _mesh;
        private readonly Material _material;
        private readonly GameObject _object;

        private Vector3[] _vertices = Array.Empty<Vector3>();
        private Vector4[] _uvBuffer;
        private Color32[] _colorBuffer;
        private int[] _triangles;

        public Texture Texture => _material.mainTexture;

        /// <param name="additive">Adds the quads' light to what is under them instead of covering it.</param>
        /// <param name="sortingOrder">
        /// Where the mesh draws among the others at the camera's distance: the meshes share a distance and the
        /// transparent queue, so without it their order is the engine's tie-break.
        /// </param>
        public NextSekaiQuadMesh(string name, Transform parent, Texture texture, bool additive, int capacity, int sortingOrder)
        {
            Resize(Math.Max(1, capacity));
            _mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            _mesh.MarkDynamic();
            _mesh.bounds = new Bounds(Vector3.zero, new Vector3(1000, 1000, 10));
            var shader = ResourceCatalog.NextSekaiQuadShader.Load();
            _material = new Material(shader != null ? shader : Shader.Find("Sprites/Default")) { mainTexture = texture };
            if (additive)
            {
                _material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                _material.SetFloat("_DstBlend", (float)BlendMode.One);
            }

            _object = new GameObject(name);
            _object.transform.SetParent(parent, false);
            _object.AddComponent<MeshFilter>().sharedMesh = _mesh;
            var meshRenderer = _object.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = _material;
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            meshRenderer.sortingOrder = sortingOrder;
        }

        public GameObject Object => _object;

        /// <summary>
        /// Writes <paramref name="count"/> quads into the mesh, in <paramref name="order"/> (indices into the arrays)
        /// or as they are when it is null.
        /// </summary>
        public void Upload(float[] corners, float[] rects, byte[] colors, int[] order, int count, bool[] flat = null,
            bool[] recolor = null)
        {
            if (_vertices.Length < count * 4) Resize(Math.Max(count, _vertices.Length / 2));
            for (int i = 0; i < count; i++)
            {
                int quad = order != null ? order[i] : i;
                int c = quad * 8;
                int r = quad * 4;
                int v = i * 4;
                float x0 = corners[c], y0 = corners[c + 1], x1 = corners[c + 2], y1 = corners[c + 3];
                float x2 = corners[c + 4], y2 = corners[c + 5], x3 = corners[c + 6], y3 = corners[c + 7];
                _vertices[v] = new Vector3(x0, y0, 0);
                _vertices[v + 1] = new Vector3(x1, y1, 0);
                _vertices[v + 2] = new Vector3(x2, y2, 0);
                _vertices[v + 3] = new Vector3(x3, y3, 0);
                float q0 = 1f, q1 = 1f, q2 = 1f, q3 = 1f;
                if (flat == null || !flat[quad]) SonolusQuadBatch.Weights(x0, y0, x1, y1, x2, y2, x3, y3, out q0, out q1, out q2, out q3);
                float mode = recolor != null && recolor[quad] ? 1f : 0f;
                float left = rects[r], bottom = rects[r + 1], right = rects[r + 2], top = rects[r + 3];
                _uvBuffer[v] = new Vector4(left * q0, bottom * q0, q0, mode);
                _uvBuffer[v + 1] = new Vector4(left * q1, top * q1, q1, mode);
                _uvBuffer[v + 2] = new Vector4(right * q2, top * q2, q2, mode);
                _uvBuffer[v + 3] = new Vector4(right * q3, bottom * q3, q3, mode);
                var color = new Color32(colors[r], colors[r + 1], colors[r + 2], colors[r + 3]);
                _colorBuffer[v] = color;
                _colorBuffer[v + 1] = color;
                _colorBuffer[v + 2] = color;
                _colorBuffer[v + 3] = color;
            }

            _mesh.Clear(true);
            if (count == 0) return;
            _mesh.SetVertices(_vertices, 0, count * 4);
            _mesh.SetUVs(0, _uvBuffer, 0, count * 4);
            _mesh.SetColors(_colorBuffer, 0, count * 4);
            _mesh.SetTriangles(_triangles, 0, count * 6, 0, false);
        }

        public void Dispose()
        {
            if (_object != null) UnityEngine.Object.Destroy(_object);
            if (_mesh != null) UnityEngine.Object.Destroy(_mesh);
            if (_material != null) UnityEngine.Object.Destroy(_material);
        }

        private void Resize(int quads)
        {
            _vertices = new Vector3[quads * 4];
            _uvBuffer = new Vector4[quads * 4];
            _colorBuffer = new Color32[quads * 4];
            _triangles = new int[quads * 6];
            for (int q = 0; q < quads; q++)
            {
                int t = q * 6;
                int v = q * 4;
                _triangles[t] = v;
                _triangles[t + 1] = v + 1;
                _triangles[t + 2] = v + 2;
                _triangles[t + 3] = v;
                _triangles[t + 4] = v + 2;
                _triangles[t + 5] = v + 3;
            }
        }
    }
}
