using System;
using UnityEngine;

namespace OpenSekai.App.UI
{
    // The gesture detector owns strikes. This layer only animates accepted movement.
    internal sealed class DjDeckMotion
    {
        private readonly DjOverlay _ring;
        private readonly double[] _waves = new double[5];
        private int _next;
        private float _velocity;
        private float _offset;

        internal DjDeckMotion(DjOverlay ring)
        {
            _ring = ring;
            Array.Fill(_waves, double.NegativeInfinity);
        }

        internal static (float Scale, float Alpha) Ripple(float seconds)
        {
            float t = Mathf.Clamp01(seconds / .33333f);
            return (Mathf.Lerp(.17f, .8f, t), 1 - Mathf.SmoothStep(0, 1, t));
        }

        // The reference wave clears the rim early and spans about two discs halfway through.
        internal static float WaveDiameter(float radius, float scale) => radius * 8.5f * scale;

        internal float Draw(Rect r, DjLayout layout, float turn, double now, float elapsed, bool strokeStart = false)
        {
            if (turn != 0)
            {
                if (strokeStart)
                {
                    _waves[_next] = now;
                    _next = (_next + 1) % _waves.Length;
                }
                _velocity = Mathf.Clamp(turn * 12, -15, 15);
            }
            float delta = Mathf.Min(elapsed, .1f);
            _offset += _velocity * delta;
            _velocity *= Mathf.Exp(-delta * 8);
            _ring?.Clear();
            float radius = layout.Radius(r);
            float x = r.width * layout.Center(0);
            float y = r.height * layout.DiscY;
            foreach (double start in _waves)
            {
                if (now - start >= .33333) continue;
                var wave = Ripple((float)(now - start));
                float size = WaveDiameter(radius, wave.Scale);
                _ring?.Add(new Rect(x - size / 2, y - size / 2, size, size), new Color(1, 1, 1, wave.Alpha));
            }
            return _offset;
        }
    }
}
