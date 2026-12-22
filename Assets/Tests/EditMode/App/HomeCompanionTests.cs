using System;
using System.Linq;
using System.IO;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Scoring;
using Sekai;
using Sekai.Live;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.Tests.EditMode
{
    public sealed class HomeCompanionTests
    {
        [Test]
        public void SamplingCadenceLimitsWorkWithoutCatchUpBursts()
        {
            foreach (int hz in new[] { 60, 90, 120, 144 })
            foreach (int cap in new[] { 15, 30, 60 })
            {
                var clock = new CompanionCadence();
                int frames = 0;
                for (int i = 0; i < hz * 10; i++)
                    if (clock.Due(1f / hz, cap)) frames++;
                Assert.AreEqual(cap * 10, frames, $"hz={hz}, cap={cap}");
                Assert.IsTrue(clock.Due(1, cap));
                Assert.IsFalse(clock.Due(0, cap));
            }
            Assert.AreEqual(15, CompanionStage.PreviewLimit(0, false, true));
            Assert.AreEqual(15, CompanionStage.PreviewLimit(0, true, false));
            Assert.AreEqual(30, CompanionStage.PreviewLimit(0, false, false));
            Assert.AreEqual(60, CompanionStage.PreviewLimit(60, true, true));
        }

        [Test]
        public void CharacterIdentityUsesExplicitPackAndRoleOnly()
        {
            var group = new MaterialPackGroup { Id = "skin" };
            group.Sprites[MaterialHudSlots.COMPANION_IDLE] = new MaterialSpriteSlot
            {
                Script = new CompanionScript { CharacterId = "singer", CharacterName = "Singer", CostumeId = "blue" }
            };
            Assert.AreEqual("demo/singer", HomeCompanionPanel.RoleOf("demo", group));
            group.Sprites[MaterialHudSlots.COMPANION_IDLE].Script.CharacterName = "Renamed";
            Assert.AreEqual("demo/singer", HomeCompanionPanel.RoleOf("demo", group));
            Assert.AreEqual("demo-part2/singer", HomeCompanionPanel.RoleOf("demo-part2", group));
        }

        [Test]
        public void PerformanceChoicesAreStagedPerOutfitAndClampAfterUpdates()
        {
            var book = new CompanionBook();
            var prefs = book.SettingsFor("hero");
            prefs.Performances["a"] = new CompanionPreferences.Performance { Mode = CompanionPerformanceMode.Fixed, Start = 3 };
            book.SetSettings("hero", prefs);
            var saved = CompanionBook.Decode(book.Encode()).SettingsFor("hero");
            var draft = saved.ForOutfit("a", 2);
            Assert.AreEqual(2, draft.Start);
            draft.Start = 1;
            Assert.AreEqual(3, saved.ForOutfit("a", 4).Start);
            Assert.AreEqual(CompanionPerformanceMode.Automatic, saved.ForOutfit("b", 1).Mode);
        }

        [Test]
        public void SongTimelineUsesChartSecondsAndCanSeekBackward()
        {
            var times = Enumerable.Range(0, 121).Select(i => i + 10d).ToArray();
            var cues = CompanionTimeline.Build(ChartPatterns.Analyze(times, times, 0), 3);
            Assert.AreEqual(3, cues.Length);
            Assert.IsTrue(cues[0] >= 31 && cues[2] <= 109);
            Assert.AreEqual(3, CompanionTimeline.Section(cues, 140));
            Assert.AreEqual(1, CompanionTimeline.Section(cues, cues[0]));
            Assert.AreEqual(0, CompanionTimeline.Section(cues, 1));
            Assert.IsEmpty(CompanionTimeline.Build(ChartPatterns.Analyze(times, times, 0), 0));
        }

        [Test]
        public void SongChangesFollowLocalBurstsInsteadOfPracticeLeadIns()
        {
            var times = Enumerable.Range(0, 121).Select(i => (double)i).ToList();
            foreach (double anchor in new[] { 35d, 85d })
                times.AddRange(Enumerable.Range(0, 24).Select(i => anchor + i * .125));
            var chart = ChartPatterns.Analyze(times, times, 0, new[] { (12d, 40d), (62d, 90d) });
            times.Reverse();
            times.Add(double.NaN);
            var cues = CompanionTimeline.Build(chart, 2, times);
            Assert.AreEqual(35f, cues[0]);
            Assert.AreEqual(85f, cues[1]);
            Assert.AreEqual(1, CompanionTimeline.Section(cues, 65f));
        }

        [Test]
        public void VoiceStageRoutingSharesOneBankOrUsesExactStage()
        {
            var before = new CompanionSpeech { Id = "a" };
            var after = new CompanionSpeech { Id = "b" };
            var asset = new MaterialCompanionAsset
            {
                IdleStages = new[] { new MaterialCompanionMotion() },
                Speech = new[] { before }
            };
            Assert.AreSame(before, asset.SpeechAt(1));
            asset.Speech = new[] { before, after };
            Assert.AreSame(before, asset.SpeechAt(0));
            Assert.AreSame(after, asset.SpeechAt(1));
            Assert.IsNull(asset.SpeechAt(2));
            Assert.IsNull(asset.SpeechAt(-1));
        }

        [Test]
        public void BlendDurationRespondsToPoseDistanceAndProtectsShortEntries()
        {
            Assert.Greater(CompanionTimeline.BlendSeconds(1, 2), CompanionTimeline.BlendSeconds(0, 2));
            Assert.AreEqual(.05f, CompanionTimeline.BlendSeconds(1, .1f), .001f);
        }

        [Test]
        public void StageClockWaitsForWholeLoopsAndRetainsTheNewSection()
        {
            var clock = new CompanionStageClock();
            clock.Reset(0f, 5.475f);
            Assert.AreEqual(16.425f, clock.Next, .001f);
            clock.Advance(9.75f, 5.025f);
            Assert.AreEqual(0, clock.Index);
            Assert.AreEqual(16.425f, clock.Start, .001f);
            Assert.AreEqual(41.25f, clock.Next, .001f);
            clock.PreviewNext(31);
            clock.Advance(2, 4);
            Assert.AreEqual(31f, clock.Start);
            Assert.AreEqual(1, clock.Index);
            clock.Reset(1, 0);
            Assert.AreEqual(-1, clock.Index);
            Assert.AreEqual(13f, clock.Next);
        }

        [Test]
        public void RehearsalPreservesClockAndRespectsCrewRestrictions()
        {
            var state = new LiveCompanionState();
            state.Advance(15);
            Assert.AreEqual(LiveCompanionPose.Celebrate, state.Rehearse(LiveCompanionPose.Celebrate));
            Assert.AreEqual(LiveCompanionPose.Break, state.Rehearse(LiveCompanionPose.Break));
            state.Rehearse(LiveCompanionPose.LowLife);
            Assert.AreEqual(LiveCompanionPose.LowLife, state.Pose);
            state.ResultsOnly = true;
            Assert.IsNull(state.Rehearse(LiveCompanionPose.Celebrate));
            Assert.AreEqual(LiveCompanionPose.Idle, state.Pose);
            Assert.AreEqual(15f, state.Time);
        }

        [Test]
        public void CrewPerformanceIsNotRestartedByGameplayEvents()
        {
            var state = new LiveCompanionState { ResultsOnly = true };
            Assert.IsNull(state.Combo(50));
            Assert.IsNull(state.Combo(0));
            state.Life(1, 100);
            Assert.AreEqual(LiveCompanionPose.Idle, state.Pose);
            state.Result(Sekai.Core.Live.LiveResultAnimationType.FullCombo);
            Assert.AreEqual(LiveCompanionPose.FullCombo, state.Pose);
            state.ContinuousIdle = true;
            Assert.AreEqual(LiveCompanionPose.Idle, state.Pose);
            Assert.AreEqual(LiveCompanionPose.Celebrate, new LiveCompanionState().Combo(50));
        }

        [Test]
        public void LiveCrewCuesRequireSceneEvidenceAndDoNotRepeatAnnouncements()
        {
            var speech = new CrewSpeech();
            Assert.IsNull(speech.Start(-1));
            Assert.AreEqual(CrewSpeech.START, speech.Start(.01f));
            Assert.IsNull(speech.Start(.02f));
            Assert.AreEqual(CrewSpeech.COMBO, speech.Combo(50));
            speech.Played(CrewSpeech.COMBO);
            Assert.IsNull(speech.Combo(100));
            Assert.AreEqual(CrewSpeech.BREAK, speech.Combo(0));
            Assert.AreEqual(CrewSpeech.LOW, speech.Life(20, 100));
            Assert.IsNull(speech.Life(18, 100));
            Assert.IsNull(speech.Combo(50));
            speech.Reset(0);
            Assert.IsNull(speech.Start(30));
            Assert.IsNull(speech.Life(0, 100));
        }

        [Test]
        public void DirectedSequenceFollowsStageTimeAcrossSeeksAndResumesIdle()
        {
            var trigger = new CompanionTrigger
            {
                Stage = 1, When = "idleLoops", Value = 1,
                Steps = new[]
                {
                    new CompanionStep { Motion = "a", Loops = 2 },
                    new CompanionStep { Motion = "b", Voice = "crew.combo", VoiceDelay = .2f }
                }
            };
            var director = new CompanionDirector(new[] { trigger }, _ => 2f);
            Assert.IsNull(director.Sample(0, 4, 3, false).Motion);
            Assert.IsNull(director.Sample(1, 2, 3, false).Motion);
            Assert.AreEqual(("a", 1f, (string)null), director.Sample(1, 6, 3, false));
            Assert.AreEqual("crew.combo", director.Sample(1, 7.3f, 3, false).Voice);
            Assert.IsNull(director.Sample(1, 7.4f, 3, false).Voice);
            Assert.AreEqual(((string)null, 1f, (string)null), director.Sample(1, 10, 3, false));
            Assert.AreEqual("a", director.Sample(1, 4, 3, false).Motion);
            Assert.IsNull(director.Sample(1, 4, 3, true).Motion);
        }

        [Test]
        public void ProgressUsesSongPositionAndOffsetWithoutRepeatingVoiceOnEveryFrame()
        {
            var step = new CompanionStep { Motion = "intro", Offset = 2, Voice = "crew.start" };
            var trigger = new CompanionTrigger
            {
                When = "songProgress", Value = .5f, Steps = new[] { step }, MaxPlays = 2
            };
            var director = new CompanionDirector(new[] { trigger }, _ => 5);
            director.Sync(49, 100);
            Assert.IsNull(director.Sample(0, 9, 1, false).Motion);
            director.Sync(50, 100);
            Assert.AreEqual(("intro", 2f, "crew.start"), director.Sample(0, 10, 1, false));
            Assert.IsNull(director.Sample(0, 10, 1, false).Voice);
            director.Sync(53, 100);
            Assert.AreEqual(("intro", 2f, "crew.start"), director.Sample(0, 13, 1, false));
            director.Sync(56, 100);
            Assert.IsNull(director.Sample(0, 16, 1, false).Motion);
            director.Reset();
            Assert.IsNull(director.Sample(0, 0, 1, false).Motion);
            Assert.Throws<ArgumentException>(() => new CompanionDirector(new[] { trigger }, _ => 2));
        }

        [Test]
        public void DirectedEventsRespectPriorityLimitsAndSongPosition()
        {
            CompanionTrigger Rule(string when, int value, int priority) => new()
            {
                When = when, Value = value, Priority = priority,
                Steps = new[] { new CompanionStep { Motion = when } }
            };
            var director = new CompanionDirector(new[]
            {
                Rule("songProgress", 0, 0), Rule("combo", 10, 1), Rule("comboBreak", 0, 2),
                Rule("lifeLow", 0, 3), Rule("sceneExit", 0, 4)
            }, _ => 1);
            director.Sync(0, 10);
            Assert.AreEqual("songProgress", director.Sample(0, 0, 1, false).Motion);
            director.Combo(10);
            Assert.AreEqual("combo", director.Sample(0, .1f, 1, false).Motion);
            director.Combo(0);
            Assert.AreEqual("comboBreak", director.Sample(0, .2f, 1, false).Motion);
            director.Life(true);
            Assert.AreEqual("lifeLow", director.Sample(0, .3f, 1, false).Motion);
            director.Sync(2, 10);
            director.Sample(0, 2, 1, false);
            director.Combo(10);
            Assert.IsNull(director.Sample(0, 2, 1, false).Motion);
            Assert.AreEqual("sceneExit", director.Sample(0, 2, 1, true).Motion);
        }

        [Test]
        public void SceneActionsReuseFilesWithoutChangingGameplayOrCrossingVoiceStages()
        {
            var asset = new MaterialCompanionAsset
            {
                IdleStages = new[] { new MaterialCompanionMotion { Loop = "stage2" } },
                SceneMotions = new System.Collections.Generic.Dictionary<string, MaterialCompanionMotion>[]
                {
                    new() { ["idle"] = new MaterialCompanionMotion { Loop = "A" } },
                    new() { ["idle"] = new MaterialCompanionMotion { Loop = "B" } }
                },
                Speech = new[] { new CompanionSpeech { Id = "before" }, new CompanionSpeech { Id = "after" } }
            };
            var result = asset.ForScene(1);
            Assert.AreEqual("B", result.Motions["idle"].Loop);
            Assert.AreEqual("after", result.SpeechAt(0).Id);
            Assert.AreSame(asset.Files, result.Files);
            Assert.IsEmpty(result.IdleStages);
            Assert.AreEqual("A", asset.ForScene(0).Motions["idle"].Loop);
            Assert.AreEqual(1, asset.IdleStages.Length);
            Assert.AreSame(asset, asset.ForScene(2));
            asset.SceneMotions = asset.SceneMotions.Take(1).ToArray();
            Assert.AreEqual("A", asset.ForScene(1).Motions["idle"].Loop);
        }

        [Test]
        public void ResultStageRequiresTheSameOutfitAndAnAvailableStage()
        {
            Assert.AreEqual(-1, CompanionStage.ResultStage(default, null, 1));
            Assert.AreEqual(0, CompanionStage.ResultStage(("outfit", 0), "outfit", 2));
            Assert.AreEqual(2, CompanionStage.ResultStage(("outfit", 2), "outfit", 2));
            Assert.AreEqual(-1, CompanionStage.ResultStage(("outfit", 2), "outfit", 1));
            Assert.AreEqual(-1, CompanionStage.ResultStage(("outfit", 1), "another", 1));
        }

        [Test]
        public void PackSubtitlesRespectPreferenceAndSkipMissingText()
        {
            var clip = new CompanionVoice { Caption = "base", Ja = "jp", En = "en" };
            Assert.AreEqual("jp", CompanionVoices.Subtitle(clip, LiveSettingData.SubtitleMode.Automatic, "ja"));
            Assert.AreEqual("base", CompanionVoices.Subtitle(clip, LiveSettingData.SubtitleMode.Chinese, "ja"));
            Assert.IsNull(CompanionVoices.Subtitle(clip, LiveSettingData.SubtitleMode.Off, "ja"));
            clip.En = " ";
            clip.Caption = null;
            Assert.AreEqual("jp", CompanionVoices.Subtitle(clip, LiveSettingData.SubtitleMode.English, "en"));
            var settings = new LiveSettingData { CompanionSubtitles = (LiveSettingData.SubtitleMode)99 };
            Assert.AreEqual(LiveSettingData.SubtitleMode.Automatic, settings.CompanionSubtitles);
        }

        [Test]
        public void EventSpeechAvoidsRepeatsWithoutBorrowingOtherEvents()
        {
            var first = new CompanionVoice { Clip = "first", Events = new[] { 1, 2 } };
            var second = new CompanionVoice { Clip = "second", Events = new[] { 2 } };
            var clips = new[] { first, second };
            var random = new System.Random(5);
            Assert.AreSame(second, CompanionVoices.PickEvent(clips, 2, random, first.Clip));
            Assert.AreSame(first, CompanionVoices.PickEvent(clips, 1, random, first.Clip));
            Assert.IsNull(CompanionVoices.PickEvent(clips, 3, random, first.Clip));
        }

        [Test]
        public void ResultAndGameplayVoicesHaveDisjointEligibility()
        {
            var result = new CompanionVoice { Clip = new string('a', 64), Name = "UC", Events = new[] { 11 } };
            var praise = new CompanionVoice { Clip = new string('b', 64), Name = "Praise", Cue = CrewSpeech.COMBO };
            var clips = new[] { result, praise };
            var random = new System.Random(2);
            Assert.AreSame(result, CompanionVoices.PickEvent(clips, 11, random));
            Assert.IsNull(CompanionVoices.PickEvent(clips, 10, random));
            Assert.AreSame(praise, CompanionVoices.PickLive(clips, CrewSpeech.COMBO, random));
            Assert.IsNull(CompanionVoices.PickLive(clips, CrewSpeech.COMBO, random, praise.Clip));
            Assert.IsNull(CompanionVoices.PickLive(clips, CrewSpeech.BREAK, random));
            result.Cue = CrewSpeech.COMBO;
            Assert.IsFalse(result.Valid());
        }

        [Test]
        public void InteractionStylesRespectMuteAndOnlyOfferOneExtraMilestone()
        {
            var settings = JsonConvert.DeserializeObject<LiveSettingData>("{}");
            Assert.AreEqual(LiveSettingData.InteractionStyle.Natural, settings.CompanionInteraction);
            settings.CompanionInteraction = LiveSettingData.InteractionStyle.Quiet;
            settings.ApplyCompanionScene(false, 8192, 8);
            Assert.IsFalse(settings.CompanionVoiceEnabled);
            Assert.IsTrue(settings.CompanionResultVoice);
            var speech = new CrewSpeech { Active = true };
            Assert.AreEqual(CrewSpeech.COMBO, speech.Combo(50));
            speech.Played(CrewSpeech.COMBO);
            Assert.IsNull(speech.Combo(200));
            Assert.AreEqual(CrewSpeech.ENCORE, speech.Combo(250));
            speech.Played(CrewSpeech.ENCORE);
            Assert.IsNull(speech.Combo(500));
        }

        [Test]
        public void CompanionVisibilityDefaultsToOnAndRoundTripsSeparatelyFromVoice()
        {
            var settings = JsonConvert.DeserializeObject<LiveSettingData>("{}");
            Assert.IsTrue(settings.CompanionLiveVisible);
            settings.CompanionLiveVisible = false;
            var copy = JsonConvert.DeserializeObject<LiveSettingData>(JsonConvert.SerializeObject(settings));
            Assert.IsFalse(copy.CompanionLiveVisible);
            Assert.IsTrue(copy.CompanionVoiceEnabled);
        }

        [Test]
        public void RotationRespectsLocalDayPeriodsAndSessionThreshold()
        {
            var book = new CompanionBook();
            var rotation = book.Rotation;
            DateTime start = new DateTime(2026, 12, 14, 3, 59, 0);
            Assert.IsFalse(rotation.Due(start));
            rotation.Mode = CompanionRotation.Schedule.Daily;
            rotation.Reset(start);
            Assert.IsFalse(rotation.Due(start));
            Assert.IsTrue(rotation.Due(start.AddMinutes(1)));
            rotation.Mode = CompanionRotation.Schedule.Period;
            rotation.Reset(start);
            Assert.IsFalse(rotation.Due(start.AddMinutes(60)));
            Assert.IsTrue(rotation.Due(start.AddMinutes(61)));
            rotation.Mode = CompanionRotation.Schedule.Sessions;
            rotation.Reset(start);
            rotation.Record();
            rotation.Record();
            Assert.IsFalse(rotation.Due(start.AddDays(1)));
            rotation = CompanionBook.Decode(book.Encode()).Rotation;
            rotation.Record();
            rotation.Record();
            Assert.IsTrue(rotation.Due(start));
            Assert.AreEqual(3, rotation.Completed);
            rotation.Reset(start);
            Assert.IsFalse(rotation.Due(start));
        }

        [Test]
        public void RotationFiltersPoolsRejectsDuplicatesAndNeverRepeats()
        {
            var book = new CompanionBook();
            var rotation = book.Rotation;
            Assert.IsTrue(rotation.Includes("one", true, false));
            Assert.IsFalse(rotation.Includes("one", false, true));
            rotation.Scope = CompanionRotation.Selection.Favorites;
            Assert.IsTrue(rotation.Includes("two", false, true));
            rotation.Scope = CompanionRotation.Selection.Pool;
            rotation.Pool.Add("one");
            Assert.IsTrue(CompanionBook.Decode(book.Encode()).Rotation.Includes("one", false, false));
            Assert.IsFalse(rotation.Includes("two", true, true));
            var random = new System.Random(4);
            Assert.IsNull(CompanionRotation.Pick(new[] { "one" }, "one", random));
            Assert.AreEqual("two", CompanionRotation.Pick(new[] { "one", "two", "one" }, "one", random));
            rotation.Pool.Add("one");
            Assert.Throws<InvalidDataException>(() => CompanionBook.Decode(book.Encode()));
        }

        [Test]
        public void SwitchRevisionRetainsOrderAndRejectsMissingOutfit()
        {
            var source = new InstalledMaterialPack { PackId = "my.pack", Digest = new string('a', 64) };
            var target = new InstalledMaterialPack { PackId = source.PackId, Digest = new string('b', 64) };
            var state = new MaterialPackState();
            string slot = MaterialHudSlots.COMPANION_IDLE;
            state.Hud.Overrides[slot] = source.GroupReference("buddy");
            state.Hud.Overrides["other"] = null;
            Assert.Throws<InvalidDataException>(() => MaterialPackStore.ReplaceRevision(state, source, target));
            var group = new MaterialPackGroup { Category = MaterialCategories.HUD, Id = "buddy" };
            group.Sprites[slot] = new MaterialSpriteSlot();
            target.Groups.Add(group);
            state.Hud.Groups.Add("other");
            state.Hud.Groups.Add(source.GroupReference("buddy"));
            MaterialPackStore.ReplaceRevision(state, source, target);
            Assert.AreEqual(target.GroupReference("buddy"), state.Hud.Overrides[slot]);
            Assert.IsNull(state.Hud.Overrides["other"]);
            CollectionAssert.AreEqual(new[] { "other", target.GroupReference("buddy") }, state.Hud.Groups);
        }

        [Test]
        public void DistinctCharactersKeepIndependentRecordsAndSettings()
        {
            var book = new CompanionBook();
            book.For("a/role").Sessions = 4;
            book.For("b/role").Sessions = 2;
            book.For("b/role").Sessions++;
            book.SetSettings("b/role", new CompanionPreferences { Pinned = true });
            Assert.IsFalse(book.SettingsFor("a/role").Pinned);
            for (int i = 0; i < 30; i++) book.Remember("a/" + i);
            book.Remember("a/20");
            var copy = CompanionBook.Decode(book.Encode());
            Assert.AreEqual(4, copy.For("a/role").Sessions);
            Assert.AreEqual(3, copy.For("b/role").Sessions);
            Assert.IsTrue(copy.SettingsFor("b/role").Pinned);
            Assert.AreEqual(24, copy.Recent.Count);
            Assert.AreEqual("a/20", copy.Recent[0]);
        }

        [Test]
        public void PreviewCacheChecksHashesAndEvictsWithinBudget()
        {
            string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var cache = new OpenSekai.App.Playback.CompanionByteCache(3);
                string path = Path.Combine(dir, "sample.wav");
                string Hash(string data)
                {
                    File.WriteAllText(path, data);
                    using var sha = System.Security.Cryptography.SHA256.Create();
                    return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
                }
                string a = Hash("abc");
                var bytes = cache.Read(path, a);
                string b = Hash("xyz");
                Assert.AreSame(bytes, cache.Read(path, a));
                cache.Read(path, b);
                Assert.Throws<InvalidDataException>(() => cache.Read(path, a));
                cache.Clear();
                Hash("abc");
                Assert.Throws<InvalidDataException>(() => cache.Read(path, b));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void OutfitFavoritesAndFrameLimitStayWithTheirRole()
        {
            var book = new CompanionBook();
            var prefs = book.SettingsFor("pack/role");
            prefs.PreviewFps = 30;
            prefs.FavoriteOutfits.Add("summer");
            book.SetSettings("pack/role", prefs);
            var restored = CompanionBook.Decode(book.Encode());
            Assert.AreEqual(30, restored.SettingsFor("pack/role").PreviewFps);
            Assert.IsTrue(restored.SettingsFor("pack/role").FavoriteOutfits.Contains("summer"));
            Assert.IsEmpty(restored.SettingsFor("pack/other").FavoriteOutfits);
            prefs.PreviewFps = 240;
            Assert.IsFalse(prefs.Valid);
        }

        [Test]
        public void ConditionalResponsesRespectCooldownAndQueue()
        {
            var script = new CompanionScript();
            script.Events[14] = new[]
            {
                new CompanionScript.Option { Line = "normal" },
                new CompanionScript.Option { Line = "retry", Priority = 4, MinAttempts = 3,
                    PriorFailures = 2, Cooldown = 5, FirstClear = true }
            };
            var picker = new CompanionPicker();
            string Pick(double now, int attempts) => picker.Pick(new CompanionPreferences(), script,
                14, 900000, attempts, 2, true, "a", now).Line;
            Assert.AreEqual("normal", Pick(0, 1));
            Assert.AreEqual("retry", Pick(1, 3));
            Assert.AreEqual("normal", Pick(2, 4));
            Assert.AreEqual("retry", Pick(6, 5));
            var queue = new CompanionQueue();
            Assert.IsTrue(queue.Request(7, 10, 0));
            Assert.IsTrue(queue.Request(2, 50, 1));
            Assert.IsFalse(queue.Request(1, 30, 2));
            Assert.AreEqual(-1, queue.Next(2));
            Assert.AreEqual(1, queue.Next(3));
        }

        [Test]
        public void AlbumUsesSevenGameDaysAndHonorsBirthdayAndGrowth()
        {
            var day = new DateTime(2026, 12, 13);
            var book = new CompanionBook();
            var bond = book.For("buddy");
            bond.Record(day.AddYears(-1), false, false);
            Assert.That(book.Greeting(bond, day), Does.Contain("1 周年"));
            book.Birthday = "1213";
            Assert.That(book.Greeting(bond, day), Does.Contain("生日"));
            Assert.That(CompanionBook.ValidBirthday("0229"), Is.True);
            Assert.That(CompanionBook.ValidBirthday("0230"), Is.False);
            for (int i = 0; i < 3; i++) bond.Record(day, true, false);
            Assert.That(bond.Title, Is.EqualTo("练习拍档"));
            var report = CompanionAlbum.Weekly(new[]
            {
                new CustomMusicScorePlayHistoryRecord { GameDay = "2026-12-06" },
                new CustomMusicScorePlayHistoryRecord { GameDay = "2026-12-07", TotalComboCount = 10, PerfectCount = 8 },
                new CustomMusicScorePlayHistoryRecord { GameDay = "2026-12-13", TotalComboCount = 90, PerfectCount = 90, IsAllPerfect = true },
                new CustomMusicScorePlayHistoryRecord { GameDay = "2026-12-14" }
            }, day);
            Assert.That(report, Does.Contain("完成 2 局"));
            Assert.That(report, Does.Contain("AP 1 局"));
            Assert.That(report, Does.Contain("98"));
        }

        [Test]
        public void BackupStagesCompanionsAndMergesWithoutDoubling()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var from = new PlayerProfileStore(Path.Combine(root, "a"));
                var to = new PlayerProfileStore(Path.Combine(root, "b"));
                var empty = from.ReadCompanions();
                Assert.IsEmpty(empty.Bonds);
                Assert.IsTrue(Array.TrueForAll(empty.Slots, slot => slot == null));
                Assert.IsFalse(from.HasCompanions);
                var book = new CompanionBook();
                book.For("pack/a").Record(new DateTime(2026, 12, 1), false, true);
                book.For("pack/b").Record(new DateTime(2026, 12, 2), true, false);
                book.Slots[0] = CompanionPreset.Capture(new MaterialPackConfiguration(), book.SettingsFor("pack/a"), new LiveSettingData());
                from.SaveCompanions(book);
                string zip = Path.Combine(root, "profile.zip");
                string history = Path.Combine(OpenSekai.Shared.Packages.SongPackageStorage.ActivePlayerDirectory(
                    Path.Combine(root, "a")), "PlayHistory.jsonl");
                ProfileBackupArchive.Write(zip, history, new ProfileAppearance("test", "miku"), new DanArchive(),
                    new AchievementClaims(), new CoinSpending(), new System.Collections.Generic.Dictionary<string, string>());
                var incoming = ProfileBackupArchive.Unpack(zip, Path.Combine(root, "stage")).Item6;
                Assert.That(to.HasCompanions, Is.False);
                var local = new CompanionBook();
                local.SetSettings("pack/a", new CompanionPreferences { IdleEnabled = true });
                Assert.That(local.Merge(incoming), Is.True);
                to.SaveCompanions(local);
                var restored = to.ReadCompanions();
                Assert.That(restored.SettingsFor("pack/a").IdleEnabled, Is.True);
                Assert.That(restored.Slots[0], Is.Not.Null);
                Assert.That(restored.Bonds["pack/a"].Experience, Is.EqualTo(1));
                Assert.That(restored.Bonds["pack/b"].Experience, Is.EqualTo(3));
                Assert.That(restored.Merge(incoming), Is.False);
            }
            finally { Directory.Delete(root, true); }
        }

        [Test]
        public void PresetRoundTripLeavesTimingSettingsAlone()
        {
            var live = new LiveSettingData { CompanionScale = 2f, CompanionMirror = true, CompanionOpacity = .5f, CompanionVoiceEnabled = false };
            var packs = new MaterialPackConfiguration();
            packs.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE] = "example";
            var preferences = new CompanionPreferences { IdleEnabled = true };
            preferences.Events[1].Line = "一起加油";
            var json = JsonConvert.SerializeObject(CompanionPreset.Capture(packs, preferences, live));
            var restored = JsonConvert.DeserializeObject<CompanionPreset>(json);
            var target = new LiveSettingData { AudioLatencyMs = 65 };
            restored.Apply(target);
            Assert.That(target.AudioLatencyMs, Is.EqualTo(65));
            Assert.IsTrue(target.CompanionMirror);
            Assert.AreEqual(.5f, target.CompanionOpacity);
            target.CompanionOpacity = float.NaN;
            Assert.AreEqual(1f, target.CompanionOpacity);
            Assert.That(target.CompanionScale, Is.EqualTo(2f));
            Assert.That(target.CompanionVoiceEnabled, Is.False);
            Assert.That(restored.Packs.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE], Is.EqualTo("example"));
            Assert.That(restored.Preferences.Valid, Is.True);
            Assert.That(restored.Preferences.Events[1].Line, Is.EqualTo("一起加油"));
            Assert.That(restored.Preferences.IdleEnabled, Is.True);
        }

        [Test]
        public void AutomaticQualityIgnoresWarmupAndPausesAndRequiresSustainedSlowFrames()
        {
            var perf = new CompanionPerformance();
            void Window(int fps, int target)
            {
                for (int i = 0; i < 2 * fps; i++) perf.Observe(1d / fps, target);
            }
            Window(16, 60);
            Window(16, 60);
            Window(16, 60);
            Assert.That(perf.Reduced, Is.False);
            Window(32, 30);
            Window(16, 60);
            perf.Observe(2, 60);
            Window(16, 60);
            Window(16, 60);
            Assert.That(perf.Reduced, Is.False);
            Window(16, 60);
            Assert.That(perf.Reduced, Is.True);
            Assert.That(perf.Fps, Is.EqualTo(16));
        }

        [Test]
        public void QualityOverrideWinsAndInvalidEventsAreRejected()
        {
            var prefs = new CompanionPreferences();
            var live = new LiveSettingData { CompanionLiveVisible = false };
            live.ApplyCompanionScene(true, 8192, 8);
            Assert.IsTrue(live.CompanionLiveVisible);
            live.CompanionLiveVoice = false;
            live.ApplyCompanionScene(false, 8192, 8);
            Assert.IsFalse(live.CompanionVoiceEnabled);
            Assert.That(live.LightCompanion(4096, 8), Is.True);
            Assert.That(live.LightCompanion(8192, 4), Is.True);
            Assert.That(live.LightCompanion(8192, 8), Is.False);
            live.CompanionDisplay = LiveSettingData.CompanionDisplayType.Model;
            Assert.That(live.LightCompanion(2048, 4), Is.False);
            live.CompanionDisplay = LiveSettingData.CompanionDisplayType.Light;
            Assert.That(live.LightCompanion(8192, 8), Is.True);
            prefs.Events[2].Pose = (LiveCompanionPose)999;
            Assert.That(prefs.Valid, Is.False);
        }

        [Test]
        public void MilestonesSurviveLaterSessionsAndMasteryFeedbackExpires()
        {
            var log = new TrainingProgress();
            DateTime day = new DateTime(2026, 12, 13);
            log.CelebrateSession(day, false);
            log.CelebrateSession(day.AddDays(1), true);
            log.CelebrateSession(day.AddDays(2), true);
            log.CountMastery(day);
            Assert.That(CompanionPreferences.Feedback(log, day), Does.Contain("掌握 1"));
            Assert.That(CompanionPreferences.Feedback(log, day.AddDays(1)), Does.Not.Contain("掌握 1"));
            log.CountMastery(day.AddDays(1));
            Assert.That(log.Sessions, Is.EqualTo(3));
            Assert.That(log.Masteries, Is.EqualTo(2));
            Assert.That(log.MasteredToday, Is.EqualTo(1));
            Assert.That(log.FirstSession, Is.EqualTo(day));
            Assert.That(log.FirstMastery, Is.EqualTo(day));
            Assert.That(log.FirstPerfect, Is.EqualTo(day.AddDays(1)));
        }

        [Test]
        public void ModalPortraitKeepsItsSquareInteractiveArea()
        {
            var page = new GameObject("Page", typeof(RectTransform));
            var header = new GameObject("Header", typeof(RectTransform));
            var dockObject = new GameObject("Dock", typeof(RectTransform), typeof(RawImage));
            HomeCompanionPanel panel = null;
            try
            {
                header.transform.SetParent(page.transform, false);
                dockObject.transform.SetParent(header.transform, false);
                panel = new HomeCompanionPanel(page.transform, dockObject.GetComponent<RawImage>());

                var sections = page.GetComponentsInChildren<RectTransform>(true)
                    .Where(rect => rect.name.StartsWith("Section", StringComparison.Ordinal) && rect.name.Length == 8).ToArray();
                Assert.That(sections.Length, Is.EqualTo(4));
                Assert.That(sections.Count(rect => rect.gameObject.activeSelf), Is.EqualTo(1));
                RectTransform talk = page.GetComponentsInChildren<RectTransform>(true).First(rect => rect.name == "Talk");
                Assert.That(talk.anchorMin, Is.EqualTo(talk.anchorMax), "the portrait stays a fixed square instead of stretching into a strip");
                Assert.That(talk.sizeDelta, Is.EqualTo(new Vector2(360f, 360f)));
                RawImage portrait = talk.GetComponentsInChildren<RawImage>(true).First(image => image.name == "Portrait");
                for (Transform layer = portrait.transform; layer != talk.transform; layer = layer.parent)
                {
                    var rect = (RectTransform)layer;
                    Assert.That((rect.anchorMin, rect.anchorMax, rect.offsetMin, rect.offsetMax),
                        Is.EqualTo((Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero)),
                        layer.name + " must let the portrait fill the circular area");
                }
            }
            finally
            {
                panel?.Dispose();
                UnityEngine.Object.DestroyImmediate(page);
            }
        }

        [Test]
        public void HomeSlotsMatchMotionNamesAndUniqueAudioCues()
        {
            foreach (string name in new[] { "hello", "coach", "memory" })
            {
                Assert.That(MaterialHudSlots.IsCompanion("hud.companion." + name), Is.True);
                Assert.That(Enum.TryParse<LiveCompanionPose>(name, true, out _), Is.True);
            }
            Assert.That(MaterialPackAudio.CompanionSlots.Select(MaterialPackAudio.Cue).Distinct().Count(), Is.EqualTo(6));
        }
    }
}
