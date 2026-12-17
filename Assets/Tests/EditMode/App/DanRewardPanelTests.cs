using System;
using System.Linq;
using NUnit.Framework;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.App.UI;
using OpenSekai.Shared.Playback;
using Sekai.Core.Live;
using TMPro;
using UnityEngine;

namespace OpenSekai.Tests.EditMode
{
    /// <summary>段位奖励: a passed 段位's plate, what it is, and how the 段位 has gone.</summary>
    public sealed class DanRewardPanelTests
    {
        private static readonly DateTimeOffset _first = new DateTimeOffset(2026, 11, 2, 20, 15, 0, TimeSpan.Zero);

        private GameObject _canvas;
        private float _previousVolume;
        private DanRewardPanel _panel;

        [SetUp]
        public void SetUp()
        {
            _previousVolume = UiSound.Volume;
            UiSound.Volume = 0f;
            _canvas = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            ((RectTransform)_canvas.transform).sizeDelta = new Vector2(1920f, 1080f);
            _panel = new DanRewardPanel((RectTransform)_canvas.transform);
            int steps = _panel.Build().Count();
            Assert.That(steps, Is.GreaterThan(0), "built over more than one frame");
        }

        [TearDown]
        public void TearDown()
        {
            _panel.Dispose();
            UnityEngine.Object.DestroyImmediate(_canvas);
            UiSound.Volume = _previousVolume;
        }

        [Test]
        public void ShowsThePlateAndWhenTheDanWasFirstPassed()
        {
            DanDefinition course = Course("一段", "https://test.org/levels/a", "https://test.org/levels/b");
            DanAttempt[] attempts =
            {
                Attempt(course, _first.AddDays(3), DanOutcome.Passed, 4),
                Attempt(course, _first.AddDays(1), DanOutcome.Failed, 0),
                Attempt(course, _first, DanOutcome.Passed, 9),
                Attempt(Course("二段", "https://test.org/levels/c", "https://test.org/levels/d"), _first.AddDays(-5), DanOutcome.Passed, 10)
            };

            _panel.Open(Medal.Of(course), attempts);
            Assert.That(_panel.IsOpen, Is.True);
            Assert.That(Text("Title"), Is.EqualTo("段位奖励"));
            Assert.That(Text("Subtitle"), Is.EqualTo("「一段」  ·  2 首曲目连续挑战，初始生命值 10"));
            Assert.That(Text("Name"), Is.EqualTo("奖牌「一段 III」"));
            Assert.That(Text("Note"), Is.EqualTo(MedalCopy.Tier(2) + "段位牌，可以佩戴在个人信息页和首页"));
            Assert.That(Text("RewardState"), Is.EqualTo("首次通过  ·  " + AchievementCopy.When(_first) + "  ·  共通过 2 次  ·  最高剩余生命值 9"),
                "only this 段位's passes count");

            _panel.Close();
            Assert.That(_panel.IsOpen, Is.False);
        }

        [Test]
        public void ADanPassedWithNoAttemptKeptIsJustPassed()
        {
            DanDefinition course = Course("一段", "https://test.org/levels/a", "https://test.org/levels/b");
            Assert.That(DanRewardPanel.State(course, Array.Empty<DanAttempt>()), Is.EqualTo("已通过"));
            Assert.That(DanRewardPanel.State(course, new[] { Attempt(course, _first, DanOutcome.Failed, 0) }), Is.EqualTo("已通过"));
        }

        private string Text(string name) =>
            _canvas.GetComponentsInChildren<TextMeshProUGUI>(true).Single(text => text.name == name).text;

        private static DanDefinition Course(string label, params string[] songs) =>
            new DanDefinition(10, new DanDamage(0, 1, 2, 3, 4), songs, label, "star", "#112233", 2, "III");

        /// <summary>An attempt that played every song, the last leaving <paramref name="life"/>.</summary>
        private static DanAttempt Attempt(DanDefinition course, DateTimeOffset started, DanOutcome outcome, int life) =>
            new DanAttempt(Guid.NewGuid().ToString("N"), course.Id, started, outcome, course.Songs.Select((_, i) =>
                new DanSongResult("chart", "Title", PlayResultKind.Completed, 15, 10,
                    new LiveScore { life = i == course.Songs.Count - 1 ? life : 10, perfectCount = 100, totalComboCount = 100 })).ToList());
    }
}
