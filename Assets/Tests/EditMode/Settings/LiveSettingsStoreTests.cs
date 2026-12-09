using System;
using System.IO;
using NUnit.Framework;
using OpenSekai.Shared.Settings;
using Sekai;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.Tests.EditMode.Settings
{
    /// <summary>
    /// LiveSettingsStore takes its path in the constructor, so it can be exercised against a
    /// temporary file: defaults, persistence, and corrupt files.
    /// </summary>
    public class LiveSettingsStoreTests
    {
        private string _root;
        private string _path;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "opensekai-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _path = Path.Combine(_root, "LiveSettingData.json");
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Test]
        public void MissingFileYieldsDefaults()
        {
            LiveSettingData loaded = new LiveSettingsStore(_path).Load();

            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded.NoteSkinIndex, Is.EqualTo(0));
        }

        [Test]
        public void LegacyNoteShowRateKeepsItsInvertedJsonValue()
        {
            File.WriteAllText(_path, "{\"_noteShowRate\":0.25}");
            var store = new LiveSettingsStore(_path);
            var settings = store.Load();
            Assert.That(settings.NoteShowRate, Is.EqualTo(0.75f));
            Assert.That(settings.AccuracyBarHeight, Is.EqualTo(1f));
            Assert.That(settings.UseSubtractiveScore, Is.False);
            Assert.That(settings.ShowFastLate, Is.False);
            Assert.That(settings.ShowFlickMiss, Is.False);
            settings.NoteShowRate = 0.5f;
            Assert.That(store.Save(settings), Is.True);
            var saved = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(_path));
            Assert.That((float)saved["_noteShowRate"], Is.EqualTo(0.5f));
            Assert.That(saved.Property("NoteShowRate"), Is.Null);
        }

        [TestCase("{}", 1f)]
        [TestCase("{\"NoteAlpha\":0}", 1f)]
        [TestCase("{\"NoteAlpha\":0.4}", 0.4f)]
        public void LongNoteBodyOpacityPreservesLegacyAppearanceAndCanBeHidden(string json, float expected)
        {
            File.WriteAllText(_path, json);
            var store = new LiveSettingsStore(_path);
            var settings = store.Load();
            Assert.That(settings.LongNoteBodyOpacity, Is.EqualTo(expected));
            settings.LongNoteBodyOpacity = 0f;
            Assert.That(store.Save(settings), Is.True);
            var nextPlay = new LiveSettingsStore(_path).CaptureSnapshot().ToLegacyData();
            Assert.That(nextPlay.LongNoteBodyOpacity, Is.Zero);
        }

        [TestCase("{}", 0.6f)]
        [TestCase("{\"GuideAlpha\":0}", 0.6f)]
        [TestCase("{\"GuideAlpha\":0.3}", 0.3f)]
        public void GuideOpacityKeepsLegacyAlphaAndCanBeHidden(string json, float expected)
        {
            File.WriteAllText(_path, json);
            var store = new LiveSettingsStore(_path);
            var settings = store.Load();
            Assert.That(settings.GuideOpacity, Is.EqualTo(expected));
            settings.GuideOpacity = 0f;
            Assert.That(store.Save(settings), Is.True);
            var nextPlay = new LiveSettingsStore(_path).CaptureSnapshot().ToLegacyData();
            Assert.That(nextPlay.GuideOpacity, Is.Zero);
        }

        [Test]
        public void BackgroundBrightnessDefaultsToFullAndPersistsIndependentlyOfMovieBrightness()
        {
            File.WriteAllText(_path, "{\"MovieBrightness\":0.4}");
            var store = new LiveSettingsStore(_path);
            var settings = store.Load();
            Assert.That(settings.Brightness, Is.EqualTo(1f));
            settings.Brightness = 0f;
            Assert.That(store.Save(settings), Is.True);
            var nextPlay = new LiveSettingsStore(_path).CaptureSnapshot().ToLegacyData();
            Assert.That(nextPlay.Brightness, Is.Zero);
            Assert.That(nextPlay.MovieBrightness, Is.EqualTo(0.4f));
        }

        [Test]
        public void TwoDMovieSwitchIsOnByDefaultAndTurningItOffKeepsChartsOffTheirMovie()
        {
            var store = new LiveSettingsStore(_path);
            LiveSettingData settings = store.Load();
            Assert.That(settings.UsesCustomMusicScore2DMVBackground, Is.True);
            Assert.That(OpenSekai.App.Playback.LegacyLiveBootAdapter.ResolveCategory(settings), Is.EqualTo(MusicCategory.mv_2d));

            settings.UsesCustomMusicScore2DMVBackground = false;
            Assert.That(store.Save(settings), Is.True);
            var nextPlay = new LiveSettingsStore(_path).CaptureSnapshot().ToLegacyData();
            Assert.That(nextPlay.UsesCustomMusicScore2DMVBackground, Is.False);
            Assert.That(OpenSekai.App.Playback.LegacyLiveBootAdapter.ResolveCategory(nextPlay), Is.EqualTo(MusicCategory.image),
                "without the 2D MV category the background never starts the chart's movie");
        }

        [Test]
        public void CompanionLayoutMigratesOffsetsAndKeepsAnExplicitPlacement()
        {
            File.WriteAllText(_path, "{\"CompanionOffsetX\":-0.1,\"CompanionOffsetY\":0.15}");
            var store = new LiveSettingsStore(_path);
            LiveSettingData settings = store.Load();
            Assert.That(settings.CompanionVoiceEnabled, Is.True);
            Assert.That(settings.CompanionVoiceVolume, Is.EqualTo(1f));
            Assert.That(settings.CompanionScale, Is.EqualTo(1f));
            Assert.That(settings.CompanionPositionX, Is.EqualTo(.83f).Within(.001f));
            Assert.That(settings.CompanionPositionY, Is.EqualTo(.72f).Within(.001f));
            Assert.That(settings.CompanionLayer, Is.EqualTo(LiveSettingData.CompanionLayerType.BehindLane));

            settings.CompanionVoiceEnabled = false;
            settings.CompanionVoiceVolume = .3f;
            settings.CompanionScale = 2.5f;
            settings.CompanionPositionX = 0f;
            settings.CompanionPositionY = 1.5f;
            settings.CompanionLayer = LiveSettingData.CompanionLayerType.InFrontOfLane;
            Assert.That(store.Save(settings), Is.True);
            var snapshot = new LiveSettingsStore(_path).CaptureSnapshot().ToLegacyData();
            Assert.That(snapshot.CompanionVoiceEnabled, Is.False);
            Assert.That(snapshot.CompanionVoiceVolume, Is.EqualTo(.3f));
            Assert.That(snapshot.CompanionScale, Is.EqualTo(2.5f));
            Assert.That(snapshot.CompanionPositionX, Is.Zero);
            Assert.That(snapshot.CompanionPositionY, Is.EqualTo(1f));
            Assert.That(snapshot.CompanionLayer, Is.EqualTo(LiveSettingData.CompanionLayerType.InFrontOfLane));
        }

        [Test]
        public void CompanionMovesAcrossTheScreenAndKeepsGrowingAtTheEdges()
        {
            var safe = new Rect(40f, 20f, 1440f, 960f);
            var size = new Vector2(.9f, 1f);
            var settings = new LiveSettingData { CompanionPositionX = 0f, CompanionPositionY = 0f };
            Rect left = LiveCompanionLayout.Frame(safe, size, settings);

            settings.CompanionPositionX = .5f;
            settings.CompanionPositionY = .5f;
            Rect center = LiveCompanionLayout.Frame(safe, size, settings);
            Assert.That(center.center.x, Is.EqualTo(safe.center.x).Within(.001f));
            Assert.That(center.center.y, Is.EqualTo(safe.center.y).Within(.001f));
            Assert.That(center.size, Is.EqualTo(left.size));

            settings.CompanionPositionX = 1f;
            settings.CompanionPositionY = 1f;
            Rect right = LiveCompanionLayout.Frame(safe, size, settings);
            settings.CompanionScale = 1.5f;
            Rect big = LiveCompanionLayout.Frame(safe, size, settings);
            settings.CompanionScale = 2.8f;
            Rect maximum = LiveCompanionLayout.Frame(safe, size, settings);
            Assert.That(big.height, Is.GreaterThan(right.height));
            Assert.That(maximum.height, Is.GreaterThan(big.height));
            Assert.That(maximum.xMax, Is.LessThan(safe.xMax));
            Assert.That(maximum.yMax, Is.LessThan(safe.yMax));

            Vector2 placement = LiveCompanionLayout.PositionAt(safe, maximum.size, maximum.center);
            Assert.That(placement.x, Is.EqualTo(1f).Within(.001f));
            Assert.That(placement.y, Is.EqualTo(1f).Within(.001f));
        }

        [Test]
        public void CompanionVoiceFollowsItsOwnVolumeAndMasterGain()
        {
            var volume = new VolumeService();
            volume.Set(.8f, .5f, 0f);
            Assert.That(volume.Note, Is.Zero);
            Assert.That(volume.CompanionVoice(.5f), Is.EqualTo(.3f).Within(.001f));

            volume.Set(.8f, 1f, 1f);
            Assert.That(volume.CompanionVoice(.5f), Is.EqualTo(.3f).Within(.001f));
            Assert.That(volume.CompanionVoice(0f), Is.Zero);
        }

        [Test]
        public void SavedValuesComeBack()
        {
            var store = new LiveSettingsStore(_path);
            LiveSettingData data = store.Load();
            data.NoteSkinIndex = 1;
            data.NoteSeIndex = 1;
            data.NoteEffect = 1;
            data.FrameRateLimit = 120;
            data.RenderResolution = 1080;
            data.UseSubtractiveScore = true;
            data.ShowFastLate = true;
            data.AccuracyBarHeight = 0f;
            data.NoteEffect = 2;
            Assert.That(store.Save(data), Is.True);

            LiveSettingData reloaded = new LiveSettingsStore(_path).Load();

            Assert.That(reloaded.NoteSkinIndex, Is.EqualTo(1));
            Assert.That(reloaded.NoteSeIndex, Is.EqualTo(1));
            Assert.That(reloaded.NoteEffect, Is.EqualTo(2));
            Assert.That(reloaded.FrameRateLimit, Is.EqualTo(120));
            Assert.That(reloaded.RenderResolution, Is.EqualTo(1080));
            Assert.That(reloaded.UseSubtractiveScore, Is.True);
            Assert.That(reloaded.ShowFastLate, Is.True);
            Assert.That(reloaded.AccuracyBarHeight, Is.Zero);
            Assert.That(reloaded.ShowFlickMiss, Is.False);
        }

        [Test]
        public void TheStageFrameDefaultsToTheDesignedStageAndComesBackClamped()
        {
            var store = new LiveSettingsStore(_path);
            LiveSettingData data = store.Load();
            Assert.That(data.StageScale, Is.EqualTo(1f));
            Assert.That(data.StageOffsetX, Is.Zero);
            Assert.That(data.StageOffsetY, Is.Zero);

            data.StageScale = 0.8f;
            data.StageOffsetX = 0.12f;
            data.StageOffsetY = -0.07f;
            Assert.That(store.Save(data), Is.True);
            LiveSettingData reloaded = new LiveSettingsStore(_path).CaptureSnapshot().ToLegacyData();
            Assert.That(reloaded.StageScale, Is.EqualTo(0.8f));
            Assert.That(reloaded.StageOffsetX, Is.EqualTo(0.12f));
            Assert.That(reloaded.StageOffsetY, Is.EqualTo(-0.07f));

            File.WriteAllText(_path, "{\"StageScale\":9,\"StageOffsetX\":-3,\"StageOffsetY\":3}");
            LiveSettingData outOfRange = new LiveSettingsStore(_path).Load();
            Assert.That(outOfRange.StageScale, Is.EqualTo(LiveSettingData.MAX_STAGE_SCALE));
            Assert.That(outOfRange.StageOffsetX, Is.EqualTo(-LiveSettingData.MAX_STAGE_OFFSET));
            Assert.That(outOfRange.StageOffsetY, Is.EqualTo(LiveSettingData.MAX_STAGE_OFFSET));
            outOfRange.StageScale = float.NaN;
            Assert.That(outOfRange.StageScale, Is.EqualTo(1f));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LegacyCaptionPreferenceSplitsIntoIndependentSwitches(bool enabled)
        {
            File.WriteAllText(_path, enabled ? "{\"IsFastLateFlick\":true}" : "{\"IsFastLateFlick\":false}");
            var store = new LiveSettingsStore(_path);
            var settings = store.Load();
            Assert.That(settings.ShowFastLate, Is.EqualTo(enabled));
            Assert.That(settings.ShowFlickMiss, Is.EqualTo(enabled));

            settings.ShowFlickMiss = !enabled;
            Assert.That(store.Save(settings), Is.True);
            Assert.That(File.ReadAllText(_path), Does.Not.Contain("IsFastLateFlick"));
            var nextPlay = new LiveSettingsStore(_path).CaptureSnapshot().ToLegacyData();
            Assert.That(nextPlay.ShowFastLate, Is.EqualTo(enabled));
            Assert.That(nextPlay.ShowFlickMiss, Is.EqualTo(!enabled));
        }

        [Test]
        public void SaveCreatesTheDirectory()
        {
            string nested = Path.Combine(_root, "a", "b", "settings.json");
            var store = new LiveSettingsStore(nested);

            Assert.That(store.Save(new LiveSettingData { NoteSkinIndex = 1 }), Is.True);
            Assert.That(File.Exists(nested), Is.True);
        }

        [Test]
        public void FollowDisplayPersistsAfterChangingFrom120Hz()
        {
            File.WriteAllText(_path, "{ \"FrameRateLimit\": 120, \"Use120FPS\": true }");
            var store = new LiveSettingsStore(_path);
            var settings = store.Load();
            settings.FrameRateLimit = 0;
            Assert.That(store.Save(settings), Is.True);
            Assert.That(new LiveSettingsStore(_path).Load().FrameRateLimit, Is.Zero);
        }

        [Test]
        public void TheOldFrameShiftMigratesToAnAudioLatencyOnce()
        {
            // The old "判定延迟" of -1.5 frames moved the clock back 25 ms: an audio latency of 25 ms.
            File.WriteAllText(_path, "{ \"TimingAdjustData\": -1.5 }");

            var store = new LiveSettingsStore(_path);
            LiveSettingData loaded = store.Load();
            Assert.That(loaded.AudioLatencyMs, Is.EqualTo(25f).Within(1e-3f));
            Assert.That(loaded.TimingAdjustData, Is.Zero, "the old value is consumed, not applied twice");

            store.Save(loaded);
            LiveSettingData reloaded = new LiveSettingsStore(_path).Load();
            Assert.That(reloaded.AudioLatencyMs, Is.EqualTo(25f).Within(1e-3f));
        }

        [Test]
        public void AnAudioLatencyAlreadySetWinsOverTheOldFrameShift()
        {
            File.WriteAllText(_path, "{ \"TimingAdjustData\": 2, \"AudioLatencyMs\": 40 }");

            LiveSettingData loaded = new LiveSettingsStore(_path).Load();
            Assert.That(loaded.AudioLatencyMs, Is.EqualTo(40f));
            Assert.That(loaded.TimingAdjustData, Is.Zero);
        }

        [Test]
        public void TheThreeCompensationsComeBack()
        {
            var store = new LiveSettingsStore(_path);
            LiveSettingData data = store.Load();
            data.AudioLatencyMs = 30f;
            data.VisualLatencyMs = 20f;
            data.JudgeOffsetMs = -10f;
            store.Save(data);

            LiveSettingData reloaded = new LiveSettingsStore(_path).Load();
            Assert.That(reloaded.AudioLatencyMs, Is.EqualTo(30f));
            Assert.That(reloaded.VisualLatencyMs, Is.EqualTo(20f));
            Assert.That(reloaded.JudgeOffsetMs, Is.EqualTo(-10f));
        }

        [Test]
        public void CorruptFileFallsBackToDefaults()
        {
            File.WriteAllText(_path, "{ this is not json");

            LiveSettingData loaded = new LiveSettingsStore(_path).Load();

            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded.NoteSkinIndex, Is.EqualTo(0));
        }

        [Test]
        public void NullPathIsRejected()
        {
            Assert.That(() => new LiveSettingsStore(null), Throws.TypeOf<ArgumentNullException>());
        }

        [Test]
        public void SaveNullStoresDefaults()
        {
            var store = new LiveSettingsStore(_path);

            Assert.That(store.Save(null), Is.True);
            Assert.That(store.Load().NoteSkinIndex, Is.EqualTo(0));
        }
    }
}
