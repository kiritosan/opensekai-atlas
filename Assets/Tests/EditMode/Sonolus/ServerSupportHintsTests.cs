using System;
using System.IO;
using NUnit.Framework;
using OpenSekai.App.Server;

namespace OpenSekai.Tests.EditMode.Sonolus
{
    /// <summary>The support hint comes once per server, on the fifth different day it is opened.</summary>
    public sealed class ServerSupportHintsTests
    {
        private const string ADDRESS = "https://sonolus.example.com";
        private static readonly DateTime _day = new DateTime(2026, 12, 1, 20, 0, 0);
        private string _directory;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "OpenSekaiHints-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
        }

        [Test]
        public void HintsOnceOnTheFifthDifferentDay()
        {
            var hints = new ServerSupportHints(_directory);
            for (int i = 0; i < 10; i++)
            {
                Assert.That(hints.RecordVisit(ADDRESS, _day.AddMinutes(i), true), Is.False, "visits on one day count as one");
            }

            for (int day = 1; day < ServerSupportHints.HINT_DAY - 1; day++)
            {
                Assert.That(hints.RecordVisit(ADDRESS, _day.AddDays(day), true), Is.False);
            }

            Assert.That(hints.DaysOf(ADDRESS), Is.EqualTo(ServerSupportHints.HINT_DAY - 1));
            Assert.That(hints.RecordVisit(ADDRESS, _day.AddDays(ServerSupportHints.HINT_DAY - 1), true), Is.True);
            Assert.That(hints.RecordVisit(ADDRESS, _day.AddDays(ServerSupportHints.HINT_DAY - 1).AddHours(1), true), Is.False);
            for (int day = ServerSupportHints.HINT_DAY; day < 30; day++)
            {
                Assert.That(hints.RecordVisit(ADDRESS, _day.AddDays(day), true), Is.False, "never again");
            }

            var reloaded = new ServerSupportHints(_directory);
            Assert.That(reloaded.DaysOf(ADDRESS), Is.EqualTo(30));
            Assert.That(reloaded.RecordVisit(ADDRESS, _day.AddDays(40), true), Is.False, "the hint stays used up across restarts");
        }

        [Test]
        public void TurnedOffItCountsDaysButKeepsTheHint()
        {
            var hints = new ServerSupportHints(_directory);
            for (int day = 0; day < ServerSupportHints.HINT_DAY + 2; day++)
            {
                Assert.That(hints.RecordVisit(ADDRESS, _day.AddDays(day), false), Is.False);
            }

            Assert.That(hints.DaysOf(ADDRESS), Is.EqualTo(ServerSupportHints.HINT_DAY + 2));
            Assert.That(hints.RecordVisit(ADDRESS, _day.AddDays(20), true), Is.True, "turned back on, the hint is still due");
        }

        [Test]
        public void TurnedBackOnTheSameDayItHintsOnTheNextVisit()
        {
            var hints = new ServerSupportHints(_directory);
            for (int day = 0; day < ServerSupportHints.HINT_DAY; day++)
            {
                Assert.That(hints.RecordVisit(ADDRESS, _day.AddDays(day), false), Is.False);
            }

            DateTime lastDay = _day.AddDays(ServerSupportHints.HINT_DAY - 1);
            Assert.That(hints.RecordVisit(ADDRESS, lastDay.AddMinutes(1), true), Is.True);
            Assert.That(hints.DaysOf(ADDRESS), Is.EqualTo(ServerSupportHints.HINT_DAY), "the day is not counted twice");
            Assert.That(hints.RecordVisit(ADDRESS, lastDay.AddMinutes(2), true), Is.False);
            Assert.That(new ServerSupportHints(_directory).RecordVisit(ADDRESS, _day.AddDays(20), true), Is.False, "saved as used up");
        }

        [Test]
        public void ServersCountApartAndAnAddressIsOneServerHoweverWritten()
        {
            var hints = new ServerSupportHints(_directory);
            hints.RecordVisit(ADDRESS, _day, true);
            hints.RecordVisit("HTTPS://SONOLUS.EXAMPLE.COM/", _day.AddDays(1), true);
            hints.RecordVisit("https://other.example.com", _day.AddDays(2), true);
            Assert.That(hints.DaysOf(ADDRESS), Is.EqualTo(2));
            Assert.That(hints.DaysOf("https://other.example.com"), Is.EqualTo(1));
            Assert.That(hints.RecordVisit(null, _day, true), Is.False);
        }

        [Test]
        public void AnUnreadableFileStartsTheCountAgain()
        {
            File.WriteAllText(Path.Combine(_directory, "server-visits.json"), "{ not json");
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning, new System.Text.RegularExpressions.Regex("server visit days"));
            var hints = new ServerSupportHints(_directory);
            Assert.That(hints.DaysOf(ADDRESS), Is.Zero);
            Assert.That(hints.RecordVisit(ADDRESS, _day, true), Is.False);
            Assert.That(new ServerSupportHints(_directory).DaysOf(ADDRESS), Is.EqualTo(1));
        }
    }
}
