using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    // Both record labels share one texture. Crop around the centre without stretching wide jackets.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class DjLabels : MaskableGraphic
    {
        private Texture _cover;
        private float _scale;
        private DjLayout _layout;
        private float _angle;
        public override Texture mainTexture => _cover != null ? _cover : base.mainTexture;

        internal void Bind(Texture cover, float scale, DjLayout layout)
        {
            raycastTarget = false;
            _cover = cover;
            _scale = scale;
            _layout = layout;
            SetAllDirty();
        }

        internal void Rotate(float angle)
        {
            _angle = angle;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_cover == null) return;
            var r = rectTransform.rect;
            float radius = _layout.Radius(r) * _scale;
            float crop = Mathf.Min(_cover.width, _cover.height) * .5f;
            Vector2 scale = new Vector2(crop / _cover.width, crop / _cover.height);
            Vector2 middle = new Vector2(.5f, .5f);
            for (int j = 0; j < _layout.Count; j++)
            {
                var center = r.min + new Vector2(r.width * _layout.Center(j), r.height * _layout.DiscY);
                int start = mesh.currentVertCount;
                mesh.AddVert(center, Color.white, middle);
                for (int i = 0; i <= 64; i++)
                {
                    float a = Mathf.PI * i / 32;
                    var point = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                    var uv = new Vector2(Mathf.Sin(a - _angle), Mathf.Cos(a - _angle));
                    mesh.AddVert(center + point * radius, Color.white, middle + Vector2.Scale(uv, scale));
                    if (i != 0) mesh.AddTriangle(start, start + i, start + i + 1);
                }
            }
        }
    }
}
