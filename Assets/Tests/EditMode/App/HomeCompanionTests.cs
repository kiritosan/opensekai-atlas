using System;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Scoring;
using Sekai;
using Sekai.Live;

namespace OpenSekai.Tests.EditMode
{
    public sealed class HomeCompanionTests
    {
        [Test]
        public void PresetRoundTripLeavesTimingSettingsAlone()
        {
            var live = new LiveSettingData { CompanionScale = 2f, CompanionVoiceEnabled = false };
            var packs = new MaterialPackConfiguration();
            packs.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE] = "example";
            var preferences = new CompanionPreferences { Quality = 2 };
            preferences.Events[1].Line = "一起加油";
            var json = JsonConvert.SerializeObject(CompanionPreset.Capture(packs, preferences, live));
            var restored = JsonConvert.DeserializeObject<CompanionPreset>(json);
            var target = new LiveSettingData { AudioLatencyMs = 65 };
            restored.Apply(target);
            Assert.That(target.AudioLatencyMs, Is.EqualTo(65));
            Assert.That(target.CompanionScale, Is.EqualTo(2f));
            Assert.That(target.CompanionVoiceEnabled, Is.False);
            Assert.That(restored.Packs.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE], Is.EqualTo("example"));
            Assert.That(restored.Preferences.Valid, Is.True);
            Assert.That(restored.Preferences.Events[1].Line, Is.EqualTo("一起加油"));
            Assert.That(restored.Preferences.Quality, Is.EqualTo(2));
        }

        [Test]
        public void QualityOverrideWinsAndInvalidEventsAreRejected()
        {
            var prefs = new CompanionPreferences();
            Assert.That(prefs.Light(4096, 8), Is.True);
            Assert.That(prefs.Light(8192, 4), Is.True);
            Assert.That(prefs.Light(8192, 8), Is.False);
            prefs.Quality = 1;
            Assert.That(prefs.Light(2048, 4), Is.False);
            prefs.Quality = 2;
            Assert.That(prefs.Light(8192, 8), Is.True);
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
