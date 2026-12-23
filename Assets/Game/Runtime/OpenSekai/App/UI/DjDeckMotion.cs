using System;
using UnityEngine;

namespace OpenSekai.App.UI
{
    // The gesture detector owns strikes. This layer only animates accepted movement.
    internal sealed class DjDeckMotion
    {
        private readonly DjOverlay _rest;
        private readonly DjOverlay _left;
        private readonly DjOverlay _right;
        private readonly DjOverlay _lift;
        private readonly DjOverlay _ring;
        private readonly double[] _waves = new double[5];
        private int _next;
        private double _last = double.NegativeInfinity;
        private double _released = double.NegativeInfinity;
        private float _direction;
        private float _velocity;
        private float _offset;

        internal DjDeckMotion(RectTransform root, DjTheme theme, DjOverlay ring)
        {
            DjOverlay Part(string name) => DjOverlay.Create(root, name, theme["dj.record." + name]);
            _ring = ring;
            _rest = Part("rest");
            _left = Part("left");
            _right = Part("right");
            _lift = Part("release");
            Array.Fill(_waves, double.NegativeInfinity);
        }

        internal static (float Scale, float Alpha) Ripple(float seconds)
        {
            float t = Mathf.Clamp01(seconds / .33333f);
            return (Mathf.Lerp(.17f, .8f, t), 1 - Mathf.SmoothStep(0, 1, t));
        }

        // The reference wave clears the rim early and spans about two discs halfway through.
        internal static float WaveDiameter(float radius, float scale) => radius * 8.5f * scale;

        internal void Release() => _released = Time.unscaledTimeAsDouble;

        internal float Draw(Rect r, DjLayout layout, float turn, double now, float elapsed, bool strokeStart = false)
        {
            if (turn != 0)
            {
                if (layout.Mix ? strokeStart : Math.Abs(turn) > .5f || now - _last > .14 || turn * _direction < 0)
                {
                    _waves[_next] = now;
                    _next = (_next + 1) % _waves.Length;
                }
                _direction = Mathf.Sign(turn);
                _velocity = Mathf.Clamp(turn * 12, -15, 15);
                _last = now;
            }
            float delta = Mathf.Min(elapsed, .1f);
            _offset += _velocity * delta;
            _velocity *= Mathf.Exp(-delta * 8);
            _rest?.Clear();
            _left?.Clear();
            _right?.Clear();
            _lift?.Clear();
            _ring?.Clear();
            double end = Math.Min(_last + DjStroke.GAP, _released >= _last ? _released : double.PositiveInfinity);
            bool moving = now < end;
            bool lifted = now - end < .16 || now - _released < .16 && _released >= _last;
            var hand = moving ? (_direction < 0 ? _left : _right) : lifted ? _lift : _rest;
            hand ??= _rest;
            float radius = layout.Radius(r);
            for (int j = 0; j < layout.Count; j++)
            {
                float x = r.width * layout.Center(j);
                float y = r.height * layout.DiscY;
                foreach (double start in _waves)
                {
                    if (now - start >= .33333) continue;
                    var wave = Ripple((float)(now - start));
                    float size = WaveDiameter(radius, wave.Scale);
                    _ring?.Add(new Rect(x - size / 2, y - size / 2, size, size), new Color(1, 1, 1, wave.Alpha));
                }
                if (layout.Mix || hand == null) continue;
                float h = Mathf.Min(y + radius * (moving ? .68f : .49f), r.height);
                float w = Mathf.Min(h * hand.mainTexture.width / hand.mainTexture.height, radius * 1.72f);
                bool mirror = x > r.width / 2;
                float shift = moving ? _direction * .14f * radius : 0;
                float startX = x + shift + (mirror ? .32f : -.32f) * radius;
                float boundary = r.width * layout.Width * .5f;
                startX = mirror ? Mathf.Max(startX, x - boundary + w) : Mathf.Min(startX, x + boundary - w);
                hand.Add(new Rect(startX, 0, mirror ? -w : w, h), Color.white);
            }
            return _offset;
        }
    }
}
