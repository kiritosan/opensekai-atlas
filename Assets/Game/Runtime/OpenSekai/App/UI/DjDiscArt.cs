using UnityEngine;

namespace OpenSekai.App.UI
{
    internal sealed class DjDiscArt
    {
        private readonly DjOverlay _badge;
        private readonly DjOverlay _halo;
        private readonly DjOverlay _stars;
        private readonly DjOverlay _prism;

        internal DjDiscArt(RectTransform parent, DjTheme theme)
        {
            _prism = DjOverlay.Create(parent, "Prism", theme["dj.record.prism.0"]);
            _prism?.UseAdditive();
            _prism?.Sequence(theme, "dj.record.prism.", 8, 10);
            _halo = DjOverlay.Create(parent, "Halo", theme["dj.record.glow"]);
            _badge = DjOverlay.Create(parent, "Badge", theme["dj.record.badge"]);
            _stars = DjOverlay.Create(parent, "Stars", theme["dj.record.star"]);
        }

        internal void Draw(Rect rect, DjLayout layout, float angle, double age)
        {
            _badge.Clear();
            _halo?.Clear();
            _stars?.Clear();
            _prism?.Clear();
            _prism?.Animate(Time.unscaledTimeAsDouble);
            float radius = layout.Radius(rect);
            float pulse = Mathf.Clamp01(1 - (float)age / .32f);
            for (int j = 0; j < layout.Count; j++)
            {
                var center = new Vector2(rect.width * layout.Center(j), rect.height * layout.DiscY);
                _prism?.Add(Box(center, radius * 1.24f, 1), new Color(1, 1, 1, .48f + .52f * pulse));
                _badge.Add(Box(center, radius * (.37f + pulse * .055f), .86f), Color.white);
                _halo?.Add(Box(center, radius * (.47f + pulse * .1f), .86f), Color.white);
                for (int i = 0; i < 12; i++)
                {
                    float a = angle + i * Mathf.PI / 6;
                    var p = center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (radius * .755f);
                    _stars?.Add(Box(p, radius * (i % 3 == 0 ? .147f : .075f), 1), Color.white);
                }
            }
        }

        private static Rect Box(Vector2 center, float half, float aspect) =>
            new(center.x - half, center.y - half * aspect, half * 2, half * 2 * aspect);
    }
}
