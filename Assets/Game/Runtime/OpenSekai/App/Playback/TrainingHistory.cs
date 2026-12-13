using System.Collections.Generic;
using System.Linq;
using OpenSekai.App.Library;
using OpenSekai.Shared.Playback;

namespace OpenSekai.App.Playback
{
    internal static class TrainingHistory
    {
        internal static string Key(CustomMusicScorePlayHistoryRecord play) =>
            CustomMusicScorePlayHistoryStorage.SummaryKeyOf(play.ScoreKey);

        internal static IEnumerable<CustomMusicScorePlayHistoryRecord> Completed() =>
            PlayerProfileStore.Local.ReadHistory(0, int.MaxValue).Records.Where(p =>
                p.EndReason == PlayResultKind.Completed && p.AutoCount == 0 && p.TotalComboCount > 0 &&
                !string.IsNullOrEmpty(p.ScoreKey));
    }
}
