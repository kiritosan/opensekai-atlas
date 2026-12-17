using System;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Scoring;
using Sekai;
using Sekai.Core.Live;
using UnityEngine;

namespace OpenSekai.Shared.Playback
{
    /// <summary>Why the live session ended. LoadError never reaches the live scene: PlayService
    /// reports it before the transition, so it is not part of this enum.</summary>
    public enum PlayResultKind
    {
        Completed,
        Failed,
        Retired,
        /// <summary>The session never started (missing package, bad chart, missing audio).</summary>
        LoadError
    }

    /// <summary>Single immutable snapshot of one finished session, shared by the result panel and
    /// (later) history writing. It owns no Unity objects and holds no mutable note state.</summary>
    public sealed class PlayResult
    {
        public PlayResultKind Kind { get; }
        public bool IsAuto { get; }
        public string PackageDirectory { get; }
        public string Title { get; }
        public int PlayLevel { get; }
        public string Difficulty { get; }
        public int Score { get; }
        public int MaxCombo { get; }
        public int TotalCombo { get; }
        public ScoreRank Rank { get; }
        public int Life { get; }
        public ClearAward Award { get; }
        public RankingSettlement Settlement { get; }
        public int Perfect { get; }
        public int Great { get; }
        public int Good { get; }
        public int Bad { get; }
        public int Miss { get; }
        public int AutoCount { get; }

        /// <summary>Flicks swiped the wrong way, which a PERFECT's timing could not save from GREAT (the FLICK MISS caption).</summary>
        public int WrongFlicks { get; }

        /// <summary>Flick notes the chart has; 0 means there was nothing to swipe the wrong way.</summary>
        public int FlickNotes { get; }
        public bool IsAllPerfect => Award == ClearAward.AllPerfect;

        /// <summary>Played as 练习 (a full-song practice).</summary>
        public bool IsPractice { get; private set; }

        /// <summary>Played with 无变速: the chart's speed changes left out.</summary>
        public bool ConstantScroll { get; private set; }

        /// <summary>Played with 死亡: a broken combo fails the song.</summary>
        public bool DeathMode { get; private set; }

        /// <summary>Played with 完美: anything below PERFECT starts the song over.</summary>
        public bool PerfectMode { get; private set; }

        /// <summary>Records the 游玩模式 the run was played with, besides 自动.</summary>
        public PlayResult WithModes(bool practice, bool constantScroll, bool death, bool perfect)
        {
            IsPractice = practice;
            ConstantScroll = constantScroll;
            DeathMode = death;
            PerfectMode = perfect;
            return this;
        }

        /// <summary>
        /// Played on the Next SEKAI engine. Its runs are written to the history like any other; only a run whose
        /// recording failed comes back without a settlement, and the result page shows that one as not recorded.
        /// </summary>
        public bool IsNextSekaiEngine { get; private set; }

        public PlayResult AsNextSekaiEngine()
        {
            IsNextSekaiEngine = true;
            return this;
        }

        /// <summary>The lowest playback rate the run went through; 1 for a run at normal speed.</summary>
        public double RateLow { get; private set; } = 1d;

        /// <summary>The highest playback rate the run went through; 1 for a run at normal speed.</summary>
        public double RateHigh { get; private set; } = 1d;

        /// <summary>Whether the judgement windows scaled with the rate.</summary>
        public bool JudgmentFollowsRate { get; private set; }

        /// <summary>True when any part of the run was not played at 1x.</summary>
        public bool HasRate => Math.Abs(RateLow - 1d) > 0.0005d || Math.Abs(RateHigh - 1d) > 0.0005d;

        /// <summary>Records the rates the run went through (practice can change it while it plays).</summary>
        public PlayResult WithRate(double low, double high, bool judgmentFollows)
        {
            RateLow = Math.Min(low, high);
            RateHigh = Math.Max(low, high);
            JudgmentFollowsRate = judgmentFollows;
            return this;
        }

        /// <summary>The offsets of the run's hits, for the result page's timing view; empty for autoplay and a load error.</summary>
        public HitTimingSummary Timing { get; private set; } = HitTimingSummary.Empty;

        /// <summary>Records what the run's hits say about the player's timing.</summary>
        public PlayResult WithTiming(HitTimingSummary timing)
        {
            Timing = timing ?? HitTimingSummary.Empty;
            return this;
        }

        public MistakeTimeline Mistakes { get; private set; }
        public string MistakeChartHash { get; private set; }
        public MistakePracticeReview LastMistakePractice { get; private set; }
        private MistakeStats?[] _mistakeQueueResults;

        public MistakeStats? MistakeQueueResult(int index) => _mistakeQueueResults?[index];

