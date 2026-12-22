using UnityEngine;

namespace OpenSekai.App.UI
{
    // One stroke can sustain a hold, but only a deliberate reversal or a fresh stroke
    // can start another note. Track the extreme, not the last threshold crossing.
    internal struct DjScratch
    {
        private const double STROKE_SECONDS = .14;
        private Vector2 _origin;
        private Vector2 _last;
        private Vector2 _extreme;
        private Vector2 _direction;
        private double _since;
        private double _lastTime;

        internal DjScratch(Vector2 position, double time)
        {
            _origin = _last = _extreme = position;
            _direction = default;
            _since = _lastTime = time;
        }

        internal static float Distance(float dpi, float height) =>
            Mathf.Clamp(dpi > 0 ? dpi * .1f : height * .035f, height * .02f, height * .06f);

        internal float Move(Vector2 position, double time, float distance, out bool strike)
        {
            strike = false;
            if (time <= _lastTime) return 0;
            if (time - _since > STROKE_SECONDS)
            {
                _origin = _extreme = _last;
                _direction = default;
                _since = time;
            }
            Vector2 movement = position - _last;
            _last = position;
            _lastTime = time;
            if (movement.sqrMagnitude < .0001f) return 0;
            if (Vector2.Dot(position - _extreme, _direction) > 0) _extreme = position;
            Vector2 reverse = position - _extreme;
            Vector2 delta = Vector2.Dot(reverse, _direction) <= -distance ? reverse : position - _origin;
            if (delta.sqrMagnitude < distance * distance) return 0;

            Vector2 direction = delta.normalized;
            strike = _direction == Vector2.zero || Vector2.Dot(direction, _direction) < -.25f;
            _direction = direction;
            _origin = _extreme = position;
            _since = time;
            return Mathf.Abs(delta.y) > Mathf.Abs(delta.x) ? direction.y : direction.x;
        }
    }
}
