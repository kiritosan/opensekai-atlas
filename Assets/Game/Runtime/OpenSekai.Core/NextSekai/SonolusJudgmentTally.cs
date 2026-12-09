using System;
using OpenSekai.Shared.Scoring;
using Sekai;
using Sekai.Core.Live;

namespace OpenSekai.NextSekai
{
    public struct SonolusTallyOptions
    {
        public int? InitialLife { get; set; }
        public bool UseCustomDamage { get; set; }
        public int DamagePerfect { get; set; }
        public int DamageGreat { get; set; }
        public int DamageGood { get; set; }
        public int DamageMiss { get; set; }
        public bool StopOnLifeZero { get; set; }
        public bool DeathMode { get; set; }
        public bool PerfectMode { get; set; }
        public bool IsPractice { get; set; }

        /// <summary>
        /// An autoplay run's notes keep the combo, as ScoreLogic does in the fake-Perfect autoplay mode
        /// (LiveSettingData.UsesAutoFakePerfectMode). Off, autoplay breaks the combo on every note, as ScoreLogic's
        /// default autoplay mode does (NoteResult.Auto is below Great).
        /// </summary>
        public bool AutoKeepsCombo { get; set; }

        /// <summary>The chart's rank thresholds (ScoreGauge.Create of its play-level score), as ScoreLogic uses; null for the standard ones.</summary>
        public ScoreGauge Gauge { get; set; }
    }

    /// <summary>
    /// Scores a dynamic-stage run by the project's rules from the judgments the engine records. Every level
    /// entity whose archetype takes input is one scored note; when it despawns, its EntityInput judgment
    /// (1 Perfect, 2 Great, 3 Good, 0 Miss) is counted in despawn order, with the same cumulative split of
    /// 1,000,000 the original engine uses (ScoreLogic): note i of n is worth
    /// round(1e6 (i + 1) / n) - round(1e6 i / n) at Perfect, 85 % at Great and 50 % at Good, rounded half to even
    /// in single precision like Mathf.RoundToInt. Combo and rank follow ScoreLogic too: Perfect and Great keep the
    /// combo, an autoplay note breaks it unless <see cref="SonolusTallyOptions.AutoKeepsCombo"/>, and the rank uses
    /// the chart's <see cref="SonolusTallyOptions.Gauge"/>. A note the engine never despawns is counted as a Miss
    /// when the run ends early (<see cref="Close"/>), so the four counts always add up to the note count.
    /// </summary>
    public sealed class SonolusJudgmentTally
    {
        public const int JUDGMENT_MISS = 0;
        public const int JUDGMENT_PERFECT = 1;
        public const int JUDGMENT_GREAT = 2;
        public const int JUDGMENT_GOOD = 3;

        private const int MAXIMUM_SCORE = ScoreGauge.MAXIMUM_SCORE;
        private const int DEFAULT_LIFE = 1000;
        private const int DAMAGE_NOTE_PENALTY = 40;
        private const int DAMAGE_REFERENCE_NOTE_COUNT = 1000;
        private const int STANDARD_MISS_DAMAGE = 20;
        private const int MAX_STANDARD_NOTE_DAMAGE = 500;

        private readonly SonolusPlayRuntime _runtime;
        private readonly bool _auto;
        private readonly SonolusTallyOptions _options;
        private readonly ScoreGauge _gauge;
        private readonly bool[] _isDamageArchetype;
        private readonly int[] _pending;
        private int _pendingCount;
        private int _scored;
        private LiveScore _score;

