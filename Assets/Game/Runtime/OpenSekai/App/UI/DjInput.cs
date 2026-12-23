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
            internal DjScratch Motion { get; set; }
            internal bool Active { get; set; }
        }

        private readonly Pointer[] _pointers = new Pointer[17];
        private readonly DjBoard _board;
        private readonly DjMixer _mixer;
        private readonly Camera _camera;
        private readonly Key[] _bindings;
        private readonly DjRun _run;
        private readonly int _keys;
        private double _lastScratch = double.NegativeInfinity;
        private float _turn;
        internal double[] Through { get; } = new double[5];

        internal DjInput(DjBoard board, DjRun run, int keys, DjMixer mixer)
        {
            _board = board;
            _mixer = mixer;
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
                var point = Rect.PointToNormalized(rect.rect, local);
                if (_board.Layout.Mix && point.x >= .9f && point.x <= .97f && point.y >= .895f && point.y <= .98f)
                {
                    p.Active = false;
                    return;
                }
                p.Lane = _board.Lane(point.x, point.y);
                p.Motion = new DjScratch(position, stamp);
                if (p.Lane != _keys) Hit(p.Lane, stamp);
            }
            if (!p.Active) return;
            if (p.Lane != _keys) Through[p.Lane] = time;
            if (_board.Layout.AcceptsScratch(p.Lane, _keys))
            {
                var motion = p.Motion;
                float spin = motion.Move(position, stamp, DjScratch.Distance(Screen.dpi, Screen.height), out bool strike);
                p.Motion = motion;
                if (spin != 0)
                {
                    if (strike)
                    {
                        p.Lane = _keys;
                        Scratch(stamp, spin);
                    }
                    else _turn += spin * .28f;
                    Through[_keys] = Math.Max(Through[_keys], stamp + .16);
                }
            }
            if (ended)
            {
                p.Active = false;
                if (p.Lane == _keys) _board.ReleaseDeck();
            }
        }

        private void Scratch(double stamp, float spin)
        {
            if (stamp < _lastScratch + .08) return;
            _lastScratch = stamp;
            Through[_keys] = Math.Max(Through[_keys], stamp + .16);
            _turn += spin;
            _mixer.Stroke(spin, stamp);
            Hit(_keys, stamp);
        }

        private void Hit(int lane, double time)
        {
            _board.Flash(lane);
            if (_run.Strike(lane, time))
            {
                _board.Impact(lane, _run.LastStrike != DjGrade.Perfect);
                if (lane != _keys) _mixer.Tap();
            }
        }
    }
}
