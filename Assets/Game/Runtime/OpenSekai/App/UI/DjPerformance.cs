using System;
using OpenSekai.Shared.Live.Simulation;
using Sekai.Live;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    // Only the live music clock advances the poses. Pauses and loading never tick them.
    internal sealed class DjPerformance
    {
        private readonly DjActor _left;
        private readonly DjActor _right;
        private double _last = double.NaN;
        private double _lastScratch = double.NegativeInfinity;
        private int _direction;
        private double _lastMotion = double.NegativeInfinity;
        private int _tempo;
        private int _milestone;

        internal DjPerformance(RectTransform parent, DjTheme theme)
        {
            _left = new DjActor(parent, theme, true);
            _right = new DjActor(parent, theme, false);
        }

        internal void Strike(int lane, int keys)
        {
            if (lane < keys) (lane < keys / 2 ? _left : _right).Key(lane);
        }

        internal void Holds(int mask)
        {
            _left.Hold((mask & 1) != 0, "_long1");
            _right.Hold((mask & 2) != 0, "_long2");
        }

        internal void React(DjGrade grade, int combo)
        {
            if (grade == DjGrade.Miss)
            {
                _milestone = 0;
                _left.Play("Miss", 3);
                _right.Play("Miss", 3);
            }
            else if (combo / 50 > _milestone)
            {
                _milestone = combo / 50;
                _left.Play("Fever", 2);
                _right.Play("Fever", 2);
            }
        }

        internal static (string Left, string Right) ScratchPair(int direction) =>
            direction < 0 ? ("Scratch_Big_L", "Scratch_Small_L") : ("Scratch_Small_R", "Scratch_Big_R");

        internal void Draw(double time, float turn, MusicScoreInfo[] tempo)
        {
            float bpm = 120;
            if (tempo != null && tempo.Length > 0)
            {
                while (_tempo > 0 && tempo[_tempo].time > time) _tempo--;
                while (_tempo + 1 < tempo.Length && tempo[_tempo + 1].time <= time) _tempo++;
                if (tempo[_tempo].bpm > 0) bpm = tempo[_tempo].bpm;
            }
            float delta = double.IsNaN(_last) ? 0 : Mathf.Clamp((float)(time - _last), 0, .12f);
            _last = time;
            int direction = Math.Sign(turn);
            // Repeated samples of a continuous swipe must not restart its wind-up.
            bool newStroke = time - _lastMotion > .11;
            if (direction != 0) _lastMotion = time;
            if (direction != 0 && (newStroke || direction != _direction || time - _lastScratch >= .48))
            {
                _direction = direction;
                _lastScratch = time;
                var pair = ScratchPair(direction);
                _left.Play(pair.Left, 4);
                _right.Play(pair.Right, 4);
            }
            _left.Tick(delta, bpm);
            _right.Tick(delta, bpm);
        }
    }

    internal sealed class DjActor
    {
        private readonly Spine.Skeleton _skeleton;
        private readonly Spine.AnimationState _state;
        private Spine.TrackEntry _idle;
        private float _beat;
        private readonly DjActorMesh _mesh;
        private float _remaining;
        private int _priority;
        private int _pose;
        private bool _holding;
        private static readonly string[] _keys = { "Posing_i1", "Posing_o1", "Posing_c2", "Posing_i2", "Posing_o2", "Posing_c1" };

        internal DjActor(RectTransform parent, DjTheme theme, bool left)
        {
            var data = left ? theme.Left : theme.Right;
            _skeleton = new Spine.Skeleton(data);
            _state = new Spine.AnimationState(new Spine.AnimationStateData(data) { DefaultMix = .085f });
            _idle = _state.SetAnimation(0, "Idle_Anim", true);
            _state.Apply(_skeleton);
            _skeleton.UpdateWorldTransform(Spine.Physics.Reset);
            var area = LibraryUi.CreateRect(left ? "LeftDJ" : "RightDJ", parent);
            LibraryUi.Stretch(area);
            area.anchorMin = new Vector2(left ? 0 : .66f, 0);
            area.anchorMax = new Vector2(left ? .34f : 1, .82f);
            area.gameObject.AddComponent<RectMask2D>();
            var deck = LibraryUi.CreateRect("Console", area);
            LibraryUi.Stretch(deck);
            deck.anchorMin = deck.anchorMax = new Vector2(.5f, 0);
            var art = deck.gameObject.AddComponent<RawImage>();
            art.texture = theme[left ? "dj-rig/left/deck.png" : "dj-rig/right/deck.png"];
            art.raycastTarget = false;
            _mesh = new DjActorMesh(area, theme, left, deck);
        }

        internal void Hold(bool active, string name)
        {
            if (_holding == active && (!active || _remaining > 0)) return;
            _holding = active;
            if (active && (_priority <= 1 || _remaining <= 0))
            {
                _idle = null;
                _priority = 1;
                _remaining = float.PositiveInfinity;
                _state.SetAnimation(0, name, true);
            }
            else if (!active && float.IsPositiveInfinity(_remaining)) _remaining = .01f;
        }

        internal void Key(int lane)
        {
            if (_remaining > 0 && (_priority > 1 || _remaining > .19f)) return;
            Play(_keys[(_pose++ + lane) % _keys.Length], 1);
        }

        internal void Play(string name, int priority)
        {
            if (_remaining > 0 && priority < _priority && priority != 3) return;
            if (_remaining > 0 && priority == 3 && _priority == 3) return;
            _priority = priority;
            // Each exported clip keys attachment visibility. Overlaying it on idle hides the arms.
            _idle = null;
            var entry = _state.SetAnimation(0, name, false);
            entry.MixDuration = .065f;
            _remaining = priority == 1 ? .38f : priority == 4 ? .5f : entry.AnimationEnd;
        }

        internal void Tick(float seconds, float bpm)
        {
            float rate = Mathf.Clamp(bpm / 60, .9f, 3.3f);
            _beat = Mathf.Repeat(_beat + seconds * rate, 1);
            if (_remaining > 0 && (_remaining -= seconds) <= 0)
            {
                _idle = _state.SetAnimation(0, "Idle_Anim", true);
                _idle.TrackTime = _idle.AnimationEnd * _beat;
            }
            if (_idle != null) _idle.TimeScale = _idle.AnimationEnd * rate;
            _skeleton.Update(seconds);
            _state.Update(seconds);
            _state.Apply(_skeleton);
            _skeleton.UpdateWorldTransform(Spine.Physics.Update);
            _mesh.Draw(_skeleton);
        }
    }
}
