using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using OpenSekai.Infrastructure.Packages;
using NUnit.Framework;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.App.UI;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;

namespace OpenSekai.Tests.EditMode
{
    public sealed class AtlasUpgradeTests
    {
        [Test]
        public void CompanionChoicesAvoidRepeatsAndPreserveCustomEdits()
        {
            var script = new CompanionScript();
            script.Events[1] = new[] { new CompanionScript.Option { Line = "A" }, new CompanionScript.Option { Line = "B" } };
            var picker = new CompanionPicker();
            var prefs = new CompanionPreferences();
            string previous = null;
            for (int i = 0; i < 20; i++)
            {
                var current = picker.Pick(prefs, script, 1);
                Assert.That(current.Line, Is.Not.EqualTo(previous));
                previous = current.Line;
            }
            prefs.ActionAt(1).Line = "legacy";
            Assert.That(picker.Pick(prefs, script, 1).Line, Is.EqualTo("legacy"));
            prefs.ResetEvent(1);
            prefs.Edit(1, script)[0].Line = "custom";
            var book = new CompanionBook { Partners = { ["main/overlay"] = prefs } };
            var copy = CompanionBook.Decode(book.Encode()).SettingsFor("main/overlay");
            Assert.That(copy.Options(1, script)[0].Line, Is.EqualTo("custom"));
            copy.ResetEvent(1);
            Assert.That(copy.Options(1, script)[0].Line, Is.EqualTo("A"));
            copy.Edit(1, script).Clear();
            Assert.That(copy.Valid, Is.False);
        }

        [Test]
        public void IndependentCompanionPreferencesAndTimedEventsSurviveBackup()
        {
            var book = new CompanionBook { Partners = { ["main/overlay"] = new CompanionPreferences { Size = 3 } } };
            var guest = book.SettingsFor("guest/overlay");
            Assert.That(guest.Size, Is.Zero);
            guest.Edit(18, null)[0].Line = "早上好";
            guest.Edit(23, null)[0].Line = "击掌";
            book.SetSettings("guest/overlay", guest);
            var restored = CompanionBook.Decode(book.Encode());
            Assert.That(restored.SettingsFor("main/overlay").Size, Is.EqualTo(3));
            Assert.That(restored.SettingsFor("main/overlay").GreetingEvent(9, null, false), Is.Zero);
            var prefs = restored.SettingsFor("guest/overlay");
            Assert.That(prefs.GreetingEvent(9, null, false), Is.EqualTo(18));
            Assert.That(prefs.GreetingEvent(9, null, true), Is.Zero);
            Assert.That(prefs.GreetingEvent(11, null, false), Is.Zero);
            Assert.That(prefs.Options(23, null)[0].Line, Is.EqualTo("击掌"));
            Assert.That(CompanionScript.IsClip("../other.wav"), Is.False);
            Assert.That(CompanionScript.IsClip(new string('a', 64)), Is.True);
        }

        [Test]
        public void IdleHasCooldownAndStopsAfterReminder()
        {
            var idle = new CompanionIdle();
            var random = new Random(17);
            for (int i = 1; i <= 300; i++)
            {
                int index = idle.Advance(1, false, random);
                if (i == 45 || i == 90) Assert.That(index, Is.InRange(7, 8));
                else Assert.That(index, Is.EqualTo(i == 180 ? 9 : -1));
            }
            idle.Advance(1, true, random);
            for (int i = 0; i < 44; i++) idle.Advance(1, false, random);
            Assert.That(idle.Advance(1, false, random), Is.InRange(7, 8));
        }

        [Test]
        public void TimedGreetingsAndResultOverridesRespectSpecialEvents()
        {
            var book = new CompanionBook { Partners = { ["main/overlay"] = new CompanionPreferences { IdleEnabled = true } } };
            var day = new DateTime(2026, 7, 15);
            Assert.That(book.Greeting(new CompanionBond(), day, 6), Does.Contain("早上"));
            Assert.That(book.Greeting(new CompanionBond(), day, 23), Does.Contain("休息"));
            book.Birthday = "0715";
            Assert.That(book.Greeting(new CompanionBond(), day, 6), Does.Contain("生日"));
            book.SettingsFor("main/overlay").ActionAt(11).Line = "新的全连";
            var prefs = CompanionBook.Decode(book.Encode()).SettingsFor("main/overlay");
            Assert.That(prefs.IdleEnabled, Is.True);
            Assert.That(ResultCompanion.Reaction(ClearAward.FullCombo, true, 0, 0, prefs).Line, Is.EqualTo("新的全连"));
            Assert.That(ResultCompanion.Reaction(ClearAward.AllPerfect, true, 0, 0, prefs).Line, Does.Contain("Perfect"));
        }

