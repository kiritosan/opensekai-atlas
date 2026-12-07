using System;

namespace OpenSekai.Shared.Scoring
{
    public sealed class GhostReplay
    {
        public const int INTERVAL_MS = 500;
        public const int MAX_SAMPLES = 14401;

        public GhostReplay(string chartKey, int rulesVersion, int[] scores, int[] combos)
        {
            if (!IsChartKeyValid(chartKey))
                throw new ArgumentException("Invalid chart key.", nameof(chartKey));
            if (rulesVersion < 1 || scores == null || combos == null || scores.Length != combos.Length
                || scores.Length < 2 || scores.Length > MAX_SAMPLES)
                throw new ArgumentException("Invalid replay length or version.");
            int previous = 0;
            for (int i = 0; i < scores.Length; i++)
            {
                if (scores[i] < previous || scores[i] > 1000000 || combos[i] < 0 || combos[i] > 1000000)
                    throw new ArgumentException("Invalid replay samples.");
                previous = scores[i];
            }
            ChartKey = chartKey.ToLowerInvariant();
            RulesVersion = rulesVersion;
            Scores = Array.AsReadOnly((int[])scores.Clone());
            Combos = Array.AsReadOnly((int[])combos.Clone());
        }

        public string ChartKey { get; }
        public int RulesVersion { get; }
        public System.Collections.Generic.IReadOnlyList<int> Scores { get; }
        public System.Collections.Generic.IReadOnlyList<int> Combos { get; }
        public int FinalScore => Scores[Scores.Count - 1];

        internal static bool IsChartKeyValid(string chartKey)
        {
            if (chartKey?.Length != 64) return false;
            foreach (char value in chartKey)
                if (!Uri.IsHexDigit(value)) return false;
            return true;
        }

        public bool Matches(string chartKey, int rulesVersion) =>
            RulesVersion == rulesVersion && string.Equals(ChartKey, chartKey, StringComparison.OrdinalIgnoreCase);

        public (int Score, int Combo) At(long milliseconds)
        {
            if (milliseconds < 0) return default;
            int index = (int)Math.Min(milliseconds / INTERVAL_MS, Scores.Count - 1);
            return (Scores[index], Combos[index]);
        }

        public (int FinalDelta, long? OvertakeMs, int PeakLead, int PeakDeficit) Compare(GhostReplay opponent)
        {
            if (opponent == null || !Matches(opponent.ChartKey, opponent.RulesVersion))
                throw new ArgumentException("Replays are for different charts or rules.", nameof(opponent));
            int lead = 0;
            int deficit = 0;
            int previous = 0;
            long? overtake = null;
            for (int frame = 0; frame < Math.Max(Scores.Count, opponent.Scores.Count); frame++)
            {
                long time = (long)frame * INTERVAL_MS;
                int delta = At(time).Score - opponent.At(time).Score;
                if (delta > 0 && previous <= 0) overtake = time;
                lead = Math.Max(lead, delta);
                deficit = Math.Min(deficit, delta);
                previous = delta;
            }
            return (FinalScore - opponent.FinalScore, overtake, lead, deficit);
        }
    }

    public sealed class GhostRecorder
    {
        private readonly int[] _scores;
        private readonly int[] _combos;
        private int _count;
        private int _lastScore;
        private int _lastCombo;

        public GhostRecorder(long expectedEndMs)
        {
            int capacity = (int)Math.Clamp(expectedEndMs / GhostReplay.INTERVAL_MS + 2, 2, GhostReplay.MAX_SAMPLES);
            _scores = new int[capacity];
            _combos = new int[capacity];
        }

        public void Record(long elapsedMs, int score, int combo)
        {
            if (elapsedMs < 0) return;
            int index = (int)Math.Min(elapsedMs / GhostReplay.INTERVAL_MS, _scores.Length - 1);
            if (index >= _count)
            {
                while (_count < index)
                {
                    _scores[_count] = _lastScore;
                    _combos[_count++] = _lastCombo;
                }
                _scores[_count] = score;
                _combos[_count++] = combo;
            }
            _lastScore = score;
            _lastCombo = combo;
        }

        public GhostReplay Finish(long elapsedMs, int score, int combo, string chartKey, int rulesVersion)
        {
            if (!GhostReplay.IsChartKeyValid(chartKey) || elapsedMs < 0 || elapsedMs / GhostReplay.INTERVAL_MS >= _scores.Length)
                return null;
            Record(elapsedMs, score, combo);
            int last = Math.Max(1, _count - 1);
            _scores[last] = score;
            _combos[last] = combo;
            return new GhostReplay(chartKey, rulesVersion, _scores.AsSpan(0, last + 1).ToArray(),
                _combos.AsSpan(0, last + 1).ToArray());
        }
    }
}
