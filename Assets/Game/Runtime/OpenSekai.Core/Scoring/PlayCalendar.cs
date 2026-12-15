using System;
using System.Collections.Generic;
using System.Linq;
using OpenSekai.Shared.Localization;

namespace OpenSekai.Shared.Scoring
{
    /// <summary>A chart worth coming back to: one played long ago, or one never played at all.</summary>
    public readonly struct RevisitPick
    {
        public string ScoreKey { get; }

        /// <summary>Game days since the last play; null when the chart was never played.</summary>
        public int? DaysAway { get; }

        public int BestScore { get; }

        public RevisitPick(string scoreKey, int? daysAway, int bestScore) =>
            (ScoreKey, DaysAway, BestScore) = (scoreKey, daysAway, bestScore);
    }

    /// <summary>
    /// The plays of the last <see cref="WEEKS"/> weeks laid out as a calendar: one column per week,
    /// Monday at the top, the current week last. Days are game days, which the play history already
    /// starts at 04:00 so a late session counts toward the evening it began in.
    /// </summary>
    public sealed class PlayCalendar
    {
        public const int WEEKS = 26;
        public const int DAYS = WEEKS * 7;
        public const int LEVELS = 5;
        public const int REVISIT_AFTER_DAYS = 14;

        private readonly int[] _counts;

        public DateTime Today { get; }

        /// <summary>Monday of the first column.</summary>
        public DateTime FirstDay { get; }

        public int TodayIndex { get; }
        public int Peak { get; }
        public int Plays { get; }
        public int ActiveDays { get; }
        public int CurrentStreak { get; }
        public int LongestStreak { get; }

        private PlayCalendar(DateTime today, int[] counts, int currentStreak, int longestStreak)
        {
            Today = today;
            FirstDay = today.AddDays(-Weekday(today) - (WEEKS - 1) * 7);
            TodayIndex = (int)(today - FirstDay).TotalDays;
            _counts = counts;
            Peak = counts.Max();
            Plays = counts.Sum();
            ActiveDays = counts.Count(count => count > 0);
            CurrentStreak = currentStreak;
            LongestStreak = longestStreak;
        }

        /// <summary>Monday is 0 and Sunday 6.</summary>
        public static int Weekday(DateTime day) => ((int)day.DayOfWeek + 6) % 7;

        public DateTime DayAt(int index) => FirstDay.AddDays(index);

        /// <summary>Plays on the day in cell <paramref name="index"/>; -1 for a day still to come.</summary>
        public int CountAt(int index) => index > TodayIndex ? -1 : _counts[index];

        /// <summary>0 for a day without plays, then 1 to 4 by the share of the busiest day; -1 for a day still to come.</summary>
        public int LevelAt(int index)
        {
            int count = CountAt(index);
            if (count <= 0) return count;
            return Math.Clamp((int)Math.Ceiling((LEVELS - 1) * (double)count / Peak), 1, LEVELS - 1);
        }

        public static PlayCalendar Build(IEnumerable<DateTime> playDays, DateTime today)
        {
            today = today.Date;
            DateTime first = today.AddDays(-Weekday(today) - (WEEKS - 1) * 7);
            var counts = new int[DAYS];
            var days = new SortedSet<DateTime>();
            foreach (DateTime played in playDays)
            {
                DateTime day = played.Date;
                if (day > today) continue;
                days.Add(day);
                int index = (int)(day - first).TotalDays;
                if (index >= 0) counts[index]++;
            }

            int longest = 0, run = 0;
            DateTime previous = DateTime.MinValue;
            foreach (DateTime day in days)
            {
                run = previous != DateTime.MinValue && (day - previous).TotalDays == 1 ? run + 1 : 1;
                longest = Math.Max(longest, run);
                previous = day;
            }

            // A streak stays alive through today until the day ends without a play.
            int current = 0;
            DateTime cursor = days.Contains(today) ? today : today.AddDays(-1);
            while (days.Contains(cursor))
            {
                current++;
                cursor = cursor.AddDays(-1);
            }
            return new PlayCalendar(today, counts, current, longest);
        }

        /// <summary>The game day indexes a rotation through the installed chart hashes.</summary>
        public static (string ScoreKey, bool PlayedToday) DailyChart(
            IEnumerable<(string ScoreKey, DateTime Day, int Score)> plays, IEnumerable<string> installed, DateTime today)
        {
            var keys = installed.Where(key => !string.IsNullOrEmpty(key)).Distinct(StringComparer.Ordinal)
                .OrderBy(key => key, StringComparer.Ordinal).ToArray();
            if (keys.Length == 0) return default;
            today = today.Date;
            string key = keys[today.Ticks / TimeSpan.TicksPerDay % keys.Length];
            return (key, plays.Any(play => play.ScoreKey == key && play.Day.Date == today));
        }

        /// <summary>
        /// Installed charts in the order they are worth replaying: the longest-unplayed first (once they
        /// have rested <see cref="REVISIT_AFTER_DAYS"/> days), then charts never played.
        /// </summary>
        public static IReadOnlyList<RevisitPick> Revisit(IEnumerable<(string ScoreKey, DateTime Day, int Score)> plays,
            IEnumerable<string> installed, DateTime today, int count)
        {
            today = today.Date;
            var last = new Dictionary<string, (DateTime Day, int Best)>(StringComparer.Ordinal);
            foreach (var play in plays)
            {
                if (string.IsNullOrEmpty(play.ScoreKey)) continue;
                last[play.ScoreKey] = last.TryGetValue(play.ScoreKey, out var seen)
                    ? (play.Day.Date > seen.Day ? play.Day.Date : seen.Day, Math.Max(seen.Best, play.Score))
                    : (play.Day.Date, play.Score);
            }

            var rested = new List<RevisitPick>();
            var fresh = new List<RevisitPick>();
            foreach (string key in installed.Where(key => !string.IsNullOrEmpty(key)).Distinct(StringComparer.Ordinal))
            {
                if (!last.TryGetValue(key, out var seen)) fresh.Add(new RevisitPick(key, null, 0));
                else if ((today - seen.Day).TotalDays >= REVISIT_AFTER_DAYS)
                    rested.Add(new RevisitPick(key, (int)(today - seen.Day).TotalDays, seen.Best));
            }
            return rested.OrderByDescending(pick => pick.DaysAway).ThenBy(pick => pick.ScoreKey, StringComparer.Ordinal)
                .Concat(fresh).Take(count).ToArray();
        }

        /// <summary>A one-line summary to paste into a chat.</summary>
        public string Share() =>
            L.T("Open Sekai Atlas 打歌足迹 · 近 {0} 周 {1} 局 · 活跃 {2} 天 · 连续 {3} 天 · 最长连续 {4} 天",
                WEEKS, Plays, ActiveDays, CurrentStreak, LongestStreak);
    }
}