        /// <param name="auto">An autoplay run: its Perfect judgments count as auto, as ScoreLogic counts NoteResult.Auto,
        /// so the result shows them as autoplay and the run earns no clear award; they break the combo unless
        /// <see cref="SonolusTallyOptions.AutoKeepsCombo"/>.</param>
        public SonolusJudgmentTally(SonolusPlayRuntime runtime, bool auto = false,
            SonolusTallyOptions options = default, double endExclusiveTime = double.PositiveInfinity)
        {
            _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            _auto = auto;
            _options = options;
            _gauge = options.Gauge ?? ScoreGauge.Standard;
            var archetypes = runtime.Engine.Archetypes;
            _isDamageArchetype = new bool[archetypes.Count];
            for (int a = 0; a < archetypes.Count; a++)
                _isDamageArchetype[a] = SonolusLevel.IsDamageArchetype(archetypes[a].Name);

            int totalCombo = 0;
            _pending = new int[runtime.LevelEntityCount];
            for (int e = 0; e < runtime.LevelEntityCount; e++)
            {
                if (!archetypes[runtime.ArchetypeOf(e)].HasInput) continue;
                totalCombo++;
                if (runtime.StateOf(e) == SonolusPlayRuntime.STATE_DESPAWNED) continue;
                if (!double.IsPositiveInfinity(endExclusiveTime)
                    && runtime.EntityData(e, SonolusAutoplay.NOTE_TARGET_TIME) >= endExclusiveTime)
                {
                    continue;
                }

                _pending[_pendingCount++] = e;
            }

            _score.totalComboCount = totalCombo;
            _score.life = options.InitialLife ?? DEFAULT_LIFE;
            _score.rank = ScoreRank.D;
        }

        /// <summary>Rebinds a tally onto a rebuilt runtime while preserving prior score, combo, life and counts.</summary>
        public SonolusJudgmentTally(SonolusPlayRuntime runtime, SonolusJudgmentTally previous,
            double endExclusiveTime = double.PositiveInfinity)
        {
            _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            if (previous == null) throw new ArgumentNullException(nameof(previous));
            _auto = previous._auto;
            _options = previous._options;
            _gauge = previous._gauge;
            _score = previous._score;
            _scored = previous._scored;
            ComboBroken = previous.ComboBroken;
            PerfectBroken = previous.PerfectBroken;
            Stopped = previous.Stopped;

            var archetypes = runtime.Engine.Archetypes;
            _isDamageArchetype = new bool[archetypes.Count];
            for (int a = 0; a < archetypes.Count; a++)
                _isDamageArchetype[a] = SonolusLevel.IsDamageArchetype(archetypes[a].Name);

            _pending = new int[runtime.LevelEntityCount];
            for (int e = 0; e < runtime.LevelEntityCount; e++)
            {
                if (!archetypes[runtime.ArchetypeOf(e)].HasInput) continue;
                if (runtime.StateOf(e) == SonolusPlayRuntime.STATE_DESPAWNED) continue;
                if (!double.IsPositiveInfinity(endExclusiveTime)
                    && runtime.EntityData(e, SonolusAutoplay.NOTE_TARGET_TIME) >= endExclusiveTime)
                {
                    continue;
                }

                _pending[_pendingCount++] = e;
            }
        }

        public LiveScore Score => _score;

        public bool ComboBroken { get; private set; }
        public bool PerfectBroken { get; private set; }
        public bool LifeZero => _score.life <= 0;
        public bool Stopped { get; private set; }

        /// <summary>
        /// Raised for each note as it is counted, in despawn order, with its judgment (<see cref="JUDGMENT_PERFECT"/>
        /// and the rest) and the points it added; <see cref="Score"/> already includes it.
        /// </summary>
        public event Action<int, int> Judged;

        /// <summary>Raised when <see cref="Score"/>'s life changes.</summary>
        public event Action<int> LifeChanged;

        public int NoteCount => _score.totalComboCount;

        /// <summary>Notes not yet judged.</summary>
        public int Remaining => _pendingCount;

        /// <summary>Counts the notes that despawned since the last call. Call after each step; allocates nothing.</summary>
        public void Update()
        {
            int kept = 0;
            for (int i = 0; i < _pendingCount; i++)
            {
                int entity = _pending[i];
                if (_runtime.StateOf(entity) != SonolusPlayRuntime.STATE_DESPAWNED)
                {
                    _pending[kept++] = entity;
                    continue;
                }

                if (!Stopped) Add(entity, (int)_runtime.EntityInput(entity, 0));
            }

            _pendingCount = kept;
        }

        /// <summary>
        /// Ends the run with notes still unjudged (the engine never despawned them, and the host gave up waiting):
        /// each one is counted as a Miss, in level order, with its damage and <see cref="Judged"/>, so the counts add
        /// up to <see cref="NoteCount"/> and the score is not short without a Miss to show for it. A run already
        /// <see cref="Stopped"/> counts nothing more, as <see cref="Update"/> does. Idempotent; allocates nothing.
        /// </summary>
        public void Close()
        {
            int count = _pendingCount;
            _pendingCount = 0;
            if (Stopped) return;
            // A Miss here can stop the run (death or Perfect mode); the rest are still counted.
            for (int i = 0; i < count; i++) Add(_pending[i], JUDGMENT_MISS);
        }

