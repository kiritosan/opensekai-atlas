using System.Linq;
using System.Reflection;
using LitMotion;
using NUnit.Framework;
using OpenSekai.App.Playback;
using OpenSekai.App.UI;
using OpenSekai.Shared.Live.Simulation;
using Sekai;
using Sekai.Live;
using TMPro;
using UnityEngine;

namespace OpenSekai.Tests.EditMode
{
    /// <summary>
    /// 预览调整 (the timing preview on the settings' 判定 page) and 延迟统计 (the result page's timing page):
    /// what can be pinned down without a running player loop. The preview leaves nothing behind when it
    /// closes, so it opens again as new; the result page's bars grow in once and settle however often asked.
    /// </summary>
    public sealed class TimingPreviewTests
    {
        private GameObject _canvas;
        private bool _previousPause;
        private float _previousVolume;
        private Texture2D _texture;
        private Sprite _sprite;

        [SetUp]
        public void SetUp()
        {
            _previousPause = AudioListener.pause;
            AudioListener.pause = false;
            _previousVolume = UiSound.Volume;
            UiSound.Volume = 0f;
            _canvas = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            ((RectTransform)_canvas.transform).sizeDelta = new Vector2(1920f, 1080f);
            _texture = new Texture2D(16, 16);
            _sprite = Sprite.Create(_texture, new Rect(0f, 0f, 16f, 16f), new Vector2(0.5f, 0.5f), 100f);
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_canvas);
            // The lane's click track: outside play, the lane is never awake, so its OnDestroy does not run.
            foreach (AudioClip clip in Resources.FindObjectsOfTypeAll<AudioClip>().Where(clip => clip.name == "TimingPreviewKnocks").ToArray())
                UnityEngine.Object.DestroyImmediate(clip);
            UnityEngine.Object.DestroyImmediate(_sprite);
            UnityEngine.Object.DestroyImmediate(_texture);
            UiSound.Volume = _previousVolume;
            AudioListener.pause = _previousPause;
        }

        [Test]
        public void ClosingThePreviewLeavesNothingBehindForTheNextOpen()
        {
            TimingPreviewPanel panel = CreatePanel(out TimingPreviewLane lane);
            try
            {
                panel.Open(Settings(), 0f, 0f);
                Assert.That(panel.IsOpen, Is.True);
                Assert.That(AudioListener.pause, Is.True, "menu music and previews would play over the clicks");
                Assert.That(Measure(panel), Is.EqualTo("尚未点击"));

                Play(lane);
                Tap(lane, TimingPreviewLane.BEAT + 0.02d);
                Tap(lane, TimingPreviewLane.BEAT + 0.03d);
                Tap(lane, 2d * TimingPreviewLane.BEAT + 0.5d);
                Assert.That(Hits(lane), Is.EqualTo(2), "a note counts once; a late tap still within the window counts");
                Assert.That(Markers(lane), Is.EqualTo(2));
                Assert.That(Measure(panel), Does.StartWith("平均 +260.0 ms"));

                panel.Cancel();
                Assert.That(panel.IsOpen, Is.False);
                Assert.That(AudioListener.pause, Is.False, "the other sounds carry on");
                Assert.That(Markers(lane), Is.Zero);
                Assert.That(lane.GetComponentsInChildren<UnityEngine.UI.Image>(true)
                    .Where(image => image.name.StartsWith("Note")).Any(image => image.enabled), Is.False);

                panel.Open(Settings(), 0f, 0f);
                Assert.That(AudioListener.pause, Is.True);
                Assert.That(Measure(panel), Is.EqualTo("尚未点击"), "the taps of the last opening are gone");
                Assert.That(Hits(lane), Is.Zero);
                Assert.That(Markers(lane), Is.Zero);

                Play(lane);
                Tap(lane, TimingPreviewLane.BEAT + 0.02d);
                Assert.That(Hits(lane), Is.EqualTo(1), "the note hit last time counts again");
                Assert.That(Measure(panel), Does.StartWith("平均 +20.0 ms"));
                panel.Cancel();
                Assert.That(AudioListener.pause, Is.False);
            }
            finally
            {
                panel.Dispose();
            }
        }

