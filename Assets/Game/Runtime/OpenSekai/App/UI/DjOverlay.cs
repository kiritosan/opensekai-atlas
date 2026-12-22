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
                mesh.AddVert(origin + box.min, item.Color, Vector2.zero);
                mesh.AddVert(origin + new Vector2(box.xMin, box.yMax), item.Color, Vector2.up);
                mesh.AddVert(origin + box.max, item.Color, Vector2.one);
                mesh.AddVert(origin + new Vector2(box.xMax, box.yMin), item.Color, Vector2.right);
                mesh.AddTriangle(k, k + 1, k + 2);
                mesh.AddTriangle(k, k + 2, k + 3);
            }
        }
    }
}
