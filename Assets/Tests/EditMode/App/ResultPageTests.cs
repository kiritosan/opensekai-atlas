using System;
using System.IO;
using System.Linq;
using LitMotion;
using NUnit.Framework;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.App.UI;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OpenSekai.Tests.EditMode
{
    public sealed class ResultPageTests
    {
        [Test]
        public void ResultVoiceIsIndependentOfModelVisibilityAndHonorsMute()
        {
            var settings = new Sekai.LiveSettingData { CompanionResultVisible = false };
            Assert.IsTrue(ResultCompanion.VoiceEnabled(settings));
            settings.CompanionResultVoice = false;
            Assert.IsFalse(ResultCompanion.VoiceEnabled(settings));
            settings.CompanionResultVoice = true;
            settings.CompanionVoiceEnabled = false;
            Assert.IsFalse(ResultCompanion.VoiceEnabled(settings));
            settings.CompanionVoiceEnabled = true;
            settings.CompanionVoiceVolume = 0;
            Assert.IsFalse(ResultCompanion.VoiceEnabled(settings));
        }

        [Test]
        public void AnnounceOnlyScoredManualResults()
        {
            PlayResult Make(PlayResultKind kind, bool auto = false) =>
                new PlayResult(kind, auto, "", "Stage", 1, default);
            Assert.IsTrue(ResultCompanion.Eligible(Make(PlayResultKind.Completed)));
            Assert.IsTrue(ResultCompanion.Eligible(Make(PlayResultKind.Failed)));
            Assert.IsFalse(ResultCompanion.Eligible(Make(PlayResultKind.LoadError)));
            Assert.IsFalse(ResultCompanion.Eligible(Make(PlayResultKind.Completed, true)));
            Assert.IsFalse(ResultCompanion.Eligible(Make(PlayResultKind.Completed).WithModes(true, false, false, false)));
        }

        private static readonly Color32 _accent = new Color32(200, 120, 255, 255);

        private GameObject _canvas;
        private RankingHistory _previousHistory;
        private string _historyRoot;
        private IMotionScheduler _previousScheduler;
        private float _previousVolume;

        [SetUp]
        public void SetUp()
        {
            _previousVolume = UiSound.Volume;
            UiSound.Volume = 0f;
            _previousHistory = CustomMusicScorePlayHistoryStorage.RankingOverride;
            _historyRoot = Path.Combine(Path.GetTempPath(), "OpenSekai-ResultPage-" + Guid.NewGuid().ToString("N"));
            CustomMusicScorePlayHistoryStorage.Ranking = new RankingHistory(
                Path.Combine(_historyRoot, "PlayHistory.jsonl"), new PlayHistorySummaryCache());
            ResultPage.ForgetCelebrations();
            // Edit mode never calls OnDestroy, so a destroyed page leaves its opening running. On a clock
            // of the test's own that opening never moves again, instead of throwing in later tests' frames.
            _previousScheduler = HomeMotion.CaptureScheduler;
            HomeMotion.CaptureScheduler = new ManualMotionDispatcher().Scheduler;
            _canvas = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            ((RectTransform)_canvas.transform).sizeDelta = new Vector2(1670f, 1080f);
        }

        [TearDown]
        public void TearDown()
        {
            // EditMode destruction does not run the page's MonoBehaviour cleanup.
            foreach (ResultPage page in _canvas.GetComponentsInChildren<ResultPage>(true)) page.Hide();
            UnityEngine.Object.DestroyImmediate(_canvas);
            HomeMotion.CaptureScheduler = _previousScheduler;
            CustomMusicScorePlayHistoryStorage.RankingOverride = _previousHistory;
            UiSound.Volume = _previousVolume;
            if (Directory.Exists(_historyRoot)) Directory.Delete(_historyRoot, true);
        }

        [TestCase(SettlementExample.FirstClear, "CLEAR")]
        [TestCase(SettlementExample.SameChartFullCombo, "FULL COMBO")]
        [TestCase(SettlementExample.NewChartAllPerfectTierUp, "ALL PERFECT")]
        [TestCase(SettlementExample.Auto, "AUTO")]
        [TestCase(SettlementExample.Failed, "FAILED")]
        [TestCase(SettlementExample.Retired, "RETIRED")]
        public void TheAwardMarkFollowsTheRun(SettlementExample example, string mark)
        {
            Assert.That(ResultCopy.Award(SettlementSamples.Create(example)), Is.EqualTo(mark));
        }

        [Test]
        public void EveryExcludedRunSaysWhy()
        {
            PlayResult failed = SettlementSamples.Create(SettlementExample.Failed);
            PlayResult retired = SettlementSamples.Create(SettlementExample.Retired);
            var reasons = Enum.GetValues(typeof(RankingEligibility)).Cast<RankingEligibility>()
                .Where(eligibility => eligibility != RankingEligibility.Eligible)
                .Select(eligibility => ResultCopy.Exclusion(failed, Excluded(eligibility)))
                .ToList();
            Assert.That(reasons, Has.None.Null.And.None.Empty);
            Assert.That(reasons, Is.Unique);
            Assert.That(ResultCopy.Exclusion(retired, Excluded(RankingEligibility.Incomplete)),
                Is.Not.EqualTo(ResultCopy.Exclusion(failed, Excluded(RankingEligibility.Incomplete))),
                "a retired run and a failed one give different reasons");
        }

        [TestCase(SettlementExample.FirstClear, "0  →  285", "285", "第 1 名", "基础 285")]
        [TestCase(SettlementExample.SameChartFullCombo, "285  →  290", "285  →  290", "第 1 名", "基础 285   全连奖励 +5")]
        [TestCase(SettlementExample.NewChartAllPerfectTierUp, "7,740  →  7,810", "326", "第 1 名", "基础 316   全 Perfect 奖励 +10")]
        [TestCase(SettlementExample.OutsideBest30, "谱面新纪录在 Best 30 之外，总分持平", "185  →  190", "榜外", "基础 185   全连奖励 +5")]
        public void TheContributionLinesDescribeTheRanking(
            SettlementExample example, string standing, string best, string position, string breakdown)
        {
            RankingSettlement ranking = SettlementSamples.Create(example).Settlement;
            Assert.That(ResultCopy.Standing(ranking), Is.EqualTo(standing));
            Assert.That(ResultCopy.ChartBest(ranking), Is.EqualTo(best));
            Assert.That(ResultCopy.Position(ranking), Is.EqualTo(position));
            Assert.That(ResultCopy.Breakdown(ranking), Is.EqualTo(breakdown));
        }

        [Test]
        public void MistakePracticeUsesTheChosenSectionAndReturnsToItsComparison()
        {
            PracticePlan plan = null;
            PlayResult relatedResult = null;
            MistakeSection relatedSection = default;
            var page = ResultPage.Create(_canvas.transform, null, "返回",
                (_, practice) => plan = practice,
                (result, section) => (relatedResult, relatedSection) = (result, section));
            var marks = new[] { new MistakeSample(9, Sekai.Live.NoteResult.Miss, 100, null, null) };
            PlayResult played = SettlementSamples.Create(SettlementExample.FirstClear)
                .WithMistakes(MistakeTimeline.Create(marks, 0, 18, 8f), "chart");

            page.Show(played, null, _accent);
            page.ShowPage(2, false);
            page.GetComponentsInChildren<Button>().Single(button => button.name == "Practice").onClick.Invoke();

            Assert.That(plan, Is.Not.Null);
            Assert.That(plan.RecordResult, Is.False);
            Assert.That(plan.Kind, Is.EqualTo(PracticePlanKind.Clip));
            Assert.That(plan.UseClipLeadIn, Is.True);
            Assert.That(plan.StartSeconds, Is.EqualTo(8d));
            Assert.That(plan.Template.Steps.Select(step => step.Speed), Is.EqualTo(new[] { 0.8f, 0.9f, 1f }));
            Assert.That(plan.Review.Original, Is.SameAs(played));
            Assert.That(plan.Review.Section.Start, Is.EqualTo(8));
            Assert.That(plan.Review.Section.End, Is.EqualTo(16));
            page.GetComponentsInChildren<Button>().Single(button => button.name == "RelatedPractice").onClick.Invoke();
            Assert.That(relatedResult, Is.SameAs(played));
            Assert.That(relatedSection.Start, Is.EqualTo(plan.Review.Section.Start));

            plan.Review.Complete(MistakeTimeline.Summarize(marks, plan.Review.Section, 8f));
            page.Show(played.WithMistakePractice(plan.Review), null, _accent);

            Assert.That(page.Page, Is.EqualTo(2));
            Assert.That(Text(page, "Comparison"), Does.Contain("MISS 1 → 1"));

            var related = LibraryModes.RelatedPractice(relatedResult, relatedSection, "different-chart", "Related Song", 23, 30);
            Assert.That(related.UseClipLeadIn, Is.True);
            Assert.That(related.Review.Original, Is.SameAs(played));
            Assert.That(related.Review.PracticeChartHash, Is.EqualTo("different-chart"));
            Assert.That(related.Review.PracticeSection.Start, Is.EqualTo(23));
            related.Review.Complete(MistakeTimeline.Summarize(new[] { new MistakeSample(24, Sekai.Live.NoteResult.Miss, 100, null, null) },
                related.Review.PracticeSection, 8f));
            page.Show(played.WithMistakePractice(related.Review), null, _accent);
            Assert.That(page.Page, Is.EqualTo(2));
            Assert.That(Text(page, "Comparison"), Does.Contain("Related Song").And.Contain("MISS 1"));
        }

        [Test]
        public void PracticeQueueKeepsCompletedSectionsAndRetriesAnInterruptedSection()
        {
            PracticePlan plan = null;
            var page = ResultPage.Create(_canvas.transform, null, "返回", (_, practice) => plan = practice);
            var marks = new[]
            {
                new MistakeSample(5, Sekai.Live.NoteResult.Great, 15, null, null),
                new MistakeSample(9, Sekai.Live.NoteResult.Miss, 100, null, null)
            };
            PlayResult played = SettlementSamples.Create(SettlementExample.FirstClear)
                .WithMistakes(MistakeTimeline.Create(marks, 0, 18, 8f), "chart");

            page.Show(played, null, _accent);
            page.ShowPage(2, false);
            Button queue = page.GetComponentsInChildren<Button>().Single(button => button.name == "PracticeQueue");
            queue.onClick.Invoke();
            Assert.That(plan.Review.QueueIndex, Is.EqualTo(0));
            Assert.That(plan.Review.Section.Start, Is.EqualTo(8));

            page.Show(played.WithMistakePractice(plan.Review), null, _accent);
            queue.onClick.Invoke();
            Assert.That(plan.Review.QueueIndex, Is.EqualTo(0));

            var improved = new[] { new MistakeSample(9, Sekai.Live.NoteResult.Perfect, 0, null, null) };
            plan.Review.Complete(MistakeTimeline.Summarize(improved, plan.Review.Section, 8f));
            page.Show(played.WithMistakePractice(plan.Review), null, _accent);
            queue.onClick.Invoke();
            Assert.That(plan.Review.QueueIndex, Is.EqualTo(1));
            Assert.That(plan.Review.Section.End, Is.EqualTo(8));

            plan.Review.Complete(MistakeTimeline.Summarize(marks, plan.Review.Section, 8f));
            page.Show(played.WithMistakePractice(plan.Review), null, _accent);
            Assert.That(queue.interactable, Is.False);
            Assert.That(played.MistakeQueueResult(0)?.Accuracy, Is.EqualTo(1d));
            Assert.That(played.MistakeQueueResult(1)?.Accuracy, Is.EqualTo(.85d).Within(.001d));
        }

        [Test]
        public void GhostReportPagesAndUsesTheAudioOffsetForNonRankingPractice()
        {
            PracticePlan plan = null;
            var page = ResultPage.Create(_canvas.transform, null, "返回", (_, practice) => plan = practice);
            string key = new string('a', 64);
            var scores = new int[70];
            var opponentScores = new int[70];
            Array.Fill(scores, 100);
            Array.Fill(opponentScores, 150, 65, 5);
            var sample = SettlementSamples.Create(SettlementExample.FirstClear);
            PlayResult played = new PlayResult(PlayResultKind.Completed, false, "package", "Ghost Track", 20, default,
                settlement: sample.Settlement)
                .WithGhost(new GhostReplay(key, 7, scores, new int[scores.Length]),
                    new GhostReplay(key, 7, opponentScores, new int[scores.Length]), 1.25d);
            var marks = new[] { new MistakeSample(12, Sekai.Live.NoteResult.Miss, 100, null, null) };
            played.WithMistakes(MistakeTimeline.Create(marks, -1.25d, 35d, 8f), key);
            page.Show(played, null, _accent);
            Assert.That(page.HasTimingPage, Is.False);
            page.ShowPage(2, false);

            Assert.That(Text(page, "GhostReportPage"), Is.EqualTo("2 / 2"));
            Assert.That(Text(page, "GhostReportSummary"), Does.Contain("失分最多"));
            page.GetComponentsInChildren<Button>().Single(button => button.name == "GhostPrevious").onClick.Invoke();
            Assert.That(Text(page, "GhostReportPage"), Is.EqualTo("1 / 2"));
            page.GetComponentsInChildren<Button>().Single(button => button.name == "GhostNext").onClick.Invoke();
            page.GetComponentsInChildren<Button>().Single(button => button.name == "PracticeGhostSection").onClick.Invoke();
            Assert.That(plan.Review.PracticeChartHash, Is.EqualTo(key));
            Assert.That(plan.Review.GhostSectionIndex, Is.EqualTo(4));
            Assert.That(plan.StartSeconds, Is.EqualTo(30.75d));
            Assert.That(plan.UseClipLeadIn, Is.True);
            Assert.That(plan.RecordResult, Is.False);

            plan.Review.Complete(MistakeTimeline.Summarize(
                new[] { new MistakeSample(31, Sekai.Live.NoteResult.Miss, 100, null, null) }, plan.Review.Section, 8f));
            page.Show(played.WithMistakePractice(plan.Review), null, _accent);
            Assert.That(page.Page, Is.EqualTo(2));
            Assert.That(Text(page, "GhostReportPage"), Is.EqualTo("2 / 2"));
            Assert.That(Text(page, "GhostReportSummary"), Does.Contain("MISS 1"));
        }

        [Test]
        public void ASettledTierUpShowsTheGainAndTheNewBadge()
        {
            ResultPage page = Create();
            PlayResult played = SettlementSamples.Create(SettlementExample.NewChartAllPerfectTierUp);
            page.Show(played, null, _accent);
            Assert.That(Text(page, "Total"), Is.EqualTo("7,740"), "the total starts where it was");
            Assert.That(Text(page, "TierName"), Is.EqualTo(RankingTiers.Name(played.Settlement.Before.TierId)));

            page.Skip();

            Assert.That(Text(page, "Score"), Is.EqualTo("1,000,000"));
            Assert.That(Text(page, "Points"), Is.EqualTo("326"));
            Assert.That(Text(page, "Total"), Is.EqualTo("7,810"));
            Assert.That(ChipText(page, "Delta"), Is.EqualTo("+70"));
            Assert.That(ChipText(page, "Record"), Is.EqualTo(ResultCopy.NewRecord));
            Assert.That(ChipText(page, "TierUp"), Is.EqualTo(ResultCopy.TierUp));
            Assert.That(Text(page, "TierName"), Is.EqualTo(RankingTiers.Name(played.Settlement.After.TierId)));
            Assert.That(Text(page, "Mark"), Does.Contain("<color="), "ALL PERFECT runs through its own colors");
        }

        [Test]
        public void ReopeningARunDoesNotPlayItsUpgradeAgain()
        {
            ResultPage page = Create();
            PlayResult played = SettlementSamples.Create(SettlementExample.NewChartAllPerfectTierUp);
            page.Show(played, null, _accent);
            float first = page.Duration;
            page.Hide();

            page.Show(played, null, _accent);
            page.Seek(0f);

            Assert.That(page.Duration, Is.LessThan(first));
            Assert.That(Text(page, "TierName"), Is.EqualTo(RankingTiers.Name(played.Settlement.After.TierId)),
                "a reopened run shows the tier it reached from the start");
        }

        [Test]
        public void AFailedSaveKeepsTheTotalAndOffersToSaveAgain()
        {
            ResultPage page = Create();
            page.Show(SettlementSamples.Create(SettlementExample.SaveFailed), null, _accent);
            page.Skip();

            Assert.That(Text(page, "Status"), Is.EqualTo(ResultCopy.NotSaved));
            Assert.That(Text(page, "Total"), Is.EqualTo("285"));
            Assert.That(Find<Button>(page, "SaveRetry").gameObject.activeSelf, Is.True);
            Assert.That(Find<RectTransform>(page, "Delta").gameObject.activeSelf, Is.False, "no gain is shown until it is saved");

            // The sample was never written, so saving again finds nothing and the page stays as it was.
            Find<Button>(page, "SaveRetry").onClick.Invoke();
            Assert.That(Text(page, "Total"), Is.EqualTo("285"));
            Assert.That(Find<Button>(page, "SaveRetry").gameObject.activeSelf, Is.True);
        }

        [TestCase(SettlementExample.Auto, "自动演奏不计入 Ranking Score")]
        [TestCase(SettlementExample.Retired, "中途退出，本局不计入 Ranking Score")]
        public void AnExcludedRunShowsNoPointsAndItsReason(SettlementExample example, string reason)
        {
            ResultPage page = Create();
            page.Show(SettlementSamples.Create(example), null, _accent);
            page.Skip();

            Assert.That(Text(page, "Points"), Is.EqualTo("—"));
            Assert.That(Text(page, "Status"), Is.EqualTo(reason));
            Assert.That(Find<RectTransform>(page, "Record").gameObject.activeSelf, Is.False);
        }

        [Test]
        public void ALoadErrorShowsItsReasonAndTheCurrentTotal()
        {
            ResultPage page = Create();
            page.Show(PlayResult.FromLoadError("Broken", false, string.Empty, "找不到音乐文件。"), null, _accent);
            page.Skip();

            Assert.That(Text(page, "Body"), Is.EqualTo("找不到音乐文件。"));
            Assert.That(Find<RectTransform>(page, "Judgements").gameObject.activeSelf, Is.False);
            Assert.That(Text(page, "Total"), Is.EqualTo("0"));
            Assert.That(Text(page, "Status"), Is.EqualTo("无法加载曲包，本局未开始"));
            Assert.That(Find<Button>(page, "Retry").GetComponentInChildren<TextMeshProUGUI>().text, Is.EqualTo("重试"));
        }

        [TestCase(false, "这局的成绩没能记录，不计入 Ranking Score")]
        [TestCase(true, "自动演奏不计入 Ranking Score")]
        public void ANextSekaiEngineRunShowsItsJudgementsAsNotRecorded(bool auto, string reason)
        {
            var score = new Sekai.Core.Live.LiveScore { totalComboCount = 17, maxCombo = 17, totalScore = 1_000_000 };
            if (auto) score.autoCount = 17;
            else score.perfectCount = 17;
            var result = new PlayResult(PlayResultKind.Completed, auto, string.Empty, "Stage", 1, score).AsNextSekaiEngine();
            ResultPage page = Create();
            page.Show(result, null, _accent);
            page.Skip();

            Assert.That(Find<RectTransform>(page, "Judgements").gameObject.activeSelf, Is.True);
            Assert.That(Text(page, "Points"), Is.EqualTo("—"));
            Assert.That(Text(page, "Status"), Is.EqualTo(reason));
        }

        [Test]
        public void ARunAtAnotherRateIsMarkedInTheColorOfItsJudgementWindows()
        {
            ResultPage page = Create();
            page.Show(SettlementSamples.Create(SettlementExample.FirstClear), null, _accent);
            page.Skip();
            Assert.That(Find<RectTransform>(page, "Rate").gameObject.activeSelf, Is.False, "1x is not marked");

            page.Show(SettlementSamples.Create(SettlementExample.FirstClear).WithRate(2d, 2d, true), null, _accent);
            page.Skip();
            var label = Find<RectTransform>(page, "Rate").GetComponentInChildren<TextMeshProUGUI>(true);
            Assert.That(Find<RectTransform>(page, "Rate").gameObject.activeSelf, Is.True);
            Assert.That(label.text, Is.EqualTo("2x"));
            Assert.That((Color32)label.color, Is.EqualTo(RateCopy.WindowsFollow));

            page.Show(SettlementSamples.Create(SettlementExample.FirstClear).WithRate(0.7d, 1d, false), null, _accent);
            page.Skip();
            Assert.That(ChipText(page, "Rate"), Is.EqualTo("0.7x–1x"), "a practice that changed its rate shows the span");
            Assert.That((Color32)label.color, Is.EqualTo(RateCopy.WindowsKept));
        }

        [Test]
        public void ThePlayModesAreMarkedAfterManualAndWrapWhenTheLineIsFull()
        {
            ResultPage page = Create();
            page.Show(SettlementSamples.Create(SettlementExample.FirstClear), null, _accent);
            page.Skip();
            foreach (string mode in new[] { "Practice", "ConstantScroll", "Death", "Perfect" })
                Assert.That(Find<RectTransform>(page, "Mode-" + mode).gameObject.activeSelf, Is.False, mode);

            page.Show(SettlementSamples.Create(SettlementExample.FirstClear).WithModes(true, true, false, false).WithRate(0.7d, 1d, true),
                null, _accent);
            page.Skip();
            Assert.That(ChipText(page, "Mode-Practice"), Is.EqualTo("练习"));
            Assert.That(ChipText(page, "Mode-ConstantScroll"), Is.EqualTo("无变速"));
            Assert.That(Find<RectTransform>(page, "Mode-Death").gameObject.activeSelf, Is.False);
            var first = Find<RectTransform>(page, "Kind");
            var rate = Find<RectTransform>(page, "Rate");
            Assert.That(rate.gameObject.activeSelf, Is.True);
            Assert.That(rate.anchoredPosition.y, Is.LessThan(first.anchoredPosition.y), "the fifth chip goes to a second line");
            Assert.That(rate.anchoredPosition.x, Is.Zero);

            page.Show(SettlementSamples.Create(SettlementExample.FirstClear).WithModes(false, false, true, false), null, _accent);
            page.Skip();
            Assert.That(ChipText(page, "Mode-Death"), Is.EqualTo("死亡"));
            Assert.That(Find<RectTransform>(page, "Mode-Practice").gameObject.activeSelf, Is.False);
        }

        [Test]
        public void RatesAreWrittenShort()
        {
            Assert.That(RateCopy.Format(2d), Is.EqualTo("2x"));
            Assert.That(RateCopy.Format(0.75d), Is.EqualTo("0.75x"));
            Assert.That(RateCopy.Format(1.2d, 1.2d), Is.EqualTo("1.2x"));
            Assert.That(RateCopy.IsPlain(1d), Is.True);
        }

        [Test]
        public void BackAndRetryCloseThePageAndReportTheRun()
        {
            PlayResult retried = null;
            bool closed = false;
            ResultPage page = ResultPage.Create(_canvas.transform, result => retried = result, "返回曲库");
            page.OnClose = () => closed = true;
            PlayResult played = SettlementSamples.Create(SettlementExample.FirstClear);

            page.Show(played, null, _accent);
            Find<Button>(page, "Retry").onClick.Invoke();
            Assert.That(retried, Is.SameAs(played));
            Assert.That(page.IsOpen, Is.False);

            page.Show(played, null, _accent);
            Find<Button>(page, "Back").onClick.Invoke();
            Assert.That(closed, Is.True);
            Assert.That(page.IsOpen, Is.False);
        }

        [Test]
        public void AManualRunTurnsToItsTimingPageAndAnAutoRunHasNone()
        {
            ResultPage page = Create();
            PlayResult played = SettlementSamples.Create(SettlementExample.FirstClear);
            page.Show(played, null, _accent);
            Assert.That(page.HasTimingPage, Is.True);
            Assert.That(page.Page, Is.EqualTo(ResultPage.SUMMARY_PAGE));
            Assert.That(page.Timing.Root.gameObject.activeSelf, Is.False, "the timing page is not drawn under 总评");

            page.ShowPage(ResultPage.TIMING_PAGE, false);

            Assert.That(page.Page, Is.EqualTo(ResultPage.TIMING_PAGE));
            Assert.That(page.Timing.Root.gameObject.activeSelf, Is.True);
            Assert.That(Find<RectTransform>(page, "Summary").gameObject.activeSelf, Is.False);
            Assert.That(page.Timing.Bins, Is.GreaterThan(0).And.Matches<int>(bins => bins % 2 == 1), "a centre bin for on time");
            Assert.That(Text(page, "统计键数"), Is.EqualTo(ResultCopy.Number(played.Timing.Count)));
            int drawn = page.GetComponentsInChildren<TextMeshProUGUI>()
                .Where(label => label.name.StartsWith("Count", StringComparison.Ordinal))
                .Sum(label => int.Parse(label.text, System.Globalization.NumberStyles.AllowThousands,
                    System.Globalization.CultureInfo.InvariantCulture));
            Assert.That(drawn, Is.EqualTo(played.Timing.Count), "every hit is in a bar");
            Assert.That(Text(page, "滑反"), Is.EqualTo("—"), "a chart without flicks has nothing to swipe the wrong way");

            page.Show(SettlementSamples.Create(SettlementExample.SameChartFullCombo), null, _accent);
            page.ShowPage(ResultPage.TIMING_PAGE, false);
            Assert.That(Text(page, "滑反"), Is.EqualTo("3"));

            page.Show(SettlementSamples.Create(SettlementExample.Auto), null, _accent);

            Assert.That(page.HasTimingPage, Is.False);
            Assert.That(page.Page, Is.EqualTo(ResultPage.SUMMARY_PAGE), "a new run starts on 总评");
            Assert.That(Find<RectTransform>(page, "PageTabs").gameObject.activeSelf, Is.False);
            page.ShowPage(ResultPage.TIMING_PAGE, false);
            Assert.That(page.Page, Is.EqualTo(ResultPage.SUMMARY_PAGE));
        }

        [Test]
        public void ASidewaysSwipeTurnsThePageAndAnUpwardOneDoesNot()
        {
            ResultPage page = Create();
            page.Show(SettlementSamples.Create(SettlementExample.FirstClear), null, _accent);

            Swipe(page, new Vector2(0f, 800f));
            Assert.That(page.Page, Is.EqualTo(ResultPage.SUMMARY_PAGE));
            Swipe(page, new Vector2(-800f, 0f));
            Assert.That(page.Page, Is.EqualTo(ResultPage.TIMING_PAGE), "a finger moving left brings in the page on the right");
            Swipe(page, new Vector2(-800f, 0f));
            Assert.That(page.Page, Is.EqualTo(ResultPage.TIMING_PAGE), "there is no third page");
            Swipe(page, new Vector2(800f, 0f));
            Assert.That(page.Page, Is.EqualTo(ResultPage.SUMMARY_PAGE));
        }

        [TestCase(12.4f, 40, "整体偏晚 12 ms，可在设置 → 判定 →「通过预览进行详细设置」里调大判定延迟")]
        [TestCase(-9.6f, 40, "整体偏早 10 ms，可在设置 → 判定 →「通过预览进行详细设置」里调小判定延迟")]
        [TestCase(3f, 40, "整体准时，判定延迟不用调整")]
        [TestCase(20f, 10, "命中较少，还看不出偏向")]
        [TestCase(20f, 0, "")]
        public void TheAdviceFollowsTheMeanOfEnoughHits(float mean, int hits, string advice)
        {
            var timing = new HitTimingSummary(Enumerable.Repeat(mean, hits).ToArray(), new byte[hits], 8f);
            Assert.That(ResultTimingView.AdviceFor(null, timing), Is.EqualTo(advice));
            PlayResult faster = SettlementSamples.Create(SettlementExample.FirstClear).WithRate(1.5d, 1.5d, true);
            if (hits >= ResultTimingView.ADVICE_MIN_HITS)
                Assert.That(ResultTimingView.AdviceFor(faster, timing), Is.Empty, "at another rate an offset is in the chart's time");
        }

        /// <summary>A drag on the page by <paramref name="by"/> screen units, in three moves.</summary>
        private static void Swipe(ResultPage page, Vector2 by)
        {
            var from = new Vector2(1200f, 500f);
            var data = new PointerEventData(null) { pointerId = 1, pressPosition = from, position = from };
            page.OnBeginDrag(data);
            data.position = from + by * 0.1f;
            page.OnDrag(data);
            data.position = from + by;
            page.OnDrag(data);
            page.OnEndDrag(data);
        }

        private ResultPage Create() => ResultPage.Create(_canvas.transform, null, "返回曲库");

        private static RankingSettlement Excluded(RankingEligibility eligibility)
        {
            var standing = new RankingStanding(0, null, null);
            return new RankingSettlement("id", "key", eligibility, HistorySaveState.NotRecorded, ClearAward.None, 0, standing, standing);
        }

        private static T Find<T>(ResultPage page, string name) where T : Component
        {
            return page.GetComponentsInChildren<T>(true).Single(component => component.name == name);
        }

        private static string Text(ResultPage page, string name) => Find<TextMeshProUGUI>(page, name).text;

        private static string ChipText(ResultPage page, string name)
        {
            return Find<RectTransform>(page, name).GetComponentInChildren<TextMeshProUGUI>(true).text;
        }
    }
}