        [Test]
        public void ThePreviewGivesBackAPauseItDidNotMakeAndSurvivesOpeningTwice()
        {
            TimingPreviewPanel panel = CreatePanel(out _);
            try
            {
                AudioListener.pause = true;
                panel.Open(Settings(), 0f, 0f);
                panel.Cancel();
                Assert.That(AudioListener.pause, Is.True, "it was paused before the preview opened");

                AudioListener.pause = false;
                panel.Open(Settings(), 0f, 0f);
                panel.Open(Settings(), 0f, 0f);
                panel.Back();
                Assert.That(panel.IsOpen, Is.False);
                Assert.That(AudioListener.pause, Is.False, "a second open does not take the preview's own pause for the old one");
                Assert.DoesNotThrow(panel.Cancel, "cancelling a closed preview does nothing");

                panel.Open(Settings(), 0f, 0f);
            }
            finally
            {
                panel.Dispose();
            }

            Assert.That(AudioListener.pause, Is.False, "disposing an open preview gives the pause back");
        }

        [Test]
        public void APassedNoteWaitsOnTheLineAsLongAsATapCanCountForIt()
        {
            float offsetTime = LiveConfig.NoteDisplayOffsetTimeFor(6f);
            const long NOTE = 3;
            float due = (float)(NOTE * TimingPreviewLane.BEAT);
            foreach (float late in new[] { 0.1f, 0.5f, 0.85f })
            {
                Assert.That(TimingPreviewLane.IsPending(NOTE, due + late), Is.True, late + " s late");
                Assert.That(TimingPreviewLane.NotePlace(NOTE, due + late, offsetTime, out float y, out float progress), Is.True);
                Assert.That(progress, Is.EqualTo(1f), "on the line, not below the lane");
                Assert.That(y, Is.EqualTo(TimingPreviewLane.LineY).Within(1e-4f));
                Assert.That(TapCalibration.TryMatch(due + late, TimingPreviewLane.BEAT, out long note, out _,
                    TimingPreviewLane.CALIBRATION_MATCH_SECONDS), Is.True);
                Assert.That(note, Is.EqualTo(NOTE), "the drawn note is the one the tap counts for");
            }

            float gone = due + (float)TimingPreviewLane.CALIBRATION_MATCH_SECONDS + 0.05f;
            Assert.That(TimingPreviewLane.IsPending(NOTE, gone), Is.False, "the note goes when a tap can no longer count for it");
            Assert.That(TimingPreviewLane.NotePlace(NOTE, due - 0.5f, offsetTime, out _, out float coming), Is.True);
            Assert.That(coming, Is.LessThan(1f), "an early note is still above the line");
        }

        [Test]
        public void APassedNoteGoesWhenTheJudgeClockLeavesItsWindowWhateverTheViewLead()
        {
            const long NOTE = 3;
            double due = NOTE * TimingPreviewLane.BEAT;
            foreach (var compensation in new[] { new TimingCompensation(0f, 200f, 0f), new TimingCompensation(0f, -150f, 80f) })
            {
                foreach (float timeline in new[] { (float)due + 0.3f, (float)due + 0.85f, (float)due + 1.1f })
                {
                    float logic = compensation.LogicTime(timeline);
                    bool counts = TapCalibration.TryMatch(logic, TimingPreviewLane.BEAT, out long note, out _,
                        TimingPreviewLane.CALIBRATION_MATCH_SECONDS) && note == NOTE;
                    // Drawn exactly while a tap now would count for it: no target nothing hits, no hit on an empty lane.
                    Assert.That(TimingPreviewLane.IsPending(NOTE, logic), Is.EqualTo(counts),
                        $"lead {compensation.ViewLeadSeconds:F2} s, {timeline - due:F2} s after the note");
                }
            }
        }

        [Test]
        public void AnEarlyTapCountsOnlyForANoteAlreadyOnScreen()
        {
            const long NOTE = 3;
            float due = (float)(NOTE * TimingPreviewLane.BEAT);
            float noCover = LiveConfig.SpawnPosition.y;
            float fast = LiveConfig.NoteDisplayOffsetTimeFor(12f);
            // The earliest tap the match window takes that finds the note not yet drawn.
            float early = -1f;
            for (float before = 0.89f; before > 0f; before -= 0.01f)
            {
                if (!TimingPreviewLane.IsShown(NOTE, due - before, fast, noCover))
                {
                    early = before;
                    break;
                }
            }

            Assert.That(early, Is.GreaterThan(0f), "at the fastest flow a note comes in inside the match window");
            Assert.That(TapCalibration.TryMatch(due - early, TimingPreviewLane.BEAT, out long note, out _,
                TimingPreviewLane.CALIBRATION_MATCH_SECONDS) && note == NOTE, Is.True, "the window alone would count the tap");
            Assert.That(TimingPreviewLane.IsShown(NOTE, due - 0.05f, fast, noCover), Is.True, "once in, it counts");
            Assert.That(TimingPreviewLane.IsShown(NOTE, due - early, LiveConfig.NoteDisplayOffsetTimeFor(6f), noCover), Is.True,
                "at a slower flow the same tap finds it on screen");
            Assert.That(TimingPreviewLane.IsShown(NOTE, due - 0.05f, fast, TimingPreviewLane.LineY - 0.01f), Is.False,
                "a note still behind the cover is not on screen either");
        }

