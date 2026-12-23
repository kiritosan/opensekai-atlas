using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    // One draw per texture, not one GameObject per note.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class DjOverlay : MaskableGraphic
    {
        private Texture _texture;
        internal float HorizontalInset { get; set; }
        private readonly List<(Rect Rect, Color32 Color)> _items = new(32);
        public override Texture mainTexture => _texture != null ? _texture : base.mainTexture;

        internal static DjOverlay Create(RectTransform parent, string name, Texture texture)
        {
            if (texture == null) return null;
            var rect = LibraryUi.CreateRect(name, parent);
            LibraryUi.Stretch(rect);
            var layer = rect.gameObject.AddComponent<DjOverlay>();
            layer._texture = texture;
            layer.raycastTarget = false;
            layer.SetAllDirty();
            return layer;
        }

        private Material _additive;

        internal void UseAdditive()
        {
            var shader = Sekai.ResourceCatalog.DjAdditive.Load();
            if (shader == null || !shader.isSupported) { enabled = false; return; }
            _additive = new Material(shader);
            material = _additive;
        }

        protected override void OnDestroy()
        {
            if (_additive != null) Destroy(_additive);
            base.OnDestroy();
        }

        private Texture[] _frames;
        private float _fps;

        internal void Sequence(DjTheme theme, string prefix, int count, float fps, bool useFirst = false)
        {
            if (theme[prefix + "1"] == null) return;
            _frames = new Texture[count];
            _fps = fps;
            for (int i = 0; i < count; i++)
                _frames[i] = i == 0 && useFirst ? _texture : theme[prefix + i] ?? _texture;
        }

        internal void Animate(double time)
        {
            if (_frames == null) return;
            var next = _frames[Mathf.FloorToInt(Mathf.Max(0, (float)time) * _fps) % _frames.Length];
            if (next == _texture) return;
            _texture = next;
            SetMaterialDirty();
        }

        internal void Clear()
        {
            if (_items.Count == 0) return;
            _items.Clear();
            SetVerticesDirty();
        }

        internal void Add(Rect rect, Color32 tint)
        {
            if (_items.Count == 0) SetVerticesDirty();
            _items.Add((rect, tint));
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Vector2 origin = rectTransform.rect.min;
            foreach (var item in _items)
            {
                Rect box = item.Rect;
                int k = mesh.currentVertCount;
                mesh.AddVert(origin + box.min, item.Color, new Vector2(HorizontalInset, 0));
                mesh.AddVert(origin + new Vector2(box.xMin, box.yMax), item.Color, new Vector2(HorizontalInset, 1));
                mesh.AddVert(origin + box.max, item.Color, new Vector2(1 - HorizontalInset, 1));
                mesh.AddVert(origin + new Vector2(box.xMax, box.yMin), item.Color, new Vector2(1 - HorizontalInset, 0));
                mesh.AddTriangle(k, k + 1, k + 2);
                mesh.AddTriangle(k, k + 2, k + 3);
            }
        }
    }
}
