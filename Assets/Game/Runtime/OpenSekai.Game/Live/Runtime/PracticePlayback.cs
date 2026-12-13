using System;
using OpenSekai.Shared.Playback;

namespace Sekai.Core.Live
{
    /// <summary>The live audio clock drives playing steps. Only rests advance on wall time.</summary>
    internal sealed class PracticePlayback : IPracticeControls
    {
        private readonly PracticePlan _plan;
        private readonly double _rangeStart;
        private readonly Func<double> _position;
        private readonly Action<double, bool> _jump;
        private readonly Action<double, double, bool> _jumpWithLeadIn;
        private const double CLIP_LEAD_IN_SECONDS = 1.5d;
        private readonly Action<double> _setRate;
        private readonly Action<double> _setBoundary;
        private readonly Action _hold;
        private readonly Action _resume;
        private readonly Action _quit;
        private readonly Action _countIn;
        private readonly double _countInSeconds;
        private double _countInLeft;
        // Between two passes the cover eases in over the held old pass, stays opaque while the
        // transport cuts to the start and takes the next rate, then eases out onto the new pass.
        // The first pass starts already covered. The countdown is only for leaving a pause: the
        // cover and lead-in already prepare each pass.
        internal const double COVER_SECONDS = 0.45d;
        internal const double HOLD_SECONDS = 0.3d;
        internal const double REVEAL_SECONDS = 0.6d;
        internal const double SWITCH_SECONDS = COVER_SECONDS + HOLD_SECONDS + REVEAL_SECONDS;
        // A long frame (the cut rebinds every note) must not skip most of a fade.
        internal const double MAX_SWITCH_STEP_SECONDS = 0.1d;
        private readonly bool _coversPasses;
        private bool _transitioning;
        private bool _cut;
        private double _switchElapsed;
        private double _nextRate = 1;
        private double _passStart;
        private bool _firstPass;
        private PracticeSequence _sequence;
        private bool _free;
        private bool _closed;
        private double? _nextPassStart;
        private double _rate = 1;

        public PracticePlayback(PracticePlan plan, double minimum, double maximum, Func<double> position,
            Action<double, bool> jump, Action<double> setRate, Action<double> setBoundary,
            Action hold, Action resume, Action quit, double countInSeconds = 0d, Action countIn = null,
            Action<double, double, bool> jumpWithLeadIn = null, double? rangeStart = null)
        {
            _plan = plan;
            _rangeStart = rangeStart ?? plan.StartSeconds;
            MinimumSeconds = minimum;
            MaximumSeconds = maximum;
            _position = position;
            _jump = jump;
            _jumpWithLeadIn = plan.UseClipLeadIn ? jumpWithLeadIn : null;
            _setRate = setRate;
            _setBoundary = setBoundary;
            _hold = hold;
            _resume = resume;
            _quit = quit;
            _countInSeconds = countInSeconds;
            _countIn = countIn;
            _coversPasses = plan.Kind == PracticePlanKind.Clip;
        }

        public double MinimumSeconds { get; }
        public double MaximumSeconds { get; }
        public double PositionSeconds => Math.Clamp(_position(), MinimumSeconds, MaximumSeconds);
        public bool Paused { get; private set; }
        public bool Completed { get; private set; }
        public bool Resting => !_free && _sequence?.Phase == PracticePhase.Resting;
        /// <summary>Leaving a pause counts in before the take runs; nothing is judged meanwhile.</summary>
        public bool CountingIn => _countInLeft > 0d;
        private bool Transitioning => _transitioning;
        public bool Switching => Transitioning && !_firstPass;
        public float SwitchOpacity
        {
            get
            {
                if (!_transitioning) return 0f;
                if (_switchElapsed < COVER_SECONDS) return Ease(_switchElapsed / COVER_SECONDS);
                double reveal = _switchElapsed - COVER_SECONDS - HOLD_SECONDS;
                return reveal <= 0d ? 1f : Ease(1d - reveal / REVEAL_SECONDS);
            }
        }
        public bool IsPlaying => !_closed && !Paused && !Resting && !Completed && !CountingIn && !Transitioning;
        internal bool AtSegmentEnd => IsPlaying && _position() >= (_free ? MaximumSeconds : _sequence.EndSeconds);
        public double Rate => _rate;

        public void Restart()
        {
            if (_closed) return;
            Paused = false;
            _countInLeft = 0d;
            _transitioning = false;
            _firstPass = true;
            _free = false;
            _nextPassStart = null;
            double start = Math.Max(_rangeStart, MinimumSeconds);
            double end = Math.Min(_plan.EndSeconds ?? MaximumSeconds, MaximumSeconds);
            Completed = end <= start;
            if (Completed)
            {
                _hold();
                return;
            }

            _plan.Adaptive?.Progress.Reset();
            _sequence = new PracticeSequence(_plan.Template, start, end, repeat: _plan.Adaptive != null);
            _setBoundary(end);
            if (Resting) _jump(start, false);
            ApplyStep();
        }

