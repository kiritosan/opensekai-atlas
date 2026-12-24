using System;
using System.Collections.Generic;
using Spine;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    // One graphic per consecutive atlas page run. Never sort by texture: hands and
    // face layers may swap draw order during an animation.
    internal sealed class DjActorMesh
    {
        private readonly RectTransform _parent;
        private readonly DjTheme _theme;
        private readonly bool _left;
        private readonly RectTransform _deck;
        private readonly CanvasRenderer _console;
        private readonly List<DjActorBatch> _batches = new();
        private readonly SkeletonClipping _clip = new();
        private float[] _world = new float[4096];

        internal DjActorMesh(RectTransform parent, DjTheme theme, bool left, RectTransform deck)
        {
            _parent = parent;
            _deck = deck;
            _console = deck == null ? null : deck.GetComponent<CanvasRenderer>();
            _theme = theme;
            _left = left;
        }

        internal void Draw(Skeleton skeleton, float brightness)
        {
            var rect = _parent.rect;
            float scale = Mathf.Min(rect.width / 4880, rect.height / 5690);
            // Keep the console aligned with the hands when the viewport changes aspect.
            var size = new Vector2(4880, 7852) * scale;
            if (_deck.sizeDelta != size)
            {
                _deck.sizeDelta = size;
                _deck.anchoredPosition = new Vector2(0, rect.height * .16f + 228 * scale);
            }
            var origin = rect.min + new Vector2(rect.width * .5f + (_left ? 320 : 60) * scale,
                rect.height * .16f - (_left ? 3100 : 2700) * scale);
            var light = new Color(brightness, brightness, Mathf.Lerp(.19f, 1, brightness), 1);
            _console.SetColor(light);
            Draw(skeleton, origin, scale, light);
        }

        internal void Draw(Skeleton skeleton, Vector2 origin, float scale) =>
            Draw(skeleton, origin, scale, Color.white);

        private void Draw(Skeleton skeleton, Vector2 origin, float scale, Color light)
        {
            int count = 0;
            DjActorBatch batch = null;
            var slots = skeleton.DrawOrder.AppliedPose;
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots.Items[i];
                var pose = slot.AppliedPose;
                if (slot.Bone.Active && pose.Attachment is ClippingAttachment mask)
                {
                    _clip.ClipStart(skeleton, slot, mask);
                    continue;
                }
                if (slot.Bone.Active && pose.Attachment is MeshAttachment mesh && pose.GetColor().a > 0)
                {
                    var seq = mesh.Sequence;
                    int index = seq.ResolveIndex(pose);
                    var region = (AtlasRegion)seq.GetRegion(index);
                    var texture = _theme[(string)region.page.rendererObject];
                    if (batch == null || batch.mainTexture != texture)
                    {
                        if (_batches.Count == count)
                        {
                            var layer = LibraryUi.CreateRect("Mesh", _parent);
                            LibraryUi.Stretch(layer);
                            _batches.Add(layer.gameObject.AddComponent<DjActorBatch>());
                            if (_deck != null) _deck.SetAsLastSibling();
                        }
                        batch = _batches[count++];
                        batch.Begin(texture);
                    }
                    int length = mesh.WorldVerticesLength;
                    if (_world.Length < length) Array.Resize(ref _world, length);
                    mesh.ComputeWorldVertices(skeleton, slot, 0, length, _world, 0, 2);
                    var triangles = mesh.Triangles;
                    var uv = seq.GetUVs(index);
                    Color32 tint = mesh.GetColor() * pose.GetColor() * light;
                    if (_clip.IsClipping && _clip.ClipTriangles(_world, triangles, triangles.Length, uv))
                        batch.Append(_clip.ClippedVertices.Items, _clip.ClippedVertices.Count,
                            _clip.ClippedUVs.Items, _clip.ClippedTriangles.Items, _clip.ClippedTriangles.Count, tint, origin, scale);
                    else batch.Append(_world, length, uv, triangles, triangles.Length, tint, origin, scale);
                }
                _clip.ClipEnd(slot);
            }
            _clip.ClipEnd();
            for (int i = count; i < _batches.Count; i++) _batches[i].enabled = false;
        }
    }

    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class DjActorBatch : MaskableGraphic
    {
        private readonly List<UIVertex> _vertices = new(512);
        private readonly List<int> _indices = new(1024);
        private Texture _texture;
        public override Texture mainTexture => _texture;

        internal void Begin(Texture texture)
        {
            enabled = true;
            raycastTarget = false;
            _vertices.Clear();
            _indices.Clear();
            if (_texture != texture)
            {
                _texture = texture;
                SetMaterialDirty();
            }
            SetVerticesDirty();
        }

        internal void Append(float[] points, int length, float[] uv, int[] indices, int size,
            Color32 tint, Vector2 origin, float scale)
        {
            int offset = _vertices.Count;
            var vertex = UIVertex.simpleVert;
            vertex.color = tint;
            for (int i = 0; i < length; i += 2)
            {
                vertex.position = origin + new Vector2(points[i], points[i + 1]) * scale;
                vertex.uv0 = new Vector2(uv[i], uv[i + 1]);
                _vertices.Add(vertex);
            }
            for (int i = 0; i < size; i++) _indices.Add(offset + indices[i]);
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            mesh.AddUIVertexStream(_vertices, _indices);
        }
    }
}