        [Test]
        public void SeparateSettingsArchiveKeepsLayoutButOmitsPrivateHistory()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var book = new CompanionBook { Birthday = "0309", Partners = { ["main/overlay"] = new CompanionPreferences { Size = 3, Zoned = true } } };
                book.For("a").Sessions = 25;
                book.Rotation.Mode = CompanionRotation.Schedule.Sessions;
                book.Rotation.Record();
                book.Rotation.Pool.Add("a/outfit");
                book.SettingsFor("main/overlay").ActionAt(7).Line = "休息一下";
                string path = Path.Combine(root, "settings.zip");
                CustomizationArchive.ExportSettings(path, book);
                var settings = CustomizationArchive.ReadSettings(path);
                Assert.That(settings.SettingsFor("main/overlay").Size, Is.EqualTo(3));
                Assert.That(settings.SettingsFor("main/overlay").ActionAt(7).Line, Is.EqualTo("休息一下"));
                Assert.That(settings.Rotation.Pool, Is.EqualTo(book.Rotation.Pool));
                Assert.That(settings.Rotation.Mode, Is.EqualTo(CompanionRotation.Schedule.Sessions));
                Assert.AreEqual(0, settings.Rotation.Completed);
                Assert.That(settings.Bonds, Is.Empty);
                Assert.That(settings.Birthday, Is.Null.Or.Empty);
                Assert.Throws<InvalidDataException>(() => CustomizationArchive.MergeGallery(path, root, default));
            }
            finally { Directory.Delete(root, true); }
        }

        [Test]
        public void GalleryBackupMergesOnceAndRollsBackDamagedFiles()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var gallery = new BackgroundGallery();
                byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");
                var a = new BackgroundGallery.Photo { Zoom = 2 };
                var b = new BackgroundGallery.Photo();
                gallery.Images.AddRange(new[] { a, b });
                gallery.Wallpaper = a.Id;
                gallery.Bindings["chart"] = b.Id;
                gallery.Save(root);
                File.WriteAllBytes(a.FileAt(root), png);
                File.WriteAllBytes(b.FileAt(root), png);
                string path = Path.Combine(root, "gallery.zip");
                CustomizationArchive.ExportGallery(path, root, default);
                string target = Path.Combine(root, "restore");
                Assert.Throws<IOException>(() => CustomizationArchive.MergeGallery(path, target, default, 0));
                Assert.That(File.Exists(a.FileAt(target)), Is.False);
                Assert.That(CustomizationArchive.MergeGallery(path, target, default), Is.EqualTo(2));
                var local = BackgroundGallery.Read(target);
                Assert.That(local.Bindings["chart"], Is.EqualTo(b.Id));
                Assert.That(local.Wallpaper, Is.EqualTo(a.Id));
                Assert.That(local.Images[0].Zoom, Is.EqualTo(2));
                local.Bindings["chart"] = a.Id;
                local.Save(target);
                Assert.That(CustomizationArchive.MergeGallery(path, target, default), Is.Zero);
                Assert.That(BackgroundGallery.Read(target).Bindings["chart"], Is.EqualTo(a.Id));
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                {
                    using var stream = zip.Entries[2].Open();
                    stream.WriteByte(17);
                }
                string damaged = Path.Combine(root, "damaged");
                Assert.Throws<InvalidDataException>(() => CustomizationArchive.MergeGallery(path, damaged, default));
                Assert.That(File.Exists(a.FileAt(damaged)), Is.False);
                Assert.That(BackgroundGallery.Read(damaged).Images, Is.Empty);
            }
            finally { Directory.Delete(root, true); }
        }

        [Test]
        public async System.Threading.Tasks.Task ActivePartnerBackupFollowsHudOverride()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string Partner(string id)
                {
                    string file = Path.Combine(root, id + ".zip");
                    using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
                    var manifest = new
                    {
                        schemaVersion = 1, packId = id, version = "1.0.0",
                        groups = new[] { new { id = "overlay", category = "hud",
                            extensions = new Dictionary<string, object>
                            {
                                ["opensekai.companion"] = new Dictionary<string, object>
                                {
                                    [MaterialHudSlots.COMPANION_IDLE] = new { file = "idle.png" }
                                },
                                ["opensekai.companionModel"] = new
                                {
                                    file = "role.model3.json", files = new[] { "role.model3.json", "role.moc3", "idle.png" }
                                },
                                ["opensekai.companionScript"] = new
                                {
                                    characterId = id, costumeId = "default",
                                    events = new Dictionary<string, object> { ["1"] = new[] { new { line = id, voice = 2, pose = 3 } } },
                                    regions = new[] { new { @event = 4, points = new[] { new[] { 0, 0 }, new[] { 1, 0 }, new[] { 0, 1 } } } }
                                }
                            } } }
                    };
                    using (var writer = new StreamWriter(zip.CreateEntry("pack.json").Open()))
                        writer.Write(Newtonsoft.Json.JsonConvert.SerializeObject(manifest));
                    using (var writer = new StreamWriter(zip.CreateEntry("role.model3.json").Open()))
                        writer.Write(@"{""FileReferences"":{""Moc"":""role.moc3"",""Textures"":[""idle.png""]}}");
                    using (var moc = zip.CreateEntry("role.moc3").Open()) moc.Write(new byte[] { 77, 79, 67, 51 }, 0, 4);
                    using var output = zip.CreateEntry("idle.png").Open();
                    byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");
                    output.Write(png, 0, png.Length);
                    return file;
                }

                var store = new MaterialPackStore(Path.Combine(root, "store"));
                var main = await store.ImportAsync(Partner("main"));
                var guest = await store.ImportAsync(Partner("guest"));
                var state = store.List();
                var mix = state.MixConfiguration();
                mix.Hud.Groups.Add(main.GroupReference("overlay"));
                mix.Hud.Overrides.Add(MaterialHudSlots.COMPANION_IDLE, guest.GroupReference("overlay"));
                store.SaveConfiguration(mix, state.Revision);
                var active = store.ActiveCompanionFiles();
                Assert.That(active.Digest, Is.EqualTo(guest.Digest));
                var script = CompanionStage.Script(store.Bind(store.List().ActiveConfiguration()));
                Assert.That(script.Events[1][0].Line, Is.EqualTo("guest"));
                Assert.That(script.Hit(.1, .1), Is.EqualTo(4));
                Assert.That(script.Hit(.9, .9), Is.EqualTo(1));
                string path = Path.Combine(root, "partner.zip");
                CustomizationArchive.ExportPack(path, active.Root, active.Digest, default);
                var restored = await store.ValidateAsync(path);
                Assert.That(restored.Digest, Is.EqualTo(guest.Digest));
                Assert.That(restored.Groups[0].Sprites.ContainsKey(MaterialHudSlots.COMPANION_IDLE), Is.True);
            }
            finally { Directory.Delete(root, true); }
        }

        [Test]
        public void RepackedMaterialPreservesDigest()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string original = Path.Combine(root, "original");
                var pack = MaterialPackArchive.Unpack("Tools/fixtures/material-audio.zip", original, long.MaxValue, default);
                string path = Path.Combine(root, "repacked.zip");
                CustomizationArchive.ExportPack(path, original, pack.Digest, default);
                var restored = MaterialPackArchive.Unpack(path, Path.Combine(root, "restored"), long.MaxValue, default);
                Assert.That(restored.Digest, Is.EqualTo(pack.Digest));
            }
            finally { Directory.Delete(root, true); }
        }

        [Test]
        public void GalleryPrioritizesBindingsAndCleansReferencesAndBoundsCrop()
        {
            var gallery = new BackgroundGallery();
            var a = new BackgroundGallery.Photo();
            var b = new BackgroundGallery.Photo { X = 1, Y = 0, Zoom = 4 };
            gallery.Images.AddRange(new[] { a, b });
            var random = new Random(5);
            Assert.That(gallery.Select("chart", null, random), Is.Null);
            gallery.Wallpaper = b.Id;
            gallery.Global = a.Id;
            gallery.Bindings["chart"] = b.Id;
            Assert.That(gallery.Select("chart", null, random), Is.SameAs(b));
            Assert.That(gallery.Select("other", null, random), Is.SameAs(a));
            gallery.Shuffle = true;
            Assert.That(gallery.Select("other", a.Id, random), Is.SameAs(b));
            Assert.That(b.Crop(1600, 1000, 2), Is.EqualTo(new[] { 800, 0, 800, 400 }));
            Assert.That(a.Crop(1600, 1000, 2), Is.EqualTo(new[] { 0, 100, 1600, 800 }));
            gallery.Remove(b);
            Assert.That(gallery.Wallpaper, Is.Null);
            Assert.That(gallery.Bindings, Is.Empty);
            Assert.That(gallery.Select("chart", a.Id, random), Is.SameAs(a));
            gallery.Remove(a);
            Assert.That(gallery.Global, Is.Null);
            Assert.That(gallery.Shuffle, Is.False);
            Assert.Throws<InvalidDataException>(() => new BackgroundGallery.Photo { Id = "../bad" }.FileAt("root"));
        }

        [Test]
        public void GalleryIndexRoundTripsAndRejectsOversizedImages()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                var gallery = new BackgroundGallery();
                var photo = new BackgroundGallery.Photo { Brightness = 4 };
                gallery.Images.Add(photo);
                gallery.Wallpaper = photo.Id;
                gallery.Bindings["chart"] = photo.Id;
                gallery.Save(root);
                var restored = BackgroundGallery.Read(root);
                Assert.That(restored.Wallpaper, Is.EqualTo(photo.Id));
                Assert.That(restored.Select("chart", null, new Random()).Brightness, Is.EqualTo(4));
                byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");
                File.WriteAllBytes(photo.FileAt(root), png);
                Assert.That(BackgroundGallery.ReadImage(photo.FileAt(root)), Is.EqualTo(png));
                png[18] = 20;
                File.WriteAllBytes(photo.FileAt(root), png);
                Assert.Throws<InvalidDataException>(() => BackgroundGallery.ReadImage(photo.FileAt(root)));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [Test]
        public void LayoutAndTouchRegionsRoundTripWithoutChangingLegacyActions()
        {
            var prefs = new CompanionPreferences { Mirrored = true, X = .2f, FreePosition = true, Size = 2 };
            Assert.That(prefs.EventAt(.92f), Is.EqualTo(1));
            prefs.Zoned = true;
            prefs.ActionAt(prefs.EventAt(.92f)).Line = "hello";
            Assert.That(prefs.EventAt(.33f), Is.EqualTo(5));
            Assert.That(prefs.EventAt(.1f), Is.EqualTo(6));
            var book = new CompanionBook { Partners = { ["main/overlay"] = prefs } };
            var copy = CompanionBook.Decode(book.Encode()).SettingsFor("main/overlay");
            Assert.That(copy.ActionAt(4).Line, Is.EqualTo("hello"));
            Assert.That(copy.X, Is.EqualTo(.2f));
            copy.ResetLayout();
            Assert.That(copy.Zoned && !copy.FreePosition && !copy.Mirrored, Is.True);
            copy.Y = 2;
            Assert.That(copy.Valid, Is.False);
        }

        [Test]
        public void SlowestPercentUsesMeanFrameTimeAndExpiresOldFrames()
        {
            var tail = new OpenSekai.Diagnostics.FrameTail();
            tail.Add(40);
            tail.Add(60);
            for (int i = 0; i < 198; i++) tail.Add(10);
            tail.Summarize(40);
            Assert.That(tail.Slow, Is.EqualTo(2));
            Assert.That(tail.Low, Is.EqualTo(20));
            for (int i = 0; i < 5000; i++) tail.Add(10);
            tail.Summarize(25);
            Assert.That(tail.Count, Is.EqualTo(1000));
            Assert.That(tail.Low, Is.EqualTo(100));
            Assert.That(tail.Slow, Is.Zero);
            tail.Reset();
            Assert.That(tail.Count, Is.Zero);
        }

        [Test]
        public void ExpressionBlendsFromTheMotionAndRejectsDuplicateParameters()
        {
            string json = @"{'FadeInTime':0.4,'Parameters':[
                {'Id':'mouth','Value':0.5},
                {'Id':'brow','Value':2,'Blend':'Multiply'},
                {'Id':'eye','Value':0,'Blend':'Overwrite'}]}";
            var expression = MaterialCompanionExpression.Decode(json);
            Assert.That(expression.FadeIn, Is.EqualTo(.4f));
            var p = expression.Parameters;
            Assert.That(p[0].Apply(.4f, .5f, 0, 1), Is.EqualTo(.65f).Within(.0001f));
            Assert.That(p[0].Apply(.9f, 1, 0, 1), Is.EqualTo(1));
            Assert.That(p[1].Apply(.3f, 1, 0, 1), Is.EqualTo(.6f));
            Assert.That(p[2].Apply(.5f, .5f, 0, 1), Is.EqualTo(.25f));
            Assert.Throws<InvalidDataException>(() => MaterialCompanionExpression.Decode(json.Replace("eye", "mouth")));
            Assert.Throws<InvalidDataException>(() => MaterialCompanionExpression.Decode(json.Replace("Multiply", "Other")));
        }

        [Test]
        public void ResultReactionsPrioritizeAwardsAndSeparateRepeatedFailures()
        {
            Assert.That(ResultCompanion.Reaction(ClearAward.AllPerfect, true, 0, 0).Pose, Is.EqualTo(Sekai.Live.LiveCompanionPose.AllPerfect));
            Assert.That(ResultCompanion.Reaction(ClearAward.FullCombo, true, 0, 0).Caption, Does.Contain("新高"));
            Assert.That(ResultCompanion.Reaction(ClearAward.Clear, false, 0, 2).Caption, Is.EqualTo("就差一点"));
            Assert.That(ResultCompanion.Reaction(ClearAward.None, false, 2, 8).Line, Does.Contain("连续 2 次"));
        }

        [Test]
        public void DeviceProfileRoundTripRestoresCalibrationWithoutChangingRules()
        {
            var source = new Sekai.LiveSettingData { AudioLatencyMs = 85, VisualLatencyMs = -10, JudgeOffsetMs = 12,
                StageOffsetX = .1f, NoteSpeed = 9.5f, NoteShowRate = .75f, FrameRateLimit = 120 };
            var target = new Sekai.LiveSettingData { IsMirror = true, UseLegacyJudgeTiming = true };
            var json = Newtonsoft.Json.JsonConvert.SerializeObject(DeviceProfile.Capture(source));
            Newtonsoft.Json.JsonConvert.DeserializeObject<DeviceProfile>(json).Apply(target);
            Assert.That(target.AudioLatencyMs, Is.EqualTo(85));
            Assert.That(target.VisualLatencyMs, Is.EqualTo(-10));
            Assert.That(target.JudgeOffsetMs, Is.EqualTo(12));
            Assert.That(target.NoteShowRate, Is.EqualTo(.75f));
            Assert.That(target.NoteSpeed, Is.EqualTo(9.5f));
            Assert.That(target.StageOffsetX, Is.EqualTo(.1f));
            Assert.That(target.FrameRateLimit, Is.EqualTo(120));
            Assert.That(target.IsMirror && target.UseLegacyJudgeTiming, Is.True);
        }

        [Test]
        public void TrainingBackupRoundTripsAndPrefersBetterGhost()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                var key = new string('a', 64);
                string Ghost(int score) => GhostReplayStore.Export(new GhostReplay(key, 1, new[] { 0, score }, new[] { 0, 1 }));
                var source = new TrainingArchive();
                source.Ghosts[key] = Ghost(400);
                source.Lists["我的收藏"] = new HashSet<string> { key };
                source.Marks[key] = new List<double> { 2, 4 };
                source.Templates.Add(new PracticeTemplate("test", new[] { PracticeStep.Play(.8f) }));
                source.Clips.Add(new PracticeClip { Id = "test", ChartKey = key, From = 1, Template = source.Templates[0] });
                source.Journal = new TrainingProgress { Sessions = 12 };
                source.Plan = new AtlasModesPanel.TodayPlan { Day = DateTime.Today, Tasks = new List<TrainingRecommendations.TaskItem>
                    { new() { Chart = key, Done = true } } };
                source.Stage(root);
                string zip = Path.Combine(root, "player.zip");
                ProfileBackupArchive.Write(zip, Path.Combine(root, "history"), new ProfileAppearance("test", "miku"),
                    new DanArchive(), new AchievementClaims(), new CoinSpending(), new Dictionary<string, string>(), trainingDirectory: root);
                var incoming = ProfileBackupArchive.Unpack(zip, Path.Combine(root, "history")).Item7;
                var local = new TrainingArchive();
                local.Ghosts[key] = Ghost(500);
                local.Lists["我的收藏"] = new HashSet<string> { "other" };
                Assert.That(local.Merge(incoming), Is.True);
                Assert.That(local.Merge(incoming), Is.False);
                Assert.That(local.Ghosts[key], Is.EqualTo(Ghost(500)));
                Assert.That(local.Lists["我的收藏"].Count, Is.EqualTo(2));
                Assert.That(local.Journal.Sessions, Is.EqualTo(12));
                Assert.That(local.Plan.Tasks[0].Done, Is.True);
                Assert.That(local.Clips.Count, Is.EqualTo(1));
                Assert.That(local.Marks[key], Is.EqualTo(new[] { 2d, 4d }));
                Assert.That(local.Templates[0].Name, Is.EqualTo("test"));
                incoming.Ghosts["../bad"] = Ghost(300);
                Assert.Throws<InvalidDataException>(() => TrainingArchive.Decode(System.Text.Encoding.UTF8.GetString(incoming.Encode())));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
    }
}
