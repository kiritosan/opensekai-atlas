using System;
using OpenSekai.Shared.Live.Simulation;
using Sekai.Live;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    // Alternate every two four-beat bars. Integrate tempo segments, not frame deltas.
    internal struct DjSoloClock
    {
        private int _index;
        private double _beats;
        internal double Position { get; private set; }
        internal float Bpm { get; private set; }

        internal bool ShowLeft(double time, MusicScoreInfo[] tempo)
        {
            Bpm = 120;
            double beats = time * 2;
            if (tempo != null && tempo.Length != 0)
            {
                if (_index >= tempo.Length || tempo[_index].time > time)
                {
                    _index = 0;
                    _beats = 0;
                }
                while (_index + 1 < tempo.Length && tempo[_index + 1].time <= time)
                {
                    _beats += Beats(tempo[_index], tempo[_index + 1].time);
                    _index++;
                }
                if (tempo[_index].bpm > 0) Bpm = tempo[_index].bpm;
                beats = _beats + Beats(tempo[_index], time);
            }
            Position = Math.Max(0, beats);
            return ((int)(Position / 8) & 1) == 0;
        }

        private static double Beats(MusicScoreInfo start, double end) =>
            (end - start.time) * (start.bpm > 0 ? start.bpm : 120) / 60;
    }

    // Follow the musical phrase until a scratch or key response takes the lead.
    internal struct DjStageLight
    {
        private int _scratch;
        private double _until;
        private float _balance;

        internal float Balance => _balance;
        internal float Left => 1 - Mathf.Max(0, _balance) * .39f;
        internal float Right => 1 + Mathf.Min(0, _balance) * .39f;

        internal void Advance(double time, float delta, bool left, int direction, float keysLeft, float keysRight)
        {
            if (direction != 0)
            {
                _scratch = direction;
                _until = time + .33;
            }
            bool scratching = _scratch != 0 && time < _until;
            float activity = Mathf.Clamp01(Mathf.Max(keysLeft, keysRight) * 1.6f);
            float target = scratching ? _scratch : Mathf.Lerp(left ? -.6f : .6f,
                Mathf.Clamp((keysRight - keysLeft) * 1.6f, -1, 1), activity);
            float speed = scratching ? 21 : activity > 0 ? 13 : 5;
            _balance = Mathf.Lerp(_balance, target, 1 - Mathf.Exp(-speed * Mathf.Max(0, delta)));
        }
    }

    // Only the live music clock advances the poses. Pauses and loading never tick them.
    internal sealed class DjPerformance
    {
        private readonly DjActor _left;
        private readonly DjActor _right;
        private double _last = double.NaN;
        private int _milestone;
        private readonly bool _solo;
        private double _previousScratch = double.NegativeInfinity;

        internal DjPerformance(RectTransform parent, DjTheme theme, DjLayout layout)
        {
            _solo = !layout.Mix;
            _left = new DjActor(parent, theme, true, layout);
            _right = new DjActor(parent, theme, false, layout);
        }

        internal void Strike(int lane, int keys)
        {
            if (lane >= keys) return;
            if (_solo || lane < keys / 2) _left.Key(lane);
            if (_solo || lane >= keys / 2) _right.Key(lane);
        }

        internal void Holds(int mask)
        {
            if (_solo && mask != 0) mask = 3;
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
            (ScratchClip(direction, direction < 0, false), ScratchClip(direction, direction > 0, false));

        internal static string ScratchClip(int direction, bool big, bool beat)
        {
            if (direction < 0)
                return big ? (beat ? "Scratch_Big_L_Beat" : "Scratch_Big_L") :
                    (beat ? "Scratch_Small_L_Beat" : "Scratch_Small_L");
            return big ? (beat ? "Scratch_Big_R_Beat" : "Scratch_Big_R") :
                (beat ? "Scratch_Small_R_Beat" : "Scratch_Small_R");
        }

        internal static float Handoff(double beats, float bpm)
        {
            if (beats < 4) return 0;
            double distance = beats - 8 * Math.Round(beats / 8);
            float phase = (float)(distance * 60 / bpm / .135);
            if (Mathf.Abs(phase) >= 1) return 0;
            return (phase < 0 ? -1 : 1) * (1 - Mathf.SmoothStep(0, 1, Mathf.Abs(phase)));
        }

        internal void Draw(double time, DjStroke stroke, DjSoloClock clock, bool showLeft, DjStageLight light, float energy)
        {
            float delta = double.IsNaN(_last) ? 0 : Mathf.Clamp((float)(time - _last), 0, .12f);
            if (time < _last) _previousScratch = double.NegativeInfinity;
            _last = time;
            if (stroke.Pose)
            {
                bool beat = !stroke.Start || time - _previousScratch < .48;
                _previousScratch = time;
                _left.Scratch(stroke.Direction, _solo || stroke.Direction < 0, beat, clock.Bpm);
                _right.Scratch(stroke.Direction, _solo || stroke.Direction > 0, beat, clock.Bpm);
            }
            float transition = _solo ? Handoff(clock.Position, clock.Bpm) : 0;
            _left.Tick(delta, clock, energy, transition, !_solo || showLeft, _solo ? 1 : light.Left);
            _right.Tick(delta, clock, energy, transition, !_solo || !showLeft, _solo ? 1 : light.Right);
        }
    }

    internal sealed class DjActor
    {
        private readonly Spine.Skeleton _skeleton;
        private readonly Spine.AnimationState _state;
        private Spine.TrackEntry _idle;
        private float _beat;
        private float _keyDuration = .38f;
        private readonly DjActorMesh _mesh;
        private readonly GameObject _root;
        private float _remaining;
        private int _priority;
        private int _pose = -1;
        private readonly CanvasGroup _group;
        private readonly RectTransform _area;
        private readonly bool _left;
        private int _queuedLane = -1;
        private string _hold;
        private static readonly string[] _keys = { "Posing_i1", "Posing_o1", "Posing_c1", "Posing_i2", "Posing_o2", "Posing_c2" };

        internal DjActor(RectTransform parent, DjTheme theme, bool left, DjLayout layout)
        {
            var data = left ? theme.Left : theme.Right;
            _skeleton = new Spine.Skeleton(data);
            _state = new Spine.AnimationState(new Spine.AnimationStateData(data) { DefaultMix = .085f });
            _idle = _state.SetAnimation(0, "Idle_Anim", true);
            _state.Apply(_skeleton);
            _skeleton.UpdateWorldTransform(Spine.Physics.Reset);
            var area = LibraryUi.CreateRect(left ? "LeftDJ" : "RightDJ", parent);
            _root = area.gameObject;
            _area = area;
            _left = left;
            if (!layout.Mix) _group = _root.AddComponent<CanvasGroup>();
            LibraryUi.Stretch(area);
            area.anchorMin = new Vector2(layout.WingStart(left), layout.WingBottom);
            area.anchorMax = new Vector2(layout.WingStart(left) + layout.WingWidth(left), .82f);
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
            _hold = active ? name : null;
            if (active && !float.IsPositiveInfinity(_remaining) && (_priority <= 1 || _remaining <= 0))
                BeginHold();
            else if (!active && float.IsPositiveInfinity(_remaining)) _remaining = .01f;
        }

        private void BeginHold()
        {
            _idle = null;
            _queuedLane = -1;
            _priority = 1;
            _remaining = float.PositiveInfinity;
            var entry = _state.SetAnimation(0, _hold, true);
            entry.MixDuration = .075f;
            entry.TrackTime = entry.AnimationEnd * _beat;
        }

        internal static float KeyDuration(float bpm) => Mathf.Clamp(48f / bpm, .24f, .45f);

        internal static float PoseDuration(float bpm, float energy) =>
            Mathf.Max(.2f, KeyDuration(bpm) * (1 - .24f * Mathf.Clamp01(energy)));

        // Only bridge the final few frames of an action. Never replay a stale note.
        internal static bool CanQueue(int priority, float remaining) =>
            priority == 4 && remaining > 0 && remaining <= .075f;

        internal void Key(int lane)
        {
            if (_remaining > 0 && (_priority > 1 || _remaining > _keyDuration * .52f))
            {
                if (CanQueue(_priority, _remaining)) _queuedLane = lane;
                return;
            }
            // Keep alternating lanes from repeatedly selecting the same exported pose.
            _pose = NextPose(_pose, lane, _left);
            Play(_keys[_pose], 1);
        }

        internal static int NextPose(int previous, int lane, bool left)
        {
            // The two sets of three poses alternate even when the same key repeats.
            int hand = previous < 0 ? (left ? 0 : 1) : 1 - previous / 3;
            int variant = previous < 0 ? lane % 3 : (previous % 3 + 1 + lane % 2) % 3;
            return hand * 3 + variant;
        }

        internal void Scratch(int direction, bool big, bool beat, float bpm)
        {
            string name = DjPerformance.ScratchClip(direction, big, beat);
            if (beat && _skeleton.Data.FindAnimation(name) == null)
                beat = false;
            Play(DjPerformance.ScratchClip(direction, big, beat), 4);
            if (!beat) return;
            var entry = _state.GetTrack(0);
            _remaining = Mathf.Clamp(60 / bpm, .34f, .5f);
            entry.TimeScale = Mathf.Clamp(entry.AnimationEnd / _remaining, 1, 1.55f);
        }

        internal void Play(string name, int priority)
        {
            if (_remaining > 0 && priority < _priority && priority != 3) return;
            if (_remaining > 0 && priority == 3 && _priority == 3) return;
            bool redirect = priority == 4 && _priority == 4 && _remaining > 0;
            _queuedLane = -1;
            _priority = priority;
            // Each exported clip keys attachment visibility. Overlaying it on idle hides the arms.
            _idle = null;
            var entry = _state.SetAnimation(0, name, false);
            if (priority == 1) entry.TimeScale = Mathf.Min(1.35f, .38f / _keyDuration);
            entry.MixDuration = redirect ? .042f : .065f;
            _remaining = priority == 1 ? _keyDuration : priority == 4 ? .5f : entry.AnimationEnd;
        }

        internal void Tick(float seconds, DjSoloClock clock, float energy, float transition, bool visible, float brightness)
        {
            _keyDuration = PoseDuration(clock.Bpm, energy);
            _beat = (float)(clock.Position % 1);
            if (_remaining > 0 && (_remaining -= seconds) <= 0)
            {
                if (_hold != null) BeginHold();
                else if (_queuedLane >= 0) Key(_queuedLane);
                else
                {
                    _idle = _state.SetAnimation(0, "Idle_Anim", true);
                    _idle.TrackTime = _idle.AnimationEnd * _beat;
                }
            }
            if (_idle != null) _idle.TimeScale = 0;
            _skeleton.Update(seconds);
            _state.Update(seconds);
            if (_root.activeSelf != visible) _root.SetActive(visible);
            if (!visible) return;
            if (_group != null && (transition != 0 || _group.alpha < 1))
            {
                _group.alpha = 1 - Mathf.Abs(transition);
                _area.anchoredPosition = new Vector2(transition * _area.rect.width * .09f, 0);
            }
            if (_idle != null) _idle.TrackTime = _idle.AnimationEnd * _beat;
            _state.Apply(_skeleton);
            _skeleton.UpdateWorldTransform(Spine.Physics.Update);
            _mesh.Draw(_skeleton, brightness);
        }
    }
}
