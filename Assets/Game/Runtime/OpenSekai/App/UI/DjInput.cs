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
            internal bool Spinning { get; set; }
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
        private DjTouchLayout _touch;
        internal int Pressed { get; private set; }
        internal void Configure(DjTouchLayout touch)
        {
            _touch = touch;
            ResetPointers();
        }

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
            Pressed = 0;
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
                p.Lane = _touch != null ? _touch.Lane(point) : _board.Lane(point.x, point.y);
                if (p.Lane < 0)
                {
                    p.Active = false;
                    return;
                }
                p.Motion = new DjScratch(position, stamp);
                if (p.Lane != _keys) Hit(p.Lane, stamp);
            }
            if (!p.Active) return;
            if (p.Lane != _keys)
            {
                Through[p.Lane] = time;
                Pressed |= 1 << p.Lane;
            }
            if (_board.Layout.AcceptsScratch(p.Lane, _keys))
            {
                var motion = p.Motion;
                float distance = DjScratch.Distance(Screen.dpi, Screen.height);
                if (_touch != null && p.Lane != _keys && !p.Spinning && _board.Held(p.Lane)) distance *= 1.65f;
                float spin = motion.Move(position, stamp, distance, out bool strike);
                p.Motion = motion;
                if (spin != 0)
                {
                    if (strike)
                    {
                        // MIX keeps the original finger-to-key binding until lift, even during a swipe.
                        p.Spinning = true;
                        if (_touch == null) p.Lane = _keys;
                        Scratch(stamp, spin);
                    }
                    else _turn += spin * .28f;
                    Through[_keys] = Math.Max(Through[_keys], stamp + .16);
                }
            }
            if (ended)
            {
                p.Active = false;
                if (p.Spinning)
                {
                    for (int i = 0; i < _pointers.Length; i++)
                        if (_pointers[i].Active && _pointers[i].Spinning) return;
                    _board.ReleaseDeck();
                }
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
