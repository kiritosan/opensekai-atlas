using System;
using UnityEngine;
using OpenSekai.Shared.Scoring;

namespace OpenSekai.Shared.Playback
{
    /// <summary>What a practice is for; it decides how the live pauses, moves between passes and ends.</summary>
    public enum PracticePlanKind
    {
        /// <summary>Free practice: its own pause controls, with seeking and rates.</summary>
        Practice,

        /// <summary>
        /// A saved clip played as written: the ordinary pause menu, a covered transition before every pass,
        /// and the whole clip again once its last pass is done.
        /// </summary>
        Clip,

        /// <summary>Choosing a clip's range on the chart: held from the start and never played.</summary>
        Pick
    }

    /// <summary>A reusable sequence applied to one interval, in chart seconds (before the BGM offset).</summary>
    public sealed class PracticePlan
    {
        public PracticePlan(double startSeconds, double? endSeconds, PracticeTemplate template,
            Action<Transform, IPracticeControls> createControls, bool speedFollows = true, bool judgmentFollows = true, bool recordResult = false,
            PracticePlanKind kind = PracticePlanKind.Practice)
        {
            Kind = kind;
            if (double.IsInfinity(startSeconds) || double.IsNaN(startSeconds))
                throw new ArgumentOutOfRangeException(nameof(startSeconds));
            if (endSeconds.HasValue && (double.IsInfinity(endSeconds.Value) || !(endSeconds > startSeconds)))
                throw new ArgumentOutOfRangeException(nameof(endSeconds));
            RecordResult = recordResult;
            SpeedFollows = speedFollows;
            JudgmentFollows = judgmentFollows;
            StartSeconds = startSeconds;
            EndSeconds = endSeconds;
            Template = template ?? throw new ArgumentNullException(nameof(template));
            CreateControls = createControls ?? throw new ArgumentNullException(nameof(createControls));
        }

        public PracticePlanKind Kind { get; }
        public bool UseClipLeadIn { get; init; }
        public bool RecordResult { get; }
        public bool SpeedFollows { get; }
        public bool JudgmentFollows { get; }
        public double StartSeconds { get; }
        public double? EndSeconds { get; }
        public PracticeTemplate Template { get; }
        public Action<Transform, IPracticeControls> CreateControls { get; }
        public AdaptiveClip Adaptive { get; init; }
        public MistakePracticeReview Review { get; init; }
    }

    public sealed class AdaptiveClip
    {
        public string Chart { get; init; }
        public MistakeSection Target { get; init; }
        public int Expected { get; init; }
        public AdaptivePractice Progress { get; } = new();
        public Action<AdaptivePractice> OnExit { get; init; }
    }

    public interface IPracticeControls
    {
        double PositionSeconds { get; }
        double MinimumSeconds { get; }
        double MaximumSeconds { get; }
        double Rate { get; }
        bool Paused { get; }
        bool Resting { get; }

        /// <summary>True for the moment between two passes of a clip, before the next one's count-in.</summary>
        bool Switching { get; }
        /// <summary>Opacity of the clip cover, including the reveal before the first pass.</summary>
        float SwitchOpacity { get; }
        bool Completed { get; }
        void SetRate(double speed);
        void Seek(double chartSeconds);
        void TogglePause();
        void Restart();
        void Quit();
    }
}
