using System;

namespace OpenSekai.Shared.Scoring
{
    public readonly struct GhostSection
    {
        internal GhostSection(long startMs, long endMs, int gained, int opponentGained, bool tookLead, bool lostLead)
        {
            StartMs = startMs;
            EndMs = endMs;
            Gained = gained;
            OpponentGained = opponentGained;
            TookLead = tookLead;
            LostLead = lostLead;
        }

        public long StartMs { get; }
        public long EndMs { get; }
        public int Gained { get; }
        public int OpponentGained { get; }
        public int Delta => Gained - OpponentGained;
        public bool TookLead { get; }
        public bool LostLead { get; }
    }

    public sealed class GhostReplay
    {
        public const int INTERVAL_MS = 500;
        public const int MAX_SAMPLES = 14401;
        public const int SECTION_MS = 8000;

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

        /// <summary>Groups score gains and lead changes on the replay's audio clock.</summary>
        public GhostSection[] CompareSections(GhostReplay opponent)
        {
            if (opponent == null || !Matches(opponent.ChartKey, opponent.RulesVersion))
                throw new ArgumentException("Replays are for different charts or rules.", nameof(opponent));

            const int FRAMES_PER_SECTION = SECTION_MS / INTERVAL_MS;
            int lastFrame = Math.Max(Scores.Count, opponent.Scores.Count) - 1;
            var sections = new GhostSection[(lastFrame + FRAMES_PER_SECTION - 1) / FRAMES_PER_SECTION];
            int previousScore = 0;
            int previousOpponent = 0;
            int leader = 0;
            int frame = 0;
            for (int i = 0; i < sections.Length; i++)
            {
                int first = i * FRAMES_PER_SECTION;
                int last = Math.Min(lastFrame, first + FRAMES_PER_SECTION);
                bool tookLead = false;
                bool lostLead = false;
                for (; frame <= last; frame++)
                {
                    long time = (long)frame * INTERVAL_MS;
                    int direction = Math.Sign(At(time).Score - opponent.At(time).Score);
                    if (direction == 0) continue;
                    tookLead |= direction > 0 && leader < 0;
                    lostLead |= direction < 0 && leader > 0;
                    leader = direction;
                }

                long end = (long)last * INTERVAL_MS;
                int score = At(end).Score;
                int other = opponent.At(end).Score;
                sections[i] = new GhostSection((long)first * INTERVAL_MS, end,
                    score - previousScore, other - previousOpponent, tookLead, lostLead);
                previousScore = score;
                previousOpponent = other;
            }
            return sections;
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
