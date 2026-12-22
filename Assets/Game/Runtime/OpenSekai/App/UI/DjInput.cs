using System;
using OpenSekai.Shared.Live.Simulation;
using Sekai;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenSekai.App.UI
{
    internal sealed class DjInput
    {
        private struct Pointer
        {
            internal int Lane { get; set; }
            internal Vector2 Origin { get; set; }
            internal Vector2 Direction { get; set; }
            internal double Since { get; set; }
            internal bool Active { get; set; }
        }

        private readonly Pointer[] _pointers = new Pointer[17];
        private readonly DjBoard _board;
        private readonly Camera _camera;
        private readonly Key[] _bindings;
        private readonly DjRun _run;
        private readonly int _keys;
        private double _lastScratch = double.NegativeInfinity;
        private float _turn;
        internal double[] Through { get; } = new double[5];

        internal DjInput(DjBoard board, DjRun run, int keys)
        {
            _board = board;
            _run = run;
            _keys = keys;
            var canvas = board.GetComponentInParent<Canvas>().rootCanvas;
            _camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            _bindings = keys == 2 ? new[] { Key.F, Key.J } : new[] { Key.D, Key.F, Key.J, Key.K };
            Array.Fill(Through, double.NegativeInfinity);
        }

        internal void ResetPointers() => Array.Clear(_pointers, 0, _pointers.Length);

        internal float Poll(double time)
        {
            _turn = 0;
            double now = Time.realtimeSinceStartupAsDouble;
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                for (int i = 0; i < _keys; i++)
                {
                    var key = keyboard[_bindings[i]];
                    if (key.wasPressedThisFrame) Hit(i, time);
                    if (key.isPressed || key.wasReleasedThisFrame) Through[i] = time;
                }
                if (keyboard.spaceKey.wasPressedThisFrame) Scratch(time, 1);
            }
            var touches = NativeInput.ActiveTouches;
            for (int i = 0; i < touches.Count; i++)
            {
                var t = touches[i];
                int index = t.finger.index;
                if (index >= _pointers.Length - 1) continue;
                double stamp = time + Math.Clamp((t.began ? t.startTime : t.time) - now, -.25, 0);
                Track(index, t.began ? t.startScreenPosition : t.screenPosition, t.began, t.ended, stamp, time);
            }
            var mouse = Mouse.current;
            if (mouse != null && touches.Count == 0)
                Track(_pointers.Length - 1, mouse.position.ReadValue(), mouse.leftButton.wasPressedThisFrame,
                    !mouse.leftButton.isPressed, time, time);
            return _turn;
        }

        private void Track(int index, Vector2 position, bool began, bool ended, double stamp, double time)
        {
            ref var p = ref _pointers[index];
            var rect = _board.rectTransform;
            if (began)
            {
                p = default;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, position, _camera, out var local)
                    || !rect.rect.Contains(local)) return;
                p.Active = true;
                p.Lane = _board.Lane((local.x - rect.rect.xMin) / rect.rect.width);
                p.Origin = position;
                p.Since = stamp;
                if (p.Lane != _keys) Hit(p.Lane, stamp);
            }
            if (!p.Active) return;
            if (p.Lane != _keys) Through[p.Lane] = time;
            else
            {
                Vector2 delta = position - p.Origin;
                float threshold = Mathf.Clamp(Screen.dpi > 0 ? Screen.dpi * .1f : Screen.height * .035f,
                    Screen.height * .02f, Screen.height * .06f);
                if (stamp - p.Since > .14)
                {
                    p.Since = stamp;
                    p.Origin = position;
                    p.Direction = default;
                }
                else if (delta.sqrMagnitude >= threshold * threshold)
                {
                    Vector2 direction = delta.normalized;
                    float spin = Mathf.Abs(delta.y) > Mathf.Abs(delta.x) ? direction.y : direction.x;
                    if (Vector2.Dot(direction, p.Direction) <= 0) Scratch(stamp, spin);
                    else _turn += spin * .28f;
                    Through[_keys] = stamp + .16;
                    p.Direction = direction;
                    p.Origin = position;
                    p.Since = stamp;
                }
            }
            if (ended) p.Active = false;
        }

        private void Scratch(double stamp, float spin)
        {
            if (stamp < _lastScratch + .08) return;
            _lastScratch = stamp;
            Through[_keys] = stamp + .16;
            _turn += spin;
            Hit(_keys, stamp);
        }

        private void Hit(int lane, double time)
        {
            _board.Flash(lane);
            _run.Strike(lane, time);
        }
    }
}
