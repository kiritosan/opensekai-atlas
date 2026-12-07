using System;
using System.Linq;
using NUnit.Framework;
using OpenSekai.Shared.Scoring;

namespace OpenSekai.Tests.Core
{
    public sealed class PlayCalendarTests
    {
        private static readonly DateTime _today = new DateTime(2026, 12, 6);

        [Test]
        public void GridEndsOnTheCurrentWeekWithMondayOnTop()
        {
            var calendar = PlayCalendar.Build(Array.Empty<DateTime>(), _today);

            Assert.That(calendar.FirstDay.DayOfWeek, Is.EqualTo(DayOfWeek.Monday));
            Assert.That(calendar.DayAt(calendar.TodayIndex), Is.EqualTo(_today));
            Assert.That(calendar.TodayIndex / 7, Is.EqualTo(PlayCalendar.WEEKS - 1));
            Assert.That(calendar.TodayIndex % 7, Is.EqualTo(6));
            Assert.That(calendar.Peak, Is.Zero);
            Assert.That(calendar.CurrentStreak, Is.Zero);
        }

        [Test]
        public void LevelsScaleWithTheBusiestDayAndFutureDaysStayBlank()
        {
            var monday = new DateTime(2026, 11, 30);
            var plays = Enumerable.Repeat(monday, 8).Append(monday.AddDays(1)).Append(monday.AddDays(2)).Append(monday.AddDays(2));
            var calendar = PlayCalendar.Build(plays, monday.AddDays(3));
            int index = calendar.TodayIndex - 3;

            Assert.That(calendar.LevelAt(index), Is.EqualTo(PlayCalendar.LEVELS - 1));
            Assert.That(calendar.LevelAt(index + 1), Is.EqualTo(1));
            Assert.That(calendar.LevelAt(index + 2), Is.EqualTo(1));
            Assert.That(calendar.LevelAt(calendar.TodayIndex), Is.Zero);
            Assert.That(calendar.LevelAt(calendar.TodayIndex + 1), Is.EqualTo(-1));
            Assert.That(calendar.Plays, Is.EqualTo(11));
            Assert.That(calendar.ActiveDays, Is.EqualTo(3));
        }

        [Test]
        public void StreakSurvivesUntilTheDayEndsAndLongestCountsOlderRuns()
        {
            var old = Enumerable.Range(0, 5).Select(day => new DateTime(2025, 3, 1).AddDays(day));
            var recent = new[] { _today.AddDays(-1), _today.AddDays(-2), _today.AddDays(-4) };
            var calendar = PlayCalendar.Build(old.Concat(recent), _today);

            Assert.That(calendar.CurrentStreak, Is.EqualTo(2));
            Assert.That(calendar.LongestStreak, Is.EqualTo(5));
            Assert.That(calendar.Plays, Is.EqualTo(3));
            Assert.That(PlayCalendar.Build(recent.Append(_today), _today).CurrentStreak, Is.EqualTo(3));
            Assert.That(PlayCalendar.Build(new[] { _today.AddDays(-2) }, _today).CurrentStreak, Is.Zero);
        }

        [Test]
        public void DailyChartRotatesThroughUniqueKeysIndependentlyOfLibraryOrder()
        {
            var keys = new[] { "c", "a", "b", "a", null, string.Empty };
            var plays = Array.Empty<(string, DateTime, int)>();

            var rotation = Enumerable.Range(0, 3)
                .Select(day => PlayCalendar.DailyChart(plays, keys, _today.AddDays(day)).ScoreKey).ToArray();

            Assert.That(rotation, Is.EquivalentTo(new[] { "a", "b", "c" }));
            Assert.That(PlayCalendar.DailyChart(plays, keys.Reverse(), _today.AddHours(14)), Is.EqualTo((rotation[0], false)));
            Assert.That(PlayCalendar.DailyChart(plays, Array.Empty<string>(), _today), Is.EqualTo(((string)null, false)));
        }

        [Test]
        public void DailyCompletionUsesThePickedChartAndTheCurrentGameDay()
        {
            var keys = new[] { "daily" };
            var otherPlays = new[] { ("daily", _today.AddDays(-1), 1), ("other", _today, 1) };

            Assert.That(PlayCalendar.DailyChart(otherPlays, keys, _today).PlayedToday, Is.False);
            Assert.That(PlayCalendar.DailyChart(otherPlays.Append(("daily", _today, 1)), keys, _today).PlayedToday, Is.True);
        }

        [Test]
        public void RevisitPutsTheLongestRestedChartFirstThenUnplayedOnes()
        {
            var plays = new[]
            {
                ("a", _today.AddDays(-40), 900_000),
                ("a", _today.AddDays(-30), 950_000),
                ("b", _today.AddDays(-60), 700_000),
                ("c", _today.AddDays(-3), 990_000),
                ("gone", _today.AddDays(-90), 1)
            };
            var picks = PlayCalendar.Revisit(plays, new[] { "a", "b", "c", "d", "a" }, _today, 5);

            Assert.That(picks.Select(pick => pick.ScoreKey), Is.EqualTo(new[] { "b", "a", "d" }));
            Assert.That(picks[1].DaysAway, Is.EqualTo(30));
            Assert.That(picks[1].BestScore, Is.EqualTo(950_000));
            Assert.That(picks[2].DaysAway, Is.Null);
            Assert.That(PlayCalendar.Revisit(plays, new[] { "a", "b", "d" }, _today, 1).Single().ScoreKey, Is.EqualTo("b"));
        }
    }
}
