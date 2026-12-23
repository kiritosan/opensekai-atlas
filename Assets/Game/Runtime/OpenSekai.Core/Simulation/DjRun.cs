using System;
using System.Collections.Generic;

namespace OpenSekai.Shared.Live.Simulation
{
    // Lane Keys is the scratch deck, reachable from either side.
    public readonly struct DjCue
    {
        public double Start { get; }
        public double End { get; }
        public int Lane { get; }

        public DjCue(double start, double end, int lane)
        {
            Start = start;
            End = end;
            Lane = lane;
        }
    }

    public sealed class DjArrangement
    {
        private readonly double[] _available;
        private readonly double[] _fingers;
        private readonly bool _mirror;
        private readonly List<DjCue> _notes = new();
        public IReadOnlyList<DjCue> Notes => _notes;
        public int Keys { get; }

        public DjArrangement(int keys, bool mirror = false)
        {
            if (keys != 2 && keys != 4) throw new ArgumentOutOfRangeException(nameof(keys));
            Keys = keys;
            _mirror = mirror;
            _fingers = new double[keys];
            Array.Fill(_fingers, double.NegativeInfinity);
            _available = new double[keys + 1];
            Array.Fill(_available, double.NegativeInfinity);
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        // Input is sorted by head time. Preserve occupied holds, redistribute chords
        // to the nearest free key, thin only when all suitable keys are occupied.
        public void Add(double start, double end, double center, bool scratch)
        {
            if (!IsFinite(start) || !IsFinite(end) || !IsFinite(center)) return;
            if (_notes.Count > 0 && start < _notes[_notes.Count - 1].Start)
                throw new ArgumentException(nameof(start));
            if (end - start < .18) end = start;
            // The deck needs a real finger too. Allow time to lift before changing zones.
            int finger = 0;
            while (finger < Keys && _fingers[finger] > start) finger++;
            if (finger == Keys) return;
            int lane = Keys;
            if (!scratch || _available[lane] > start)
            {
                double target = (center + .5) * Keys / 12 - .5;
                double distance = double.PositiveInfinity;
                for (int i = 0; i < Keys; i++)
                {
                    if (_available[i] > start || Math.Abs(target - i) >= distance) continue;
                    lane = i;
                    distance = Math.Abs(target - i);
                }
                if (lane == Keys) return;
            }
            _available[lane] = end + (lane == Keys ? .16 : .09);
            _fingers[finger] = end + .09;
            if (_mirror && lane != Keys) lane = Keys - 1 - lane;
            _notes.Add(new DjCue(start, end, lane));
        }
    }

    public enum DjGrade { Pending, Holding, Perfect, Great, Good, Miss }

    public sealed class DjRun
    {
        private const double WINDOW = .125;
        private readonly IReadOnlyList<DjCue> _notes;
        private readonly DjGrade[] _grades;
        private readonly DjGrade[] _heads;
        private readonly int[] _counts = new int[6];
        private readonly double[] _lastPress = new double[5];
        private readonly int[] _timing;
        private int _points;
        public int Fast { get; private set; }
        public int Slow { get; private set; }
        public int LastTiming { get; private set; }
        public float Rate => Judged == 0 ? 0 : 10f * _points / Judged;
        private int _first;

        public int Judged { get; private set; }
        public int Combo { get; private set; }
        public int MaxCombo { get; private set; }
        public DjGrade LastStrike { get; private set; }
        public DjGrade Last { get; private set; }
        public int Score => _notes.Count == 0 ? 0 : (int)(1000000L * _points / (10L * _notes.Count));
        public int Count(DjGrade grade) => _counts[(int)grade];
        public DjGrade State(int index) => _grades[index];

        public DjRun(DjArrangement chart)
        {
            _notes = chart.Notes;
            _grades = new DjGrade[_notes.Count];
            _heads = new DjGrade[_notes.Count];
            _timing = new int[_notes.Count];
            Array.Fill(_lastPress, double.NegativeInfinity);
        }

        public bool Strike(int lane, double time)
        {
            if ((uint)lane >= (uint)_lastPress.Length || time - _lastPress[lane] < .035) return false;
            _lastPress[lane] = time;
            for (int i = _first; i < _notes.Count && _notes[i].Start <= time + WINDOW; i++)
            {
                var note = _notes[i];
                double error = Math.Abs(note.Start - time);
                if (note.Lane != lane) continue;
                if (_grades[i] == DjGrade.Holding && time < note.End) return false;
                if (_grades[i] != DjGrade.Pending || error > WINDOW) continue;
                _heads[i] = error <= .045 ? DjGrade.Perfect : error <= .085 ? DjGrade.Great : DjGrade.Good;
                _timing[i] = Math.Sign(time - note.Start);
                LastStrike = _heads[i];
                if (note.End > note.Start) _grades[i] = DjGrade.Holding;
                else Resolve(i, _heads[i]);
                return true;
            }
            return false;
        }

        // through[lane] is the last instant covered by a press or recent deck motion.
        public void Advance(double time, double[] through, bool auto)
        {
            for (int i = _first; i < _notes.Count && _notes[i].Start <= time; i++)
            {
                var note = _notes[i];
                if (_grades[i] == DjGrade.Pending)
                {
                    if (auto)
                    {
                        _heads[i] = DjGrade.Perfect;
                        _grades[i] = DjGrade.Holding;
                    }
                    else if (time > note.Start + WINDOW) Resolve(i, DjGrade.Miss);
                }
                if (_grades[i] != DjGrade.Holding) continue;
                if (!auto && through[note.Lane] + .065 < Math.Min(note.End, time))
                    Resolve(i, DjGrade.Miss);
                else if (time >= note.End) Resolve(i, _heads[i]);
            }
            while (_first < _notes.Count && _grades[_first] > DjGrade.Holding) _first++;
        }

        private void Resolve(int index, DjGrade grade)
        {
            LastTiming = grade == DjGrade.Miss ? 0 : _timing[index];
            if (LastTiming < 0) Fast++;
            if (LastTiming > 0) Slow++;
            _grades[index] = Last = grade;
            _counts[(int)grade]++;
            Judged++;
            _points += grade == DjGrade.Perfect ? 10 : grade == DjGrade.Great ? 8 : grade == DjGrade.Good ? 5 : 0;
            Combo = grade == DjGrade.Miss ? 0 : Combo + 1;
            MaxCombo = Math.Max(MaxCombo, Combo);
        }
    }
}