        [Test]
        public void TheTimingBarsGrowInOnceAndSettleAsOften()
        {
            var clock = new ManualMotionDispatcher();
            IMotionScheduler previous = HomeMotion.CaptureScheduler;
            HomeMotion.CaptureScheduler = clock.Scheduler;
            RectTransform page = LibraryUi.CreateRect("Timing", _canvas.transform);
            var view = new ResultTimingView(page);
            try
            {
                view.Bind(SettlementSamples.Create(SettlementExample.FirstClear));
                Assert.That(view.Bins, Is.GreaterThan(0));
                Assert.That(Tallest(view), Is.Zero, "bound with its bars down");

                view.Reveal();
                clock.Update(0.3d);
                float growing = Tallest(view);
                Assert.That(growing, Is.GreaterThan(0f).And.LessThan(1f));
                view.Reveal();
                clock.Update(0.05d);
                Assert.That(Tallest(view), Is.GreaterThanOrEqualTo(growing), "a second reveal does not start again from nothing");
                clock.Update(5d);
                Assert.That(Tallest(view), Is.EqualTo(1f).Within(1e-4f));

                view.Settle();
                float[] settled = Heights(view);
                view.Settle();
                view.Reveal();
                clock.Update(0.1d);
                Assert.That(Heights(view), Is.EqualTo(settled), "settled bars stay as they are");

                view.Bind(SettlementSamples.Create(SettlementExample.SameChartFullCombo));
                Assert.That(Tallest(view), Is.Zero, "a new run starts with its bars down");
                view.Settle();
                Assert.That(Tallest(view), Is.EqualTo(1f).Within(1e-4f));

                view.Bind(SettlementSamples.Create(SettlementExample.Auto));
                Assert.DoesNotThrow(view.Reveal, "a run without hits has nothing to grow");
                Assert.DoesNotThrow(view.Settle);
            }
            finally
            {
                view.Dispose();
                HomeMotion.CaptureScheduler = previous;
            }
        }

        private TimingPreviewPanel CreatePanel(out TimingPreviewLane lane)
        {
            RectTransform root = LibraryUi.CreateRect("TimingPreview", _canvas.transform);
            LibraryUi.Stretch(root);
            var panel = new TimingPreviewPanel(root, null);
            lane = root.GetComponentInChildren<TimingPreviewLane>(true);
            Assert.That(lane, Is.Not.Null);
            return panel;
        }

        private static LiveSettingData Settings() => new LiveSettingData
        {
            NoteSpeed = 6f,
            AudioLatencyMs = 0f,
            VisualLatencyMs = 0f,
            JudgeOffsetMs = 0f,
        };

        /// <summary>
        /// What the first frames after opening do without a player loop: the click track is heard (the clock
        /// starts at its first sample) and the note to draw has come.
        /// </summary>
        private void Play(TimingPreviewLane lane)
        {
            lane.SetLook(PreviewNoteLook.WithBody(_sprite, new Rect(2f, 2f, 12f, 12f)));
            Field(lane, "_synced").SetValue(lane, true);
        }

        /// <summary>A tap at click-track time <paramref name="clock"/>, as the touch's own timestamp reaches the lane.</summary>
        private static void Tap(TimingPreviewLane lane, double clock) =>
            typeof(TimingPreviewLane).GetMethod("Tap", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(lane, new object[] { clock });

        private static int Hits(TimingPreviewLane lane) => ((long[])Field(lane, "_hits").GetValue(lane)).Count(note => note >= 0);

        private static int Markers(TimingPreviewLane lane) =>
            lane.GetComponentsInChildren<Transform>(true).Count(child => child.name.StartsWith("Hit") && child.name != "HitSounds"
                && child.gameObject.activeSelf);

        private static string Measure(TimingPreviewPanel panel)
        {
            var root = (RectTransform)typeof(TimingPreviewPanel).GetField("_root", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(panel);
            return root.GetComponentsInChildren<TextMeshProUGUI>(true).Single(label => label.name == "Measure").text;
        }

        private static FieldInfo Field(object owner, string name) =>
            owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);

        private static float[] Heights(ResultTimingView view) =>
            Enumerable.Range(0, view.Bins).Select(i => ((RectTransform)view.Root.Find("Histogram/Chart/Bar" + i)).anchorMax.y).ToArray();

        private static float Tallest(ResultTimingView view) => Heights(view).Max();
    }
}
