using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using LitMotion;
using NUnit.Framework;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.App.UI;
using OpenSekai.Shared.Playback;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.Tests.EditMode
{
    public sealed class AchievementPageTests
    {
        private static readonly DateTimeOffset _epoch = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        private static readonly Regex _rowName = new Regex(@"^Achievement\d+$");

        private readonly System.Collections.Generic.List<AchievementScreen> _screens = new System.Collections.Generic.List<AchievementScreen>();
        private string _root;
        private GameObject _canvas;
        private RankingHistory _previousHistory;
        private float _previousVolume;

        [SetUp]
        public void SetUp()
        {
            _previousVolume = UiSound.Volume;
            UiSound.Volume = 0f;
            _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "OpenSekai-Achievements-" + Guid.NewGuid().ToString("N"))).FullName;
            _previousHistory = CustomMusicScorePlayHistoryStorage.RankingOverride;
            CustomMusicScorePlayHistoryStorage.Ranking = new RankingHistory(Path.Combine(_root, "results", "PlayHistory.jsonl"),
                new PlayHistorySummaryCache());
            ResultPage.ForgetCelebrations();
            _canvas = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            ((RectTransform)_canvas.transform).sizeDelta = new Vector2(1920f, 1080f);
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_canvas);
            foreach (AchievementScreen screen in _screens)
            {
                if (screen == null) continue;
                // Edit mode never calls OnDestroy, so the page's motions end here.
                screen.SetPresented(false, false);
                UnityEngine.Object.DestroyImmediate(screen.gameObject);
            }

            _screens.Clear();

            CustomMusicScorePlayHistoryStorage.RankingOverride = _previousHistory;
            UiSound.Volume = _previousVolume;
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public void EveryGoalTheBackendKnowsHasItsOwnCopyAndFilter()
        {
            var goals = new PlayerProfileStore(Directory.CreateDirectory(Path.Combine(_root, "profile")).FullName).ReadAchievements();
            Assert.That(goals, Is.Not.Empty);
            var looks = goals.Select(AchievementCopy.For).ToList();
            Assert.That(looks.Select(look => look.Title), Is.Unique.And.None.EqualTo("新成就"));
            Assert.That(looks.Select(look => look.Goal), Has.None.Empty);
            for (int i = 0; i < goals.Count; i++)
            {
                Assert.That(looks[i].Category, Is.EqualTo(AchievementCopy.CategoryOf(goals[i].Goal.Category)).And.Not.EqualTo(AchievementCategory.All), goals[i].Id);
            }
        }

        [Test]
        public void AGoalThisBuildDoesNotKnowReadsFromItsMetric()
        {
            var hits = new AchievementProgress("manual_hits_70000", AchievementMetric.ManualHits, 0, 70000);
            AchievementLook look = AchievementCopy.For(hits);
            Assert.That(look.Title, Does.Contain("70,000"));
            Assert.That(look.Mark, Is.EqualTo("70K"));
            Assert.That(look.Category, Is.EqualTo(AchievementCategory.Practice));

            Assert.That(AchievementCopy.For(new AchievementProgress("manual_hits_2000000", AchievementMetric.ManualHits, 0, 2000000)).Mark,
                Is.EqualTo("2M"));

            var charts = new AchievementProgress("fc_lv30_5", AchievementMetric.FullComboCharts, 30, 5);
            Assert.That(AchievementCopy.For(charts).Goal, Is.EqualTo("在 5 张 Lv.30 及以上的谱面取得全连"));
            Assert.That(AchievementCopy.For("someday").Title, Is.EqualTo("新成就"), "an unknown id without its progress still has a name");
        }

        [Test]
        public void ProgressNeverReadsAsDoneBeforeTheGoalIsReached()
        {
            var under = new AchievementProgress("manual_hits_10000", AchievementMetric.ManualHits, 0, 10000, 6240);
            Assert.That(AchievementCopy.Percent(under), Is.EqualTo(62));
            Assert.That(AchievementCopy.Count(under), Is.EqualTo("6,240 / 10,000"));

            var almost = new AchievementProgress("manual_hits_10000", AchievementMetric.ManualHits, 0, 10000, 9999);
            Assert.That(AchievementCopy.Percent(almost), Is.EqualTo(99));

            var past = new AchievementProgress("manual_hits_10000", AchievementMetric.ManualHits, 0, 10000, 12480, _epoch);
            Assert.That(AchievementCopy.Percent(past), Is.EqualTo(100));
            Assert.That(AchievementCopy.Fraction(past), Is.EqualTo(1f));
            Assert.That(AchievementCopy.Total(past), Is.EqualTo("累计 12,480 键"));

            var charts = new AchievementProgress("fc_lv28_10", AchievementMetric.FullComboCharts, 28, 10, 3);
            Assert.That(AchievementCopy.Count(charts), Is.EqualTo("3 / 10 张"));
        }

        [Test]
        public void TheHomeMedalFloatsWithItsRaysAroundItsCenter()
        {
            RectTransform root = LibraryUi.CreateRect("Art", _canvas.transform);
            var art = new HomeMedalArt(root);
            Vector2 first = HomeArtCenter(root, "Medal");
            float moved = 0f;
            for (float time = 0f; time < 5f; time += 0.4f)
            {
                art.Tick(time);
                Vector2 medal = HomeArtCenter(root, "Medal");
                moved = Mathf.Max(moved, Vector2.Distance(medal, first));
                foreach (string name in new[] { "Rays", "Glow", "Pulse0", "Pulse1" })
                {
                    Assert.That(Vector2.Distance(HomeArtCenter(root, name), medal), Is.LessThan(0.01f), name + " at " + time);
                }
            }

            Assert.That(moved, Is.GreaterThan(2f), "the medal floats");
            art.Dispose();
        }

        [Test]
        public void TheHomeMedalIsLitOnlyWhileThereIsSomethingToUnlock()
        {
            var clock = new ManualMotionDispatcher();
            IMotionScheduler previous = HomeMotion.CaptureScheduler;
            HomeMotion.CaptureScheduler = clock.Scheduler;
            RectTransform root = LibraryUi.CreateRect("Art", _canvas.transform);
            var art = new HomeMedalArt(root);
            try
            {
                Image disc = Find(root.gameObject, "Disc").GetComponent<Image>();
                GameObject shine = Find(root.gameObject, "Shine");
                Color unlit = disc.color;
                double crossing = HomeMedalArt.BEAT * 2d + 0.55d;
                art.Tick(crossing);
                Assert.That(shine.activeSelf, Is.False);

                art.SetClaimable(true);
                clock.Update(1d);
                art.Tick(crossing);
                Assert.That(art.IsClaimable, Is.True);
                Assert.That(disc.color.grayscale, Is.GreaterThan(unlit.grayscale + 0.2f));
                Assert.That(shine.activeSelf, Is.True);

                art.SetClaimable(false);
                clock.Update(1d);
                art.Tick(crossing);
                Assert.That(disc.color, Is.EqualTo(unlit));
                Assert.That(shine.activeSelf, Is.False);
            }
            finally
            {
                art.Dispose();
                HomeMotion.CaptureScheduler = previous;
            }
        }

        [Test]
        public void NamesStayOnOneLine()
        {
            Assert.That(AchievementCopy.Names(new[] { "fc_lv25", "first_ap" }), Is.EqualTo("「高阶全连」「完美无缺」"));
            Assert.That(AchievementCopy.Names(new[] { "fc_lv25", "first_ap", "first_dan_pass", "manual_hits_10000" }),
                Does.EndWith("等 4 项"));
        }

        [Test]
        public void GoalsReachedTogetherShareOneCard()
        {
            var popup = new AchievementUnlockPopup((RectTransform)_canvas.transform, 18f);
            Assert.That(popup.Bind(Array.Empty<string>(), null), Is.False);

            Assert.That(popup.Bind(new[] { "manual_hits_10000", "fc_lv28_10" }, "合并备份后可解锁"), Is.True);
            popup.Seek(1f);
            Assert.That(popup.IsShowing, Is.True);
            Assert.That(Text(_canvas, "UnlockTitle"), Is.EqualTo("「万键之路」「十面全连」"));
            Assert.That(Text(_canvas, "UnlockLine"), Is.EqualTo("同时达成 2 项成就  ·  合并备份后可解锁"));

            popup.Seek(AchievementUnlockPopup.LENGTH);
            Assert.That(popup.IsShowing, Is.False, "the card lifts away at the end of its timeline");

            Assert.That(popup.Bind(new[] { "manual_hits_10000", "fc_lv28_10", "first_ap", "first_dan_pass" }, null), Is.True);
            Assert.That(Text(_canvas, "UnlockTitle"), Is.EqualTo("「万键之路」「十面全连」 +2"), "two names, then how many more");
            popup.Dispose();
        }

        [Test]
        public void ARunAnnouncesWhatItReachedOnce()
        {
            PlayResult played = SettlementSamples.Create(SettlementExample.SameChartFullCombo);
            Assert.That(played.Settlement.ReachedAchievementIds, Does.Contain("FC-01"));
            ResultPage page = ResultPage.Create(_canvas.transform, null, "返回曲库");
            page.Show(played, null, LibraryTheme.Colors.DefaultAccent);
            float announcing = page.Duration;
            page.Skip();
            Assert.That(Find(page.gameObject, "AchievementUnlock").activeSelf, Is.True, "skipping still shows the card");
            Assert.That(Text(page.gameObject, "UnlockTitle"), Does.Contain("全连达人"));

            page.Hide();
            page.Show(played, null, LibraryTheme.Colors.DefaultAccent);
            page.Skip();
            Assert.That(page.Duration, Is.LessThan(announcing));
            Assert.That(Find(page.gameObject, "AchievementUnlock").activeSelf, Is.False, "a reopened run does not announce again");
        }

        [Test]
        public void AnUnsavedRunAnnouncesNothing()
        {
            ResultPage page = ResultPage.Create(_canvas.transform, null, "返回曲库");
            page.Show(SettlementSamples.Create(SettlementExample.SaveFailed), null, LibraryTheme.Colors.DefaultAccent);
            page.Skip();
            Assert.That(Find(page.gameObject, "AchievementUnlock").activeSelf, Is.False);
        }

        [Test]
        public void ThePageListsEveryAchievementAndFiltersThem()
        {
            PlayerProfileStore store = FourFullCombos();
            store.UnlockAchievement("FC-01");
            AchievementScreen screen = Open(store);
            int visible = Rows(screen);
            Assert.That(visible, Is.InRange(1, screen.Series.Count - 1));
            var last = screen.Filtered().Last();
            Assert.That(screen.View.FindRow(last.Steps[0].Id).Series, Is.SameAs(last));
            Assert.That(Rows(screen), Is.LessThanOrEqualTo(visible + 1), "scrolling reuses offscreen rows");
            Assert.That(screen.Series.Count, Is.LessThan(screen.Items.Count), "levels share a row");
            Assert.That(Text(screen.gameObject, "Count"), Is.EqualTo("1"), "高阶全连 is unlocked");
            Assert.That(Text(screen.gameObject, "Total"), Is.EqualTo("/ " + screen.Items.Count));
            Assert.That(screen.PlayCount, Is.EqualTo(4));
            Assert.That(Text(screen.gameObject, "StatCaption1"), Is.EqualTo("游戏次数"));
            Assert.That(Text(screen.gameObject, "StatValue1"), Is.EqualTo("4"));

            screen.SetFilter(AchievementCategory.Technique);
            Assert.That(Rows(screen), Is.EqualTo(Math.Min(visible, screen.Filtered().Count)));
            int chartGoals = screen.Items.Count(item => AchievementCopy.For(item).Category == AchievementCategory.Technique);
            Assert.That(Text(screen.gameObject, "FilterCount"), Is.EqualTo("已解锁 1 / " + chartGoals));

            screen.SetFilter(AchievementCategory.Course);
            Assert.That(Rows(screen), Is.EqualTo(3));
            screen.SetFilter(AchievementCategory.Special);
            Assert.That(Rows(screen), Is.EqualTo(3));
            screen.SetPresented(false, false);
        }

        [Test]
        public void AReachedLevelIsUnlockedWithATapAndTheRowTurnsToTheNext()
        {
            PlayerProfileStore store = FourFullCombos();
            AchievementScreen screen = Open(store);
            Assert.That(Text(screen.gameObject, "Count"), Is.EqualTo("0"), "reached is not unlocked");
            AchievementRow row = screen.View.FindRow("FC-01");
            Assert.That(row.Series.State, Is.EqualTo(AchievementState.Claimable));
            Assert.That((row.Step, row.StarCount), Is.EqualTo((0, 1)));

            Tap(row);
            Assert.That(row.IsUnlocking, Is.True);
            Assert.That(State(store, "FC-01"), Is.EqualTo(AchievementState.Unlocked));
            Assert.That(store.ReadMedals().Select(medal => medal.Key), Is.Empty);
            Tap(row);
            row.SeekUnlock(null, 60f);
            Assert.That((row.Step, row.StarCount), Is.EqualTo((1, 2)), "its star is lit, and the next level's is there");
            Assert.That(Text(screen.gameObject, "FilterCount"), Is.EqualTo("已解锁 1 / 145"));

            screen.View.BindList(false);
            row = screen.View.FindRow("FC-02");
            Assert.That(row.IsUnlocking, Is.False);
            Assert.That(row.Step, Is.EqualTo(1), "opened at the level to work on");
            Tap(row);
            Assert.That(State(store, "FC-02"), Is.EqualTo(AchievementState.Unlocked));
        }

        [Test]
        public void ReopeningWithUnchangedProgressKeepsTheBoundPage()
        {
            PlayerProfileStore store = FourFullCombos();
            AchievementScreen screen = Open(store);
            var bound = screen.Series;
            // Every opening after the first used to read and bind the page again (X-E2).
            for (int i = 0; i < 2; i++)
            {
                screen.SetPresented(false, false);
                screen.SetPresented(true, false);
                Assert.That(screen.Series, Is.SameAs(bound));
                Assert.That(screen.IsEntryPrepared, Is.True);
            }

            screen.SetPresented(false, false);
            store.History.Submit(FullCombo(20, 30), null, out _);
            screen.SetPresented(true, false);
            Assert.That(screen.Series, Is.Not.SameAs(bound), "a new play is read");
            Assert.That(screen.PlayCount, Is.EqualTo(5));
            screen.SetPresented(false, false);
        }

        [Test]
        public void AnUnlockStaysUnlockedWhenTheHomeDrawsThePageAheadAgain()
        {
            PlayerProfileStore store = FourFullCombos();
            AchievementScreen screen = AchievementScreen.Create();
            _screens.Add(screen);
            screen.Store = store;
            DrawAhead(screen);
            var prepared = screen.Series;
            screen.SetPresented(true, false);
            Assert.That(screen.Series, Is.SameAs(prepared), "the opening takes the page the home drew ahead");

            Tap(screen.View.FindRow("FC-01"));
            Assert.That(State(store, "FC-01"), Is.EqualTo(AchievementState.Unlocked));
            screen.SetPresented(false, false);

            // The finished preparation from before the unlock used to be bound again here, so the
            // unlocked level showed as claimable on every later opening while the home medal was out.
            DrawAhead(screen);
            screen.SetPresented(true, false);
            AchievementSeries series = screen.Series.Single(item => item.IndexOf("FC-01") >= 0);
            Assert.That(series.Steps[0].State, Is.EqualTo(AchievementState.Unlocked));
            Assert.That(screen.View.FindRow("FC-02").Series.UnlockedCount, Is.EqualTo(1));
            screen.SetPresented(false, false);
        }

        [Test]
        public void SwitchingTheTabBeforeTheBurstStillCountsTheUnlock()
        {
            PlayerProfileStore store = FourFullCombos();
            AchievementScreen screen = Open(store);
            Tap(screen.View.FindRow("FC-01"));
            // Before the medal bursts the list is rebound: the summary still follows (R-E-g3).
            screen.SetFilter(AchievementCategory.Technique);
            Assert.That(Text(screen.gameObject, "FilterCount"), Does.StartWith("已解锁 1 / "));
            screen.View.Bind();
            Assert.That(Text(screen.gameObject, "Count"), Is.EqualTo("1"));
            Assert.That(screen.Recent.Select(goal => goal.Id), Does.Contain("FC-01"));
            screen.SetPresented(false, false);
        }

        [Test]
        public void AnAchievementWithoutAnotherLevelStaysUnlockedAtTheEndOfTheList()
        {
            PlayerProfileStore store = FourFullCombos();
            (string difficulty, int level)[] charts = { ("expert", 27), ("hard", 21), ("easy", 12), ("normal", 19), ("master", 32) };
            for (int i = 0; i < charts.Length; i++)
                store.History.Submit(FullCombo(9 + i, charts[i].level, true, charts[i].difficulty), null, out _);
            store.UnlockAchievement("FC-01");
            AchievementScreen screen = Open(store);
            AchievementRow row = screen.View.FindRow("PRISM-01");
            Assert.That(row.Series.State, Is.EqualTo(AchievementState.Claimable));
            Assert.That(row.StarCount, Is.Zero, "a single level has no stars");
            Tap(row);
            row.SeekUnlock(null, 60f);
            Assert.That(row.Step, Is.Zero);
            screen.View.BindList(false);
            Assert.That(screen.View.FindRow("PRISM-01").Top,
                Is.EqualTo(screen.Series.Max(series => screen.View.FindRow(series.Steps[0].Id).Top)));
        }

        [Test]
        public void EveryGoalSaysWhatItGives()
        {
            AchievementScreen screen = Open(FourFullCombos());
            foreach (AchievementProgress goal in screen.Items)
            {
                Assert.That(goal.Goal.AvatarId == null || !string.IsNullOrEmpty(goal.Goal.AvatarName), Is.True, goal.Id);
                Assert.That(goal.Goal.CoinReward, Is.Positive, goal.Id);
                Assert.That(AchievementCopy.Received(goal), Does.Contain(ProfileCopy.Number(goal.Goal.CoinReward) + " 金币"), goal.Id);
            }

            screen.ShowReward(screen.Items.Single(goal => goal.Id == "FC-03"));
            Assert.That(Find(screen.gameObject, "AchievementReward").activeInHierarchy, Is.True);
            Assert.That(Find(screen.gameObject, "MedalItem").activeInHierarchy && Find(screen.gameObject, "AvatarItem").activeInHierarchy, Is.True);
            Assert.That(Text(screen.gameObject, "RewardState"), Does.Contain("0 / 5 张"));
            Assert.That(screen.TryHandleBack(), Is.True);
            Assert.That(Find(screen.gameObject, "AchievementReward").activeSelf, Is.False);
        }

        [Test]
        public void ASixthStarStartsANewStrip()
        {
            var stars = new AchievementStars(_canvas.transform, "Stars");
            stars.Bind(AchievementCopy.HitsTint, 6, true);
            stars.Apply(6f, 7f, 1f);
            RectTransform strips = (RectTransform)stars.Root.Find("Strips");
            float half = stars.Root.sizeDelta.x * 0.5f;
            float[] seen = strips.Cast<Transform>().Where(star => Mathf.Abs(star.localPosition.x + strips.anchoredPosition.x) < half)
                .Select(star => star.localPosition.x).ToArray();
            Assert.That(seen.Length, Is.EqualTo(2), "the sixth and the seventh");
            Assert.That(strips.Find("Star6").localScale.x, Is.GreaterThan(strips.Find("Star5").localScale.x), "the level on show is the large one");

            stars.Apply(4f, 7f, 1f);
            Assert.That(strips.Cast<Transform>().Count(star => Mathf.Abs(star.localPosition.x + strips.anchoredPosition.x) < half),
                Is.EqualTo(AchievementStars.PER_STRIP));
        }

        private PlayerProfileStore FourFullCombos()
        {
            var store = new PlayerProfileStore(Directory.CreateDirectory(Path.Combine(_root, "profile")).FullName);
            for (int i = 0; i < 4; i++)
            {
                store.History.Submit(FullCombo(i, 26 + i), null, out _);
            }

            return store;
        }

        private AchievementScreen Open(PlayerProfileStore store)
        {
            AchievementScreen screen = AchievementScreen.Create();
            _screens.Add(screen);
            screen.Store = store;
            screen.SetPresented(true, false);
            return screen;
        }

        /// <summary>What the home does while it is idle: prepares the hidden page step by step at its canvas size.</summary>
        private static void DrawAhead(AchievementScreen screen)
        {
            Vector2 size = ((RectTransform)screen.transform.Find("AchievementCanvas")).rect.size;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!screen.PrepareContent(size, double.MaxValue))
            {
                Assert.That(watch.Elapsed.TotalSeconds, Is.LessThan(30d), "the page is drawn ahead");
                System.Threading.Thread.Yield();
            }
        }

        private static Vector2 HomeArtCenter(RectTransform root, string name)
        {
            RectTransform rect = root.GetComponentsInChildren<RectTransform>(true).Single(item => item.name == name);
            return root.InverseTransformPoint(rect.TransformPoint(rect.rect.center));
        }

        private static void Tap(AchievementRow row) => row.Root.Find("Inner/Hit").GetComponent<Button>().onClick.Invoke();

        private static AchievementState State(PlayerProfileStore store, string id) => store.ReadAchievements().Single(goal => goal.Id == id).State;

        private static CustomMusicScorePlayHistoryRecord FullCombo(int n, int level, bool ap = false, string difficulty = null) => new CustomMusicScorePlayHistoryRecord
        {
            SchemaVersion = 3, Ranked = true, Difficulty = difficulty, RecordId = "fc-" + n, ScoreKey = "chart-" + n, PlayedAtUtc = _epoch.AddHours(n).ToString("O"),
            EndReason = PlayResultKind.Completed, Life = 100, PlayLevel = level, MaximumScore = 1000000, FormulaVersion = 1,
            TotalScore = 990000, TotalComboCount = 500, MaxCombo = 500, PerfectCount = ap ? 500 : 490, GreatCount = ap ? 0 : 10, IsFullCombo = true,
            IsAllPerfect = ap
        };

        private static int Rows(AchievementScreen screen) =>
            screen.GetComponentsInChildren<RectTransform>(false).Count(rect => _rowName.IsMatch(rect.name));

        private static GameObject Find(GameObject root, string name) =>
            root.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == name).gameObject;

        private static string Text(GameObject root, string name) =>
            root.GetComponentsInChildren<TextMeshProUGUI>(true).Single(label => label.name == name).text;
    }
}