        private void ApplyStep()
        {
            Completed = _sequence.Phase == PracticePhase.Completed;
            if (Completed || Resting)
            {
                _hold();
                return;
            }

            _passStart = _nextPassStart ?? _sequence.StartSeconds;
            _nextPassStart = null;
            if (!_coversPasses)
            {
                SetRate(_sequence.Speed);
                JumpToPass(true);
                return;
            }

            // The finished pass keeps its rate and picture until the cover hides them.
            _nextRate = _sequence.Speed;
            _hold();
            _transitioning = true;
            _cut = false;
            _switchElapsed = _firstPass ? COVER_SECONDS : 0d;
        }

        private void Cut()
        {
            _cut = true;
            _rate = _nextRate;
            _setRate(_rate);
            JumpToPass(false);
        }

        private void JumpToPass(bool playing)
        {
            if (_jumpWithLeadIn == null)
            {
                _jump(_passStart, playing);
                return;
            }

            // The clock plays the approach while the selected range still decides which notes are judged.
            double clockStart = Math.Max(MinimumSeconds, _passStart - CLIP_LEAD_IN_SECONDS * _rate);
            _jumpWithLeadIn(clockStart, _passStart, playing);
        }

        private static float Ease(double t)
        {
            t = Math.Clamp(t, 0d, 1d);
            return (float)(t * t * (3d - 2d * t));
        }

        private void BeginCountIn()
        {
            _firstPass = false;
            _countInLeft = _countInSeconds;
            _countIn?.Invoke();
        }

        public void SetRate(double speed)
        {
            if (_closed || !double.IsFinite(speed) || speed < PracticeStep.MIN_SPEED || speed > PracticeStep.MAX_SPEED) return;
            // Kept at full precision: the transport and the menu read this same value back (X-A7).
            _rate = speed;
            if (!_free && _sequence?.Phase == PracticePhase.Playing) _sequence.SetSpeed((float)speed);
            _setRate(_rate);
        }

        public void TogglePause()
        {
            if (_closed || Completed) return;
            Paused = !Paused;
            if (Resting) return;
            if (Paused)
            {
                // Holding again also cancels a count-in that was still running. A pause between
                // two passes lands on the next one's start, where the resume counts in.
                if (Transitioning)
                {
                    if (!_cut) Cut();
                    _transitioning = false;
                }
                _countInLeft = 0d;
                _hold();
            }
            else if (_countInSeconds > 0d) BeginCountIn();
            else _resume();
        }

        public void Seek(double chartSeconds)
        {
            if (_closed || (!Paused && !Completed) || !double.IsFinite(chartSeconds)) return;
            double target = Math.Clamp(chartSeconds, MinimumSeconds, MaximumSeconds);
            if (_free || Completed || target < _sequence.StartSeconds || target >= _sequence.EndSeconds)
            {
                _free = true;
                _setBoundary(MaximumSeconds);
                _nextPassStart = null;
            }
            else if (Resting)
            {
                // Keep the remaining silence. Only the next audible pass starts at the cursor.
                _nextPassStart = target;
            }
            Completed = false;
            Paused = true;
            _jump(target, false);
        }

        /// <returns>True when changing steps, so the caller does not judge the old frame.</returns>
        public bool Tick(double deltaSeconds)
        {
            if (_closed || Paused || Completed) return false;
            if (Transitioning)
            {
                if (deltaSeconds <= 0d) return false;
                double step = Math.Min(deltaSeconds, MAX_SWITCH_STEP_SECONDS);
                if (_switchElapsed < COVER_SECONDS)
                {
                    // Render one fully covered frame before cutting to the new pass.
                    _switchElapsed = Math.Min(COVER_SECONDS, _switchElapsed + step);
                    return false;
                }
                if (!_cut)
                {
                    // The hold starts after the cut's frame, so its cost stays under the cover.
                    Cut();
                    return false;
                }
                _switchElapsed += step;
                if (_switchElapsed < SWITCH_SECONDS) return false;
                _transitioning = false;
                _firstPass = false;
                _resume();
                return false;
            }
            if (CountingIn)
            {
                _countInLeft -= deltaSeconds;
                if (_countInLeft > 0d) return false;
                _countInLeft = 0d;
                _resume();
                return false;
            }
            if (_free)
            {
                if (_position() < MaximumSeconds) return false;
                Completed = true;
                _hold();
                return true;
            }

            if (_plan.Adaptive?.Progress.Finished == true)
            {
                Completed = true;
                _hold();
                return true;
            }
            if (!_sequence.Advance(_position(), deltaSeconds)) return false;
            if (_plan.Adaptive is { } adaptive) _sequence.SetSpeed((float)adaptive.Progress.Rate);
            ApplyStep();
            return true;
        }

        public void Quit()
        {
            if (_closed) return;
            _closed = true;
            _hold();
            _quit();
        }
    }
}
