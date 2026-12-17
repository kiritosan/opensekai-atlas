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
        public void NumberedStageRepairKeepsTheOriginalManifestAndDoesNotMixPerformers()
        {
            var model = new MaterialCompanionAsset();
            model.Motions["fullCombo"] = new MaterialCompanionMotion { Entry = "09" };
            model.IdleStages = new MaterialCompanionMotion[]
            {
                new() { Entry = "11", Loop = "10" }, new() { Entry = "13", Loop = "12" }, new() { Loop = "14" }
            };
            var fixedStages = MaterialAudioPreparation.RepairStagePairs("rasis-hexathlon-game", model).IdleStages;
            CollectionAssert.AreEqual(new[] { "09", "11", "13" }, fixedStages.Select(x => x.Entry));
            Assert.AreEqual("11", model.IdleStages[0].Entry);
            Assert.IsNull(MaterialAudioPreparation.RepairStagePairs("other", model));
            model.Motions["fullCombo"].Loop = "R04";
            model.Motions["celebrate"] = new MaterialCompanionMotion { Entry = "R03" };
            model.IdleStages = new MaterialCompanionMotion[]
            {
                new() { Loop = "R04" }, new() { Entry = "R07", Loop = "R06" }, new() { Entry = "L07", Loop = "L06" },
                new() { Entry = "L09", Loop = "L08" }, new() { Entry = "R13", Loop = "R12" },
                new() { Entry = "L13", Loop = "L12" }, new() { Loop = "R14" }, new() { Loop = "L14" }
            };
            var duo = MaterialAudioPreparation.RepairStagePairs("left-right-hexathlon-game", model).IdleStages;
            CollectionAssert.AreEqual(new[] { "R03", null, null, "L07", null, null, "R13", "L13" }, duo.Select(x => x.Entry));
        }

        [Test]
        public void GalleryAliasesOnlyKnownLabImportsAndPreservesSeparateCostumes()
        {
            string Key(string pack, string group) => HomeCompanionPanel.GalleryKey(pack, group);
            var cake = Key("local.atlas.external.cake", "cake");
            Assert.AreEqual(cake, Key("local.atlas.lab-companions.part2", "companion-cake"));
            Assert.AreEqual(cake, Key("local.atlas.companions", "companion-cake"));
            Assert.AreNotEqual(cake, Key("custom", "companion-cake"));
            Assert.AreNotEqual(Key("local.atlas.companions", "companion-airing"),
                Key("local.atlas.companions", "companion-airing-hoppang"));
        }

        [Test]
        public void GalleryPrefersModelsThenKeepsTheSelectedModelRevision()
        {
            var sprite = new MaterialSpriteSlot();
            var builtin = new MaterialSpriteSlot { CompanionModel = "hero" };
            var external = new MaterialSpriteSlot { CompanionAsset = new MaterialCompanionAsset() };
            Assert.AreEqual(HomeCompanionPanel.OutfitKind.Art, HomeCompanionPanel.KindOf(sprite));
            Assert.AreEqual(HomeCompanionPanel.OutfitKind.BuiltIn, HomeCompanionPanel.KindOf(builtin));
            Assert.AreEqual(HomeCompanionPanel.OutfitKind.External, HomeCompanionPanel.KindOf(external));
            Assert.AreEqual("K", HomeCompanionPanel.OutfitTitle("K · 多阶段", 2));
            Assert.AreEqual("K · 多阶段", HomeCompanionPanel.OutfitTitle("K · 多阶段", 0));
            Assert.AreEqual("K · 多阶段 B", HomeCompanionPanel.OutfitTitle("K · 多阶段 B", 2));
            Assert.Greater(HomeCompanionPanel.RevisionRank(builtin, false), HomeCompanionPanel.RevisionRank(sprite, true));
            Assert.Greater(HomeCompanionPanel.RevisionRank(external, true), HomeCompanionPanel.RevisionRank(builtin, false));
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
        public void VoiceStatusUsesTheSameLabelForLegacyAndStableKeys()
        {
            foreach (var pair in new[] { ("-silent", "-静音"), ("-needs_review", "-待复核"), ("-preview_only", "-仅试听") })
            {
                Assert.AreEqual(CompanionVoices.StatusLabel(pair.Item1), CompanionVoices.StatusLabel(pair.Item2));
                Assert.IsFalse(CompanionVoices.Eligible(11, "comp / comp03", pair.Item1));
            }
            Assert.AreEqual("custom", CompanionVoices.StatusLabel("-custom"));
        }

        [Test]
        public void VoiceIndexFiltersUncertainClipsWithoutChangingResultSemantics()
        {
            Assert.IsFalse(CompanionVoices.Eligible(11, "comp / comp03", "-待复核"));
            Assert.IsFalse(CompanionVoices.Eligible(14, "comp / comp03", "+全连"));
            Assert.IsTrue(CompanionVoices.Eligible(11, "comp / comp03", "+全连"));
            Assert.IsTrue(CompanionVoices.Eligible(16, "result / result20", "+继续练习"));
            Assert.IsFalse(CompanionVoices.Eligible(0, "result / result20", "+继续练习"));
            Assert.Throws<InvalidDataException>(() => CustomizationArchive.DecodeVoiceIndex("{}"));
            var key = new string('a', 64) + "/comp / comp03";
            var data = JsonConvert.SerializeObject(new System.Collections.Generic.Dictionary<string, string> { [key] = "+全连" });
            Assert.AreEqual("+全连", CustomizationArchive.DecodeVoiceIndex(data)[key]);
        }

        [Test]
        public void BlendDurationRespondsToPoseDistanceAndProtectsShortEntries()
        {
            Assert.Greater(CompanionTimeline.BlendSeconds(1, 2), CompanionTimeline.BlendSeconds(0, 2));
            Assert.AreEqual(.05f, CompanionTimeline.BlendSeconds(1, .1f), .001f);
            var original = new MaterialCompanionAsset();
            original.Motions["hello"] = new MaterialCompanionMotion { Entry = "in" };
            original.Motions["fullCombo"] = new MaterialCompanionMotion { Entry = "out" };
            var repaired = MaterialAudioPreparation.RepairStagePairs("usagi-saihate-game", original);
            Assert.AreEqual("in", repaired.Motions["idle"].Entry);
            Assert.AreEqual("out", repaired.Motions["idle"].Exit);
            Assert.IsNull(repaired.Motions["idle"].Loop);
            Assert.IsFalse(original.Motions.ContainsKey("idle"));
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
            Assert.IsNull(CompanionVoices.Scene("comp / comp03", "+@combo|UC"));
            Assert.IsNull(CompanionVoices.Scene("result / result18", "+不错"));
            Assert.IsNull(CompanionVoices.Scene("result / result18", "-待复核"));
            Assert.AreEqual(CrewSpeech.COMBO, CompanionVoices.Scene("result / result18", "+@combo|不错"));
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
        public void CrewAnnouncementsAreReservedForMatchingResults()
        {
            const string SOURCE = "local.sdvx.example/digest/group";
            Assert.IsFalse(MaterialAudioPreparation.IncludeVoice(SOURCE, MaterialPackAudio.COMPANION_COMBO, false));
            Assert.IsFalse(MaterialAudioPreparation.IncludeVoice(SOURCE, MaterialPackAudio.COMPANION_COMBO_ALT, true));
            Assert.IsTrue(MaterialAudioPreparation.IncludeVoice("other", MaterialPackAudio.COMPANION_COMBO, false));
            var prefs = new CompanionVoices { Bank = "local.voice.vo000-demo/digest/voice" };
            CompanionVoice Clip(string name, char id) => new() { Name = name, Clip = new string(id, 64), Events = new[] { 14 } };
            var clips = new[] { Clip("comp / comp01", 'a'), Clip("comp / comp03", 'b'),
                Clip("comp / comp05", 'c'), Clip("comp / comp07", 'd'), Clip("result / result02", 'e') };
            var random = new System.Random(2);
            foreach (int index in new[] { 12, 13, 14 }) Assert.AreSame(clips[0], prefs.Pick(clips, index, random));
            Assert.AreSame(clips[1], prefs.Pick(clips, 11, random));
            Assert.AreSame(clips[2], prefs.Pick(clips, 10, random));
            Assert.AreSame(clips[3], prefs.Pick(clips, 16, random));
            Assert.IsNull(prefs.Pick(clips, 1, random));
            prefs.Overrides[14] = clips[4].Clip;
            Assert.AreSame(clips[4], prefs.Pick(clips, 14, random));
        }

        [Test]
        public void StageBanksFollowSmartPairsAndRespectFixedOverrides()
        {
            const string BEFORE = "local.voice.vo035-konoha-before/hash/voice";
            const string AFTER = "local.voice.vo035-konoha-after/hash/voice";
            const string OUTFIT = "local.sdvx.konoha/konoha/konoha-kiskil";
            var banks = new[] { (AFTER, "", Array.Empty<CompanionVoice>(), "") };
            var settings = new CompanionVoices { Mode = CompanionVoiceMode.Smart };
            Assert.AreEqual(BEFORE, settings.ResolveStage(OUTFIT, BEFORE, 0, banks));
            Assert.AreEqual(AFTER, settings.ResolveStage(OUTFIT, BEFORE, 1, banks));
            settings.Mode = CompanionVoiceMode.Outfit;
            settings.SelectStage(OUTFIT, 1, AFTER);
            Assert.AreEqual(AFTER, settings.Draft().ResolveStage(OUTFIT, null, 1, banks));
            settings.Mode = CompanionVoiceMode.Fixed;
            settings.Bank = BEFORE;
            Assert.AreEqual(BEFORE, settings.ResolveStage(OUTFIT, BEFORE, 1, banks));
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
        public void DetailVoicePreviewPreservesBindingsUntilApplied()
        {
            var prefs = new CompanionVoices { Bank = "first" };
            prefs.Overrides[0] = "greeting";
            var staged = prefs.Draft();
            staged.ApplyBank("second");
            Assert.AreEqual("second", staged.Bank);
            Assert.IsEmpty(staged.Overrides);
            Assert.AreEqual("first", prefs.Bank);
            prefs.ApplyBank("first");
            Assert.AreEqual("greeting", prefs.Overrides[0]);
            prefs.ApplyBank(staged.Bank);
            Assert.AreEqual("second", prefs.Bank);
            Assert.IsEmpty(prefs.Overrides);
            prefs.ApplyBank(null);
            Assert.IsNull(prefs.Bank);
        }

        [Test]
        public void LegacyVoiceChoicesAndBankBindingsRoundTrip()
        {
            string a = "a/digest/voice", b = "b/digest/voice";
            var prefs = JsonConvert.DeserializeObject<CompanionVoices>("{\"Bank\":\"a/digest/voice\"}");
            Assert.AreEqual(CompanionVoiceMode.Fixed, prefs.ActiveMode);
            Assert.AreEqual(CompanionVoiceMode.Bundled, new CompanionVoices().ActiveMode);
            prefs.Overrides[1] = new string('a', 64);
            prefs.ApplyBank(b);
            prefs.Overrides[1] = new string('b', 64);
            prefs.Mode = CompanionVoiceMode.Outfit;
            prefs.Select("demo/hero/red", a);
            prefs.Select("demo/hero/blue", b);
            var book = new CompanionBook();
            book.SetSettings("demo/hero", new CompanionPreferences { Voices = prefs });
            var restored = CompanionBook.Decode(book.Encode()).SettingsFor("demo/hero").Voices;
            Assert.AreEqual(a, restored.Resolve("demo/hero/red", b));
            Assert.AreEqual(b, restored.Resolve("demo/hero/blue", a));
            Assert.IsNull(restored.Resolve("demo/hero/green", a));
            restored.ApplyBank(a);
            Assert.AreEqual(new string('a', 64), restored.Overrides[1]);
            Assert.AreEqual(new string('b', 64), restored.Bindings(b)[1]);
            Assert.AreEqual(a, restored.Resolve("demo/hero/blue", b));
            restored.Mode = CompanionVoiceMode.Bundled;
            Assert.IsNull(restored.Resolve("demo/hero/red", a));
            restored.Mode = CompanionVoiceMode.Smart;
            Assert.AreEqual(b, restored.Resolve("demo/hero/red", b));
            Assert.IsNull(restored.Resolve("demo/hero/red", null));
            restored.SavedBindings[b][0] = "bad";
            Assert.IsFalse(restored.Valid);
        }

        [Test]
        public void OutfitMatchingUsesOnlyDistinctCurrentClipsAndRejectsTies()
        {
            var script = new CompanionScript { CharacterId = "hero", CostumeId = "red" };
            script.Events[0] = new CompanionScript.Option[] { new() { Clip = "a" }, new() { Clip = "b" } };
            var pair = new[] { new CompanionVoice { Clip = "a" }, new CompanionVoice { Clip = "b" } };
            var single = new[] { pair[0], pair[0] };
            var banks = new[] { ("a", "", pair, "hero"), ("b", "", single, "hero"), ("c", "", pair, "other") };
            Assert.AreEqual(("a", 2), CompanionVoices.Match(script, "hero", banks));
            banks[1] = ("b", "", pair, "hero");
            Assert.IsNull(CompanionVoices.Match(script, "hero", banks).Key);
            Assert.IsNull(CompanionVoices.Match(null, "hero", banks).Key);
            Assert.AreEqual(CompanionVoices.OutfitKey("demo/old/normal", script),
                CompanionVoices.OutfitKey("demo/new/fixed", script));
            var settings = new CompanionVoices { Bank = "a" };
            settings.Bindings("b", true)[1] = "b";
            Assert.AreEqual(pair[1], settings.PickFor("b", pair, 1, new System.Random(0)));
            Assert.AreEqual("a", settings.Bank);
        }

        [Test]
        public void SeriesMatchesNumberedPartsAndRanksExplicitOrSharedVoiceClips()
        {
            var state = new MaterialPackState();
            var main = new InstalledMaterialPack { PackId = "demo.singer", Digest = new string('a', 64) };
            var outfit = new MaterialPackGroup { Category = "hud", Id = "red" };
            var script = new CompanionScript { CharacterId = "singer" };
            script.Events[0] = new CompanionScript.Option[] { new() { Clip = "a" }, new() { Clip = "b" } };
            outfit.Sprites[MaterialHudSlots.COMPANION_IDLE] = new MaterialSpriteSlot { Script = script };
            main.Groups.Add(outfit);
            state.Installed.Add(main);
            string key = HomeCompanionPanel.SeriesOf(main.PackId, outfit);
            Assert.AreEqual(key, HomeCompanionPanel.SeriesOf("demo.singer-part2", outfit));
            Assert.AreNotEqual(key, HomeCompanionPanel.SeriesOf("other.singer-part2", outfit));
            var bank = new MaterialPackGroup { Id = "voice", VoiceLibrary = new[] {
                new CompanionVoice { Clip = "a" }, new CompanionVoice { Clip = "b" } } };
            main.Groups.Add(bank);
            string identity = "demo.singer/singer";
            Assert.AreEqual(2, HomeCompanionPanel.VoiceMatches(state, identity).Values.Single());
            bank.CompanionSeries = "author.singer";
            Assert.IsEmpty(HomeCompanionPanel.VoiceMatches(state, identity));
            outfit.CompanionSeries = bank.CompanionSeries;
            Assert.AreEqual(1000, HomeCompanionPanel.VoiceMatches(state, identity).Values.Single());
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
        public void LinkedProfilesRedirectActivityAndRestoreOriginalState()
        {
            var book = new CompanionBook();
            book.For("a/role").Sessions = 4;
            book.For("b/role").Sessions = 2;
            book.Link("b/role", "a/role");
            book.For("b/role").Sessions++;
            book.SetSettings("b/role", new CompanionPreferences { Pinned = true });
            Assert.IsTrue(book.SettingsFor("a/role").Pinned);
            for (int i = 0; i < 30; i++) book.Remember("a/" + i);
            book.Remember("a/20");
            var copy = CompanionBook.Decode(book.Encode());
            Assert.AreEqual(5, copy.For("b/role").Sessions);
            Assert.Throws<InvalidOperationException>(() => copy.Link("a/role", "b/role"));
            copy.Link("b/role", "a/role");
            Assert.AreEqual(2, copy.For("b/role").Sessions);
            Assert.AreEqual(24, copy.Recent.Count);
            Assert.AreEqual("a/20", copy.Recent[0]);
        }

        [Test]
        public void VoiceBindingsRespectEventOverridesAndProbability()
        {
            var a = new CompanionVoice { Name = "first", Clip = new string('a', 64), Events = new[] { 1 } };
            var b = new CompanionVoice { Name = "second", Clip = new string('b', 64) };
            var voices = new CompanionVoices();
            var clips = new[] { a, b };
            var random = new System.Random(5);
            Assert.AreSame(a, voices.Pick(clips, 1, random));
            Assert.IsNull(voices.Pick(clips, 3, random));
            voices.Overrides[1] = b.Clip;
            Assert.AreSame(b, voices.Pick(clips, 1, random));
            voices.Settings[b.Clip] = new CompanionVoices.Tune { Chance = 0 };
            Assert.IsNull(voices.Pick(clips, 1, random));
            Assert.IsTrue(voices.Valid);
            voices.Settings[b.Clip].Volume = 101;
            Assert.IsFalse(voices.Valid);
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
                var book = new CompanionBook { Preferences = new CompanionPreferences() };
                book.For("pack/a").Record(new DateTime(2026, 12, 1), false, true);
                book.For("pack/b").Record(new DateTime(2026, 12, 2), true, false);
                book.Slots[0] = CompanionPreset.Capture(new MaterialPackConfiguration(), book.Preferences, new LiveSettingData());
                from.SaveCompanions(book);
                string zip = Path.Combine(root, "profile.zip");
                string history = Path.Combine(OpenSekai.Shared.Packages.SongPackageStorage.ActivePlayerDirectory(
                    Path.Combine(root, "a")), "PlayHistory.jsonl");
                ProfileBackupArchive.Write(zip, history, new ProfileAppearance("test", "miku"), new DanArchive(),
                    new AchievementClaims(), new CoinSpending(), new System.Collections.Generic.Dictionary<string, string>());
                var incoming = ProfileBackupArchive.Unpack(zip, Path.Combine(root, "stage")).Item6;
                Assert.That(to.HasCompanions, Is.False);
                var local = new CompanionBook { Preferences = new CompanionPreferences { IdleEnabled = true } };
                Assert.That(local.Merge(incoming), Is.True);
                to.SaveCompanions(local);
                var restored = to.ReadCompanions();
                Assert.That(restored.Preferences.IdleEnabled, Is.True);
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
            live.CompanionDisplay = LiveSettingData.CompanionDisplayType.Sprites;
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