        public int NextMistakeQueueIndex
        {
            get
            {
                for (int i = 0; i < (Mistakes?.Sections.Count ?? 0); i++)
                    if (!MistakeQueueResult(i).HasValue) return i;
                return -1;
            }
        }
        public GhostReplay GhostReplay { get; private set; }
        public GhostReplay GhostOpponent { get; private set; }
        public double GhostAudioTimeAtChartZero { get; private set; }

        internal PlayResult WithGhost(GhostReplay replay, GhostReplay opponent, double audioTimeAtChartZero = 0d)
        {
            GhostReplay = replay;
            GhostOpponent = opponent;
            GhostAudioTimeAtChartZero = audioTimeAtChartZero;
            return this;
        }

        internal PlayResult WithMistakes(MistakeTimeline mistakes, string chartHash)
        {
            Mistakes = mistakes;
            MistakeChartHash = chartHash;
            return this;
        }

        internal PlayResult WithMistakePractice(MistakePracticeReview review)
        {
            LastMistakePractice = review;
            if (review.QueueIndex is int index && review.Practice is MistakeStats stats)
            {
                _mistakeQueueResults ??= new MistakeStats?[Mistakes.Sections.Count];
                _mistakeQueueResults[index] = stats;
            }
            return this;
        }

        /// <summary>User-facing failure text; only set for <see cref="PlayResultKind.LoadError"/>.</summary>
        public string Message { get; }

        /// <summary>True when no score was produced (load error), so the panel hides score details.</summary>
        public bool HasScore => Kind != PlayResultKind.LoadError;

        /// <summary>True only for a finished manual run with every note in the Perfect window.</summary>
        public bool IsAllPerfectClear => Award == ClearAward.AllPerfect;

        public string KindText
        {
            get
            {
                switch (Kind)
                {
                    case PlayResultKind.Completed: return !IsAuto && Life > 0 ? L.T("通关") : L.T("完成");
                    case PlayResultKind.Retired: return L.T("中途退出");
                    case PlayResultKind.LoadError: return L.T("加载失败");
                    default: return L.T("失败");
                }
            }
        }

        public PlayResult(
            PlayResultKind kind,
            bool isAuto,
            string packageDirectory,
            string title,
            int playLevel,
            LiveScore score,
            string message = null, RankingSettlement settlement = null, string difficulty = null)
        {
            Kind = kind;
            IsAuto = isAuto;
            PackageDirectory = packageDirectory ?? string.Empty;
            Title = string.IsNullOrWhiteSpace(title) ? L.T("未命名曲目") : title;
            PlayLevel = playLevel;
            Difficulty = difficulty ?? string.Empty;
            Message = message ?? string.Empty;
            Score = score.totalScore;
            MaxCombo = score.maxCombo;
            TotalCombo = score.totalComboCount;
            Rank = score.rank;
            Life = score.life;
            Award = RankingRules.Award(kind, isAuto, score);
            Settlement = settlement;
            Perfect = score.perfectCount;
            Great = score.greatCount;
            Good = score.goodCount;
            Bad = score.badCount;
            Miss = score.missCount;
            AutoCount = score.autoCount;
            WrongFlicks = score.flickCount;
            FlickNotes = score.flickJudgments;
        }

        public static PlayResult FromLoadError(string title, bool isAuto, string packageDirectory, string message)
        {
            return new PlayResult(PlayResultKind.LoadError, isAuto, packageDirectory, title, 0, default, message);
        }

        public static PlayResult FromBootData(Sekai.FreeLiveBootData boot, PlayResultKind kind, LiveScore score,
            RankingSettlement settlement = null)
        {
            if (boot == null)
            {
                return new PlayResult(kind, false, string.Empty, null, 0, score);
            }

            string title = boot.CustomMusicScoreTitle;
            if (string.IsNullOrWhiteSpace(title) && boot.MusicData != null && boot.MusicData.Music != null)
            {
                title = boot.MusicData.Music.title;
            }

            return new PlayResult(
                kind,
                boot.IsAuto,
                boot.CustomMusicScorePath,
                title,
                boot.MusicData != null ? boot.MusicData.PlayLevel : 0,
                score, settlement: settlement, difficulty: boot.MusicData?.DifficultyString)
                .WithModes(boot.Practice != null, boot.ConstantScroll, boot.Death, boot.Perfect);
        }
    }

    /// <summary>
    /// One-slot handoff from the live scene (which is about to unload) to the library scene.
    /// The library consumes it on start; nothing here survives more than one scene transition.
    /// </summary>
    public static class PlayResultHandoff
    {
        public static PlayResult Pending { get; private set; }

        public static void Publish(PlayResult result)
        {
            Pending = result;
        }

        public static PlayResult Take()
        {
            PlayResult current = Pending;
            Pending = null;
            return current;
        }

        public static void Clear()
        {
            Pending = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForNewRun()
        {
            Pending = null;
        }
    }
}