        /// <summary>Drains remaining life to zero (e.g. a no-pause course lost to leaving the screen).</summary>
        public void DrainLife()
        {
            if (_score.life == 0) return;
            _score.life = 0;
            RaiseLifeChanged(0);
        }

        private void Add(int entity, int judgment)
        {
            int before = _score.totalScore;
            int baseScore = Cumulative(_scored + 1) - Cumulative(_scored);
            _scored++;
            switch (judgment)
            {
                case JUDGMENT_PERFECT:
                    if (_auto) _score.autoCount++;
                    else _score.perfectCount++;
                    _score.totalScore += baseScore;
                    break;
                case JUDGMENT_GREAT:
                    _score.greatCount++;
                    _score.totalScore += (int)Math.Round(baseScore * 0.85f);
                    break;
                case JUDGMENT_GOOD:
                    _score.goodCount++;
                    _score.totalScore += (int)Math.Round(baseScore * 0.5f);
                    break;
                default:
                    _score.missCount++;
                    break;
            }

            // Perfect and Great keep the combo, as in ScoreLogic.UpdateCombo; an autoplay Perfect is NoteResult.Auto
            // there, which is below Great and keeps the combo only in the fake-Perfect autoplay mode.
            bool keeps = judgment == JUDGMENT_PERFECT ? !_auto || _options.AutoKeepsCombo : judgment == JUDGMENT_GREAT;
            _score.combo = keeps ? _score.combo + 1 : 0;
            if (_score.combo > _score.maxCombo) _score.maxCombo = _score.combo;
            _score.rank = _gauge.RankOf(_score.totalScore);

            ApplyDamage(entity, judgment);

            if (!_options.IsPractice)
            {
                if (_options.DeathMode && _score.combo == 0)
                {
                    ComboBroken = true;
                    Stopped = true;
                }

                if (_options.PerfectMode && !_auto && judgment != JUDGMENT_PERFECT)
                {
                    PerfectBroken = true;
                    Stopped = true;
                }

                if (_options.StopOnLifeZero && _score.life <= 0)
                {
                    Stopped = true;
                }
            }

            RaiseJudged(judgment, _score.totalScore - before);
        }

        private void ApplyDamage(int entity, int judgment)
        {
            bool isDamage = _isDamageArchetype[_runtime.ArchetypeOf(entity)];
            int cost = 0;
            if (_options.UseCustomDamage)
            {
                if (!isDamage || judgment == JUDGMENT_MISS)
                {
                    cost = judgment switch
                    {
                        JUDGMENT_PERFECT => _options.DamagePerfect,
                        JUDGMENT_GREAT => _options.DamageGreat,
                        JUDGMENT_GOOD => _options.DamageGood,
                        _ => _options.DamageMiss,
                    };
                }
            }
            else if (isDamage)
            {
                if (judgment == JUDGMENT_MISS) cost = DAMAGE_NOTE_PENALTY;
            }
            else if (judgment == JUDGMENT_MISS && _score.totalComboCount > 0)
            {
                cost = Math.Min(MAX_STANDARD_NOTE_DAMAGE,
                    (int)Math.Ceiling((double)STANDARD_MISS_DAMAGE * DAMAGE_REFERENCE_NOTE_COUNT / _score.totalComboCount));
            }

            if (cost <= 0) return;
            int life = Math.Max(0, _score.life - cost);
            if (life == _score.life) return;
            _score.life = life;
            RaiseLifeChanged(life);
        }

        private void RaiseJudged(int judgment, int points) => Judged?.Invoke(judgment, points);

        private void RaiseLifeChanged(int life) => LifeChanged?.Invoke(life);

        private int Cumulative(int count) =>
            _score.totalComboCount <= 0
                ? 0
                : (int)(((long)MAXIMUM_SCORE * count + _score.totalComboCount / 2) / _score.totalComboCount);
    }
}
