using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenSekai.MaterialPacks
{
    public sealed class CompanionStep
    {
        public string Motion { get; set; }
        public float Offset { get; set; }
        public int Loops { get; set; } = 1;
        public string Voice { get; set; }
        public float VoiceDelay { get; set; }

        internal bool Valid(MaterialCompanionAsset asset) =>
            Motion != null && Motion.EndsWith(".motion3.json", StringComparison.OrdinalIgnoreCase) &&
            asset.Files.ContainsKey(Motion) && Offset is >= 0 and < 60 && Loops is >= 1 and <= 32 &&
            Voice is null or "crew.start" or "crew.combo" or "crew.break" or "crew.low" &&
            VoiceDelay is >= 0 and <= 60 && (Voice != null || VoiceDelay == 0);
    }

    public sealed class CompanionTrigger
    {
        public int Stage { get; set; }
        public string When { get; set; }
        public float Value { get; set; }
        public int MaxPlays { get; set; } = 1;
        public int Priority { get; set; }
        public CompanionStep[] Steps { get; set; }

        internal bool Valid(MaterialCompanionAsset asset) =>
            (uint)Stage <= asset.IdleStages.Length && Priority is >= 0 and <= 100 &&
            MaxPlays is >= 1 and <= 32 && Value is >= 0 and <= 86400 &&
            Steps is { Length: > 0 and <= 16 } && Steps.All(s => s?.Valid(asset) == true) &&
            When switch
            {
                "sceneEnter" => Stage == 0 && Value == 0,
                "stageEnter" or "sceneExit" or "comboBreak" or "lifeLow" => Value == 0,
                "stageElapsed" or "songTime" => true,
                "songProgress" => Value <= 1,
                "combo" or "idleLoops" or "randomIdle" => Value >= 1 && Value == MathF.Floor(Value),
                _ => false
            };
    }

    // Rules are resolved once at load. The only frame inputs are clocks and gameplay events.
    public sealed class CompanionDirector
    {
        private sealed class Track
        {
            internal CompanionTrigger Rule { get; }
            internal float[] Lengths { get; }
            internal float Duration { get; }
            internal float Started { get; set; } = float.NegativeInfinity;
            internal int Count { get; set; }
            internal int LastVoice { get; set; } = -1;
            internal int Iteration { get; set; }
            internal int Interval { get; set; }

            internal Track(CompanionTrigger rule, Func<string, float> duration)
            {
                Rule = rule;
                Lengths = new float[rule.Steps.Length];
                for (int i = 0; i < Lengths.Length; i++)
                {
                    var step = rule.Steps[i];
                    float length = duration(step.Motion) - step.Offset;
                    if (!float.IsFinite(length) || length <= 0 || step.VoiceDelay >= length * step.Loops)
                        throw new ArgumentException(step.Motion);
                    Lengths[i] = length;
                    Duration += length * step.Loops;
                }
            }
        }

        private readonly Track[] _tracks;
        private readonly int _seed;
        private bool _synced;
        private float _song;
        private float _end;
        private int _combo;
        private bool _low;
        private int _stage = -1;
        private float _time;
        private bool _finished;

        public CompanionDirector(CompanionTrigger[] rules, Func<string, float> duration, int seed = 0)
        {
            _seed = seed;
            _tracks = rules.OrderByDescending(r => r.Priority).Select(r => new Track(r, duration)).ToArray();
        }

        public void Sync(float song, float end)
        {
            _synced = true;
            _song = song;
            _end = end;
        }

        public void Reset(int combo = 0)
        {
            _stage = -1;
            _combo = combo;
            _low = false;
            _finished = false;
            _synced = false;
            _song = 0;
        }

        private void Start(Track track)
        {
            if (track.Count >= track.Rule.MaxPlays || _time < track.Started + track.Duration) return;
            track.Started = _time;
            track.Count++;
            track.LastVoice = -1;
        }

        public void Combo(int value)
        {
            foreach (var track in _tracks)
            {
                var rule = track.Rule;
                if (rule.Stage != _stage) continue;
                if (rule.When == "comboBreak" && value < _combo ||
                    rule.When == "combo" && _combo < rule.Value && value >= rule.Value) Start(track);
            }
            _combo = value;
        }

        public void Life(bool low)
        {
            if (low && !_low)
                foreach (var track in _tracks)
                    if (track.Rule.Stage == _stage && track.Rule.When == "lifeLow") Start(track);
            _low = low;
        }

        // The return time is local to the selected clip, or the resumed idle loop.
        public (string Motion, float Time, string Voice) Sample(int stage, float elapsed, float loop, bool finished)
        {
            bool reset = stage != _stage || elapsed < _time;
            if (reset)
            {
                _finished = false;
                _stage = stage;
                foreach (var track in _tracks)
                {
                    track.Started = float.NegativeInfinity;
                    track.Count = 0;
                    track.LastVoice = -1;
                    track.Interval = 0;
                }
            }
            _time = elapsed;
            float resume = 0;
            Track selected = null;
            foreach (var track in _tracks)
            {
                var rule = track.Rule;
                if (rule.Stage != stage || finished != (rule.When == "sceneExit")) continue;
                float at = rule.When switch
                {
                    "sceneEnter" or "stageEnter" => 0,
                    "stageElapsed" => rule.Value,
                    "idleLoops" => loop * rule.Value,
                    "songTime" when _synced => elapsed + (rule.Value - _song),
                    "songProgress" when _synced && _end > 0 => elapsed + (rule.Value * _end - _song),
                    _ => float.PositiveInfinity
                };
                if (rule.When == "randomIdle" && loop > 0)
                {
                    int interval = (int)(elapsed / (loop * rule.Value));
                    if (interval > track.Interval)
                    {
                        track.Interval = interval;
                        // Use higher bits so consecutive loop boundaries do not simply alternate.
                        uint draw = unchecked((uint)(interval * 1103515245 + _seed));
                        if (((draw ^ (draw >> 13)) & 0x10000) != 0) Start(track);
                    }
                }
                else if (finished && !_finished) Start(track);
                else if (at >= 0 && elapsed >= at)
                {
                    int iteration = Math.Min(rule.MaxPlays - 1, (int)((elapsed - at) / track.Duration));
                    if (track.Iteration != iteration) track.LastVoice = -1;
                    track.Iteration = iteration;
                    track.Started = at + iteration * track.Duration;
                }
                float end = track.Started + track.Duration;
                if (elapsed >= end) resume = Math.Max(resume, end);
                else if (selected == null && elapsed >= track.Started) selected = track;
            }
            _finished = finished;
            if (selected == null) return (null, elapsed - resume, null);
            float local = elapsed - selected.Started;
            for (int i = 0; i < selected.Lengths.Length; i++)
            {
                var step = selected.Rule.Steps[i];
                float span = selected.Lengths[i] * step.Loops;
                if (local >= span) { local -= span; continue; }
                string voice = null;
                if (step.Voice != null && selected.LastVoice != i && local >= step.VoiceDelay)
                {
                    selected.LastVoice = i;
                    if (local - step.VoiceDelay < .5f) voice = step.Voice;
                }
                return (step.Motion, step.Offset + local % selected.Lengths[i], voice);
            }
            return (null, 0, null);
        }
    }
}
