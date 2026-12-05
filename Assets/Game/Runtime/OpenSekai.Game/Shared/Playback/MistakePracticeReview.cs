using OpenSekai.Shared.Scoring;

namespace OpenSekai.Shared.Playback
{
    /// <summary>Returns a completed practice comparison to the result that opened it.</summary>
    public sealed class MistakePracticeReview
    {
        public MistakePracticeReview(PlayResult original, MistakeSection section)
        {
            Original = original;
            Section = section;
        }

        public PlayResult Original { get; }
        public MistakeSection Section { get; }
        public MistakeStats? Practice { get; private set; }

        internal void Complete(MistakeStats? stats) => Practice = stats;
    }
}
