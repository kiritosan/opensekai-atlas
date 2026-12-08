using OpenSekai.Shared.Scoring;

namespace OpenSekai.Shared.Playback
{
    /// <summary>Returns a completed practice comparison to the result that opened it.</summary>
    public sealed class MistakePracticeReview
    {
        public MistakePracticeReview(PlayResult original, MistakeSection section)
            : this(original, section, original.MistakeChartHash, null, section) { }

        public MistakePracticeReview(PlayResult original, MistakeSection section,
            string practiceChartHash, string practiceTitle, MistakeSection practiceSection)
        {
            Original = original;
            Section = section;
            PracticeChartHash = practiceChartHash;
            PracticeTitle = practiceTitle;
            PracticeSection = practiceSection;
        }

        public int? QueueIndex { get; init; }
        public int? GhostSectionIndex { get; init; }
        public PlayResult Original { get; }
        public MistakeSection Section { get; }
        public string PracticeChartHash { get; }
        public string PracticeTitle { get; }
        public MistakeSection PracticeSection { get; }
        public MistakeStats? Practice { get; private set; }

        internal void Complete(MistakeStats? stats) => Practice = stats;
    }
}
