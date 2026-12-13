using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenSekai.App.Library;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Playback;

namespace OpenSekai.Tests.EditMode.Packages
{
    public sealed class PlayerProfileStoreTests
    {
        private string _root, _sourceRoot, _targetRoot, _backup;
        private PlayerProfileStore _source, _target;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "OpenSekaiProfile-" + Guid.NewGuid().ToString("N"));
            _sourceRoot = Path.Combine(_root, "source");
            _targetRoot = Path.Combine(_root, "target");
            _backup = Path.Combine(_root, "player.zip");
            _source = new PlayerProfileStore(_sourceRoot);
            _target = new PlayerProfileStore(_targetRoot);
            _source.SetAppearance("初音", "miku");
            Save(_source, "a", "A");
            Save(_source, "b", "B");
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_root, true);

        [Test]
        public void CompanionOnlyImportWaitsForConfirmationAndDetectsLocalChanges()
        {
            _source.ExportBackup(_backup);
            _target.ConfirmImport(_target.PreviewBackup(_backup).Id);
            var book = new CompanionBook();
            book.For("pack/a").Record(DateTime.Today, false, false);
            _source.SaveCompanions(book);
            _source.ExportBackup(_backup);
            var preview = _target.PreviewBackup(_backup);
            Assert.That(preview.CompanionsChanged, Is.True);
            Assert.That(_target.HasCompanions, Is.False);
            _target.CancelImport(preview.Id);
            preview = _target.PreviewBackup(_backup);
            _target.SaveCompanions(new CompanionBook());
            Assert.Throws<InvalidOperationException>(() => _target.ConfirmImport(preview.Id));
            _target.ConfirmImport(_target.PreviewBackup(_backup).Id);
            Assert.That(_target.ReadCompanions().Bonds["pack/a"].Sessions, Is.EqualTo(1));
        }

        [Test]
        public void RestoreReopenAppendAndRepeatUseSameRankingAndHistory()
        {
            _source.ExportBackup(_backup);
            var preview = _target.PreviewBackup(_backup);
            Assert.That(preview.Added, Is.EqualTo(2));
            Assert.That(_target.Read().Best30.Total, Is.Zero);
            File.Delete(_backup);
            var restored = _target.ConfirmImport(preview.Id);
            Assert.That(restored.Appearance.Nickname, Is.EqualTo("初音"));
            Assert.That(restored.Best30.Total, Is.EqualTo(restored.Best30.Entries.Sum(entry => entry.Points)));
            Assert.That(restored.Best30.Total, Is.EqualTo(632));
            _target = new PlayerProfileStore(_targetRoot);
            Assert.That(_target.Read().Appearance.AvatarId, Is.EqualTo("miku"));
            Save(_target, "c", "C");
            _source.ExportBackup(_backup);
            var repeat = _target.PreviewBackup(_backup);
            Assert.That(repeat.Duplicates, Is.EqualTo(2));
            Assert.That(repeat.Added, Is.Zero);
            Assert.That(_target.ConfirmImport(repeat.Id).Best30.Total, Is.EqualTo(948));
            var page = _target.ReadHistory(1, 1);
            Assert.That(page.TotalCount, Is.EqualTo(3));
            Assert.That(page.Records.Single().RecordId, Is.EqualTo("b"));
            Assert.That(_target.ReadHistory(int.MaxValue, 1).Records, Is.Empty);
        }

        [Test]
        public void SpendingAndBalanceFollowTheRecordsAcrossRestartsDeletionAndBackupMerges()
        {
            Assert.That(_source.ReadCoins(), Is.EqualTo(60));
            Assert.That(_source.SpendCoins("order-1", "头像", 40), Is.True);
            Assert.That(_source.SpendCoins("order-1", "头像", 40), Is.False);
            Assert.Throws<InvalidDataException>(() => _source.SpendCoins("order-1", "头像", 41));
            Assert.Throws<InvalidOperationException>(() => _source.SpendCoins("order-2", "头像", 21));
            Assert.Throws<ArgumentException>(() => _source.SpendCoins("order-2", "头像", -1));
            Assert.That(new PlayerProfileStore(_sourceRoot).ReadCoins(), Is.EqualTo(20));
            _source.ExportBackup(_backup);
            var preview = _target.PreviewBackup(_backup);
            Assert.That(preview.PurchasesAdded, Is.EqualTo(1));
            Assert.That(_target.ConfirmImport(preview.Id).Coins, Is.EqualTo(20));
            _target.DeleteHistory(_target.ReadHistory(0, 1).Records.Single());
            Assert.That(_target.ReadCoins(), Is.EqualTo(30));
            Assert.That(_target.ReadPurchases(), Is.Empty);
            preview = _target.PreviewBackup(_backup);
            Assert.That(preview.PurchasesAdded, Is.EqualTo(1));
            Assert.That(_target.ConfirmImport(preview.Id).Coins, Is.EqualTo(20));
            preview = _target.PreviewBackup(_backup);
            Assert.That(preview.HasChanges, Is.False);
            Assert.That(_target.ConfirmImport(preview.Id).Coins, Is.EqualTo(20));
        }

        [Test]
        public void ManualRefreshReplaysHistoryEvenWhenItsFileLengthIsUnchanged()
        {
            Assert.That(_source.ReadCoins(), Is.EqualTo(60));
            string path = Path.Combine(_sourceRoot, SongPackageStorage.PLAY_HISTORY_FILE_NAME);
            string original = File.ReadAllText(path);
            string duplicate = original.Replace("\"recordId\":\"b\"", "\"recordId\":\"a\"");
            Assert.That(duplicate, Is.Not.EqualTo(original));
            File.WriteAllText(path, duplicate);
            Assert.That(_source.ReadCoins(), Is.EqualTo(60));
            Assert.That(_source.RecalculateCoins(), Is.EqualTo(30));
            Assert.That(_source.ReadCoins(), Is.EqualTo(30));
        }

        [Test]
        public void DebugCreditSurvivesRestartAndRefreshRevokesNewestPurchasesAndUnequipsThem()
        {
            var settings = new OpenSekai.Shared.Settings.LiveSettingsStore(Path.Combine(_root, "live-settings.json"));
            var store = new PlayerProfileStore(_sourceRoot, settings);
            Assert.That(store.RedeemCoinCode("incorrect"), Is.False);
            Assert.That(store.ReadCoins(), Is.EqualTo(60));
            store.SpendCoins("first", "keep", 30);
            Assert.That(store.RedeemCoinCode(" debug-coins "), Is.True);
            Assert.That(store.RedeemCoinCode("DEBUG-COINS"), Is.True);
            store.SpendCoins("second", ShopAvatars.ItemId("halo"), 1000);
            string stage = Sekai.LiveStages.DEEP_SPACE;
            store.SpendCoins("third", Sekai.LiveStages.ItemId(stage), 1000);
            store.SetAppearance("初音", "halo");
            var live = settings.Load();
            live.LiveBackgroundId = stage;
            settings.Save(live);
            SpacePurchases(Path.Combine(_sourceRoot, PlayerProfileStore.SPENDING_FILE), "first", "second", "third");

            store = new PlayerProfileStore(_sourceRoot, settings);
            Assert.That(store.Read().Coins, Is.EqualTo(18030));
            Assert.That(store.Read().Appearance.AvatarId, Is.EqualTo("halo"));
            store.ExportBackup(_backup);
            var preview = _target.PreviewBackup(_backup);
            Assert.That(preview.Result.Coins, Is.EqualTo(30));
            Assert.That(preview.PurchasesAdded, Is.EqualTo(1));
            Assert.That(_target.ConfirmImport(preview.Id).Appearance.AvatarId, Is.EqualTo(PlayerProfileStore.DEFAULT_AVATAR));
            Assert.That(_target.ReadPurchases().Single().Item, Is.EqualTo("keep"));

            Assert.That(store.RecalculateCoins(), Is.EqualTo(30));
            Assert.That(store.ReadPurchases().Single().Item, Is.EqualTo("keep"));
            Assert.That(store.OwnsAvatar("halo"), Is.False);
            Assert.That(new OpenSekai.Shared.Settings.LiveSettingsStore(Path.Combine(_root, "live-settings.json")).Load().LiveBackgroundId, Is.Null);
            Assert.That(store.RecalculateCoins(), Is.EqualTo(30));
            // Buying them again must not silently re-equip a revoked item.
            store.RedeemCoinCode("DEBUG-COINS");
            store.SpendCoins("second", ShopAvatars.ItemId("halo"), 1000);
            Assert.That(store.Read().Appearance.AvatarId, Is.EqualTo(PlayerProfileStore.DEFAULT_AVATAR));
        }

        [Test]
        public void ARefusedSettingsWriteNeitherFailsTheCoinsNorKeepsATakenBackStageForGood()
        {
            // The settings file's folder is a file: every settings write fails until it goes.
            string blocker = Path.Combine(_root, "blocked");
            File.WriteAllText(blocker, string.Empty);
            var settings = new OpenSekai.Shared.Settings.LiveSettingsStore(Path.Combine(blocker, "live-settings.json"));
            var store = new PlayerProfileStore(_sourceRoot, settings);
            store.RedeemCoinCode("debug-coins");
            string stage = Sekai.LiveStages.DEEP_SPACE;
            store.SpendCoins("stage", Sekai.LiveStages.ItemId(stage), 1000);
            settings.Load().LiveBackgroundId = stage;

            // Taking the purchase back is what the balance rests on; the stage waits for a write that works (X-E3).
            Assert.That(store.RecalculateCoins(), Is.EqualTo(60));
            Assert.That(store.ReadPurchases(), Is.Empty);
            Assert.That(settings.Load().LiveBackgroundId, Is.EqualTo(stage));
            File.Delete(blocker);
            Assert.That(store.ReadCoins(), Is.EqualTo(60));
            Assert.That(settings.Load().LiveBackgroundId, Is.Null);
        }

        [Test]
        public void PurchaseOnlyMergeCanBeCancelledAndConflictingReceiptsLeaveTheWalletIntact()
        {
            _source.ExportBackup(_backup);
            _target.ConfirmImport(_target.PreviewBackup(_backup).Id);
            _source.SpendCoins("one", "头像", 10);
            _source.ExportBackup(_backup);
            var preview = _target.PreviewBackup(_backup);
            Assert.That(preview.Added, Is.Zero);
            Assert.That(preview.PurchasesAdded, Is.EqualTo(1));
            Assert.That(preview.HasChanges, Is.True);
            Assert.That(preview.Result.Coins, Is.EqualTo(50));
            _target.CancelImport(preview.Id);
            Assert.That(_target.ReadCoins(), Is.EqualTo(60));
            _target.SpendCoins("one", "皮肤", 20);
            Assert.Throws<InvalidDataException>(() => _target.PreviewBackup(_backup));
            Assert.That(_target.ReadCoins(), Is.EqualTo(40));
        }

        [Test]
        public void ConflictsKeepLocalAndMissingLegacyIdsAreReported()
        {
            File.AppendAllText(Path.Combine(_sourceRoot, "PlayHistory.jsonl"),
                "{\"schemaVersion\":1,\"title\":\"no id\"}\n{\"schemaVersion\":2,\"recordId\":\"legacy\"}\n");
            _source.ExportBackup(_backup);
            Save(_target, "a", "local");
            _target.SetAppearance("Local", "default");
            var preview = _target.PreviewBackup(_backup);
            Assert.That(preview.ConflictingIds, Is.EqualTo(new[] { "a" }));
            Assert.That(preview.MissingIdLines, Is.EqualTo(new[] { 3 }));
            Assert.That(preview.Added, Is.EqualTo(2));
            Assert.That(_target.ConfirmImport(preview.Id).Appearance.Nickname, Is.EqualTo("Local"));
            var history = _target.ReadHistory(0, 10);
            Assert.That(history.TotalCount, Is.EqualTo(3));
            Assert.That(history.Records.Single(p => p.RecordId == "a").ScoreKey, Is.EqualTo("local"));
            Assert.That(_target.Read().Best30.Total, Is.EqualTo(632));
            string path = Path.Combine(SongPackageStorage.ActivePlayerDirectory(_targetRoot), "PlayHistory.jsonl");
            Assert.That(_target.Summaries.Load(path)["local"].PlayCount, Is.EqualTo(1));
        }

        [Test]
        public void CancelInterruptedPreviewAndConcurrentPlayKeepLiveArchive()
        {
            _source.ExportBackup(_backup);
            var initial = _target.PreviewBackup(_backup);
            _target.CancelImport(initial.Id);
            Assert.Throws<InvalidOperationException>(() => _target.ConfirmImport(initial.Id));
            var stale = _target.PreviewBackup(_backup);
            Save(_target, "c", "C");
            Assert.Throws<InvalidOperationException>(() => _target.ConfirmImport(stale.Id));
            var abandoned = _target.PreviewBackup(_backup);
            var restarted = new PlayerProfileStore(_targetRoot);
            Assert.That(restarted.ReadHistory(0, 10).TotalCount, Is.EqualTo(1));
            Assert.Throws<InvalidOperationException>(() => restarted.ConfirmImport(abandoned.Id));
            Assert.That(restarted.PreviewBackup(_backup).Result.Best30.Total, Is.EqualTo(948));
        }

        // M3-P1-3: plays from before runs recorded their chart are told apart on a new device by the table in the backup.
        [Test]
        public void ABackupTellsTheNewDeviceWhichChartItsOldPlaysWereOn()
        {
            string previous = SameChart.FilePath;
            try
            {
                SameChart.FilePath = Path.Combine(_root, "old-device.json");
                SameChart.Learn("A", "pjsk-1-master");
                SameChart.Learn("never played", "pjsk-9-master");
                _source.ExportBackup(_backup);

                SameChart.FilePath = Path.Combine(_root, "new-device.json");
                SameChart.Learn("C", "pjsk-1-master");
                Save(_target, "c", "C");
                Assert.That(_target.Read().Best30.Entries.Count, Is.EqualTo(1));
                var cancelled = _target.PreviewBackup(_backup);
                Assert.That(cancelled.SameChartsAdded, Is.EqualTo(1));
                Assert.That(cancelled.Result.Best30.Entries.Count, Is.EqualTo(2), "a and c are one chart");
                _target.CancelImport(cancelled.Id);
                Assert.That(SameChart.Aliases.Keys, Is.EqualTo(new[] { "C" }), "a preview teaches nothing");

                var preview = _target.PreviewBackup(_backup);
                var result = _target.ConfirmImport(preview.Id);
                Assert.That(SameChart.Aliases.Keys, Is.EquivalentTo(new[] { "A", "C" }));
                Assert.That(_target.Read().Best30.Total, Is.EqualTo(result.Best30.Total));
                Assert.That(_target.Read().Best30.Entries.Count, Is.EqualTo(2));
                string journal = Path.Combine(SongPackageStorage.ActivePlayerDirectory(_targetRoot), "PlayHistory.jsonl");
                Assert.That(_target.Summaries.Load(journal)["pjsk-1-master"].PlayCount, Is.EqualTo(2));
                Assert.That(_target.PreviewBackup(_backup).HasChanges, Is.False);

                // The plays are here already, from a backup without the table: the table alone is worth merging.
                SameChart.FilePath = Path.Combine(_root, "third-device.json");
                Assert.That(_target.PreviewBackup(_backup).HasChanges, Is.True);
            }
            finally { SameChart.FilePath = previous; }
        }

        // check-1: an import that could not be written changes nothing, and one that was written keeps its charts by itself.
        [Test]
        public void TheChartsOfABackupComeInTogetherWithItsPlays()
        {
            string previous = SameChart.FilePath;
            try
            {
                SameChart.FilePath = Path.Combine(_root, "old-device.json");
                SameChart.Learn("A", "pjsk-1-master");
                _source.ExportBackup(_backup);
                SameChart.FilePath = Path.Combine(_root, "new-device.json");
                var preview = _target.PreviewBackup(_backup);
                string pointer = Path.Combine(_targetRoot, "PlayerArchives", "active");
                Directory.CreateDirectory(pointer);
                Assert.Catch<IOException>(() => _target.ConfirmImport(preview.Id));
                Assert.That(SameChart.Aliases, Is.Empty);
                Directory.Delete(pointer);
                _target.ConfirmImport(preview.Id);
                Assert.That(SameChart.Aliases["A"], Is.EqualTo("pjsk-1-master"));

                // As if the game stopped, or the table could not be written, right after the switch.
                SameChart.FilePath = Path.Combine(_root, "not-written.json");
                string journal = Path.Combine(SongPackageStorage.ActivePlayerDirectory(_targetRoot), "PlayHistory.jsonl");
                Assert.That(new PlayerProfileStore(_targetRoot).Summaries.Load(journal).Keys, Does.Contain("pjsk-1-master"));
            }
            finally { SameChart.FilePath = previous; }
        }

        [TestCase(false, 3)]
        [TestCase(true, 5)]
        public void ABackupWithoutSharedChartsStaysReadableByOlderVersions(bool shared, int version)
        {
            string previous = SameChart.FilePath;
            try
            {
                SameChart.FilePath = Path.Combine(_root, "charts.json");
                SameChart.Learn(shared ? "A" : "unplayed", "pjsk-1-master");
                _source.ExportBackup(_backup);
                using (var zip = ZipFile.OpenRead(_backup))
                using (var reader = new StreamReader(zip.GetEntry("manifest.json").Open()))
                    Assert.That((int)Newtonsoft.Json.Linq.JObject.Parse(reader.ReadToEnd())["version"], Is.EqualTo(version));
                Assert.That(_target.PreviewBackup(_backup).Added, Is.EqualTo(2));
            }
            finally { SameChart.FilePath = previous; }
        }

        [TestCase("modified")]
        [TestCase("extra")]
        [TestCase("version")]
        [TestCase("truncated")]
        public void InvalidArchiveCannotChangeProfile(string damage)
        {
            _source.ExportBackup(_backup);
            if (damage == "truncated") File.WriteAllText(_backup, "truncated");
            else
            {
                using var zip = ZipFile.Open(_backup, ZipArchiveMode.Update);
                string name = damage == "extra" ? "../other.json" : damage == "version" ? "manifest.json" : "PlayHistory.jsonl";
                zip.GetEntry(name)?.Delete();
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write("{\"format\":\"OpenSekai-Player\",\"version\":2}");
            }
            Assert.Throws<InvalidDataException>(() => _target.PreviewBackup(_backup));
            Assert.That(_target.Read().Best30.Total, Is.Zero);
            Assert.That(_target.Read().Appearance.AvatarId, Is.EqualTo("default"));
        }

        [Test]
        public async Task AsyncFileOperationsSupportCancellationAndConfirm()
        {
            await _source.ExportBackupAsync(_backup);
            var cancelled = new CancellationToken(true);
            try
            {
                await _target.PreviewBackupAsync(_backup, cancelled);
                Assert.Fail("Expected cancellation.");
            }
            catch (OperationCanceledException) { }
            Assert.That(_target.Read().Best30.Total, Is.Zero);
            var preview = await _target.PreviewBackupAsync(_backup);
            Assert.That(_target.ConfirmImport(preview.Id).Best30.Total, Is.EqualTo(632));
        }

        [TestCase("")]
        [TestCase("0123")]
        [TestCase("missing")]
        [TestCase("pointer gone")]
        public void ACutOffActivePointerFallsBackToTheGenerationItReplaced(string damage)
        {
            Save(_source, "c", "C");
            _source.ExportBackup(_backup);
            _source.DeleteHistory(_source.ReadHistory(0, 10).Records.Single(p => p.RecordId == "c"));
            string kept = SongPackageStorage.ActivePlayerDirectory(_sourceRoot);
            _source.DeleteHistory(_source.ReadHistory(0, 10).Records.Single(p => p.RecordId == "b"));
            Assert.That(Directory.Exists(kept), Is.True, "The replaced generation stays until the next switch.");
            Assert.That(File.Exists(Path.Combine(_sourceRoot, "PlayHistory.jsonl")), Is.False, "The original history retires once a generation replaced it.");

            string pointer = Path.Combine(_sourceRoot, "PlayerArchives", "active");
            if (damage == "missing")
                File.Delete(Path.Combine(SongPackageStorage.ActivePlayerDirectory(_sourceRoot), "PlayHistory.jsonl"));
            else if (damage == "pointer gone")
                File.Delete(pointer);
            else
                File.WriteAllText(pointer, damage);

            Assert.That(SongPackageStorage.ActivePlayerDirectory(_sourceRoot), Is.EqualTo(kept));
            var reopened = new PlayerProfileStore(_sourceRoot);
            Assert.That(reopened.ReadHistory(0, 10).Records.Select(p => p.RecordId), Is.EquivalentTo(new[] { "a", "b" }));
            // The fallback is a working archive: the next switch starts from it.
            reopened.DeleteHistory(reopened.ReadHistory(0, 10).Records.Single(p => p.RecordId == "a"));
            Assert.That(new PlayerProfileStore(_sourceRoot).ReadHistory(0, 10).Records.Single().RecordId, Is.EqualTo("b"));
        }

        [Test]
        public void ACutOffFirstPointerFallsBackToTheOriginalHistory()
        {
            _source.ExportBackup(_backup);
            _source.DeleteHistory(_source.ReadHistory(0, 10).Records.Single(p => p.RecordId == "b"));
            File.WriteAllText(Path.Combine(_sourceRoot, "PlayerArchives", "active"), "");
            Assert.That(SongPackageStorage.ActivePlayerDirectory(_sourceRoot), Is.EqualTo(_sourceRoot));
            Assert.That(new PlayerProfileStore(_sourceRoot).ReadHistory(0, 10).TotalCount, Is.EqualTo(2));
        }

        [Test]
        public void FailedPointerWriteLeavesOriginalDataAndPreviewCanRetry()
        {
            _source.ExportBackup(_backup);
            Save(_target, "c", "C");
            var preview = _target.PreviewBackup(_backup);
            string pointer = Path.Combine(_targetRoot, "PlayerArchives", "active");
            Directory.CreateDirectory(pointer);
            Assert.Catch<IOException>(() => _target.ConfirmImport(preview.Id));
            Assert.That(new PlayerProfileStore(_targetRoot).Read().Best30.Total, Is.EqualTo(316));
            Directory.Delete(pointer);
            Assert.That(_target.ConfirmImport(preview.Id).Best30.Total, Is.EqualTo(948));
        }

        [Test]
        public void DeletingBestThenClearingAndRestoringReplacesWarmAndPersistedIndexes()
        {
            Save(_source, "older", "A", 900000, "2026-11-21T00:00:00Z");
            Assert.Throws<InvalidOperationException>(() => _source.DeleteAllHistory());
            _source.ExportBackup(_backup);
            var reopened = new PlayerProfileStore(_sourceRoot);
            Assert.That(reopened.HasCurrentBackup, Is.True);
            string Journal() => Path.Combine(SongPackageStorage.ActivePlayerDirectory(_sourceRoot), "PlayHistory.jsonl");
            Assert.That(reopened.Summaries.Load(Journal())["A"].PlayCount, Is.EqualTo(2));
            var best = reopened.ReadHistory(0, 3).Records.Single(p => p.RecordId == "a");
            reopened.DeleteHistory(best);
            Assert.That(reopened.ReadHistory(0, 10).TotalCount, Is.EqualTo(2));
            Assert.That(reopened.Read().Best30.Entries.Single(e => e.Play.ScoreKey == "A").Play.RecordId, Is.EqualTo("older"));
            var fallback = reopened.Summaries.Load(Journal())["A"];
            Assert.That(fallback.PlayCount, Is.EqualTo(1));
            Assert.That(fallback.Best.RecordId, Is.EqualTo("older"));
            Assert.That(fallback.LastPlayedAtUtc, Is.EqualTo("2026-11-21T00:00:00Z"));
            Assert.That(reopened.History.Retry("a", out _), Is.Null);
            Assert.Throws<InvalidOperationException>(() => reopened.DeleteHistory(best));
            reopened.DeleteAllHistory();
            Assert.That(reopened.Read().Best30.Total, Is.Zero);
            Assert.That(reopened.Summaries.Load(Journal()), Is.Empty);
            Assert.That(reopened.ReadHistory(0, 10).Records, Is.Empty);
            Assert.That(reopened.Read().Appearance.Nickname, Is.EqualTo("初音"));
            reopened = new PlayerProfileStore(_sourceRoot);
            Assert.That(reopened.HasCurrentBackup, Is.False);
            Assert.That(reopened.Summaries.Load(Journal()), Is.Empty);
            var preview = reopened.PreviewBackup(_backup);
            reopened.ConfirmImport(preview.Id);
            Assert.That(reopened.HasCurrentBackup, Is.False);
            Assert.That(reopened.ReadHistory(0, 10).TotalCount, Is.EqualTo(3));
            Assert.That(reopened.Read().Best30.Total, Is.EqualTo(632));
            Assert.That(reopened.Summaries.Load(Journal())["A"].Best.RecordId, Is.EqualTo("a"));
            Assert.That(new PlayerProfileStore(_sourceRoot).Summaries.Load(Journal())["A"].PlayCount, Is.EqualTo(2));
        }

        [Test]
        public async Task TemporaryCopyAndLatePickerSuccessCannotAuthorizeClearingNewScores()
        {
            var copy = await _source.WriteBackupCopyAsync(_backup, default);
            Assert.That(_source.HasCurrentBackup, Is.False);
            Save(_source, "c", "C");
            _source.MarkBackupSaved(copy.Directory, copy.Bytes);
            Assert.Throws<InvalidOperationException>(() => _source.DeleteAllHistory());
            await _source.ExportBackupAsync(_backup);
            Assert.That(_source.HasCurrentBackup, Is.True);
            // A retired run changes the journal even though it has no library summary.
            _source.History.Submit(new CustomMusicScorePlayHistoryRecord
                { RecordId = "retired", EndReason = PlayResultKind.Retired }, null, out var summary);
            Assert.That(summary, Is.Null);
            Assert.That(new PlayerProfileStore(_sourceRoot).HasCurrentBackup, Is.False);
            Assert.Throws<InvalidOperationException>(() => _source.DeleteAllHistory());
        }

        [TestCase("{}")]
        [TestCase("{\"schemaVersion\":99,\"title\":\"future\"}")]
        public void UnrestorableJournalCannotReplaceAGoodBackupOrAuthorizeClearing(string unsupported)
        {
            _source.ExportBackup(_backup);
            byte[] good = File.ReadAllBytes(_backup);
            string path = Path.Combine(_sourceRoot, "PlayHistory.jsonl");
            File.AppendAllLines(path, new[] { unsupported });
            byte[] original = File.ReadAllBytes(path);
            Assert.Throws<InvalidDataException>(() => _source.ExportBackup(_backup));
            Assert.That(File.ReadAllBytes(_backup), Is.EqualTo(good));
            Assert.That(_source.HasCurrentBackup, Is.False);
            Assert.Throws<InvalidOperationException>(() => _source.DeleteAllHistory());
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
            _target.ConfirmImport(_target.PreviewBackup(_backup).Id);
            Assert.That(_target.ReadHistory(0, 10).TotalCount, Is.EqualTo(2));
        }

        [Test]
        public void ALegacyLengthMarkerCannotAuthorizeDeletingAnUnrestorableJournal()
        {
            string path = Path.Combine(_sourceRoot, "PlayHistory.jsonl");
            File.AppendAllLines(path, new[] { "{}" });
            File.WriteAllText(Path.Combine(_sourceRoot, "history-backup.bytes"),
                new FileInfo(path).Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.That(_source.HasCurrentBackup, Is.False);
            Assert.Throws<InvalidOperationException>(() => _source.DeleteAllHistory());
        }

        [Test]
        public void DeletingOneRunPreservesUnrelatedRowsItCannotRestore()
        {
            string path = Path.Combine(_sourceRoot, "PlayHistory.jsonl");
            const string FUTURE = "{\"schemaVersion\":99,\"title\":\"future\"}";
            File.AppendAllLines(path, new[] { FUTURE, "{torn" });
            _source.DeleteHistory(_source.ReadHistory(0, 10).Records.First());
            string current = Path.Combine(SongPackageStorage.ActivePlayerDirectory(_sourceRoot), "PlayHistory.jsonl");
            Assert.That(File.ReadAllLines(current), Does.Contain(FUTURE));
            Assert.That(File.ReadAllLines(current), Does.Not.Contain("{torn"), "a cut-off line is dropped by the export rule");
            Assert.That(_source.HasCurrentBackup, Is.False);
        }

        /// <summary>
        /// A line cut short by a failed append is left out of the backup and counted. Before, it failed every
        /// export, so the history could never be backed up or cleared (code review 2026-12-02 I2).
        /// </summary>
        [TestCase("{torn")]
        [TestCase("{\"schemaVersion\":3,\"recordId\":\"cut")]
        public void ACutOffLineIsSkippedSoTheHistoryCanBeBackedUpAndCleared(string torn)
        {
            string path = Path.Combine(_sourceRoot, "PlayHistory.jsonl");
            File.AppendAllText(path, torn);
            using (var stream = new FileStream(path, FileMode.Append)) stream.Write(new byte[] { 0x0A, 0xFF, 0xFE, 0x0A }, 0, 4);
            _source.ExportBackup(_backup);
            Assert.That(_source.LastExportSkippedRows, Is.EqualTo(2));
            Assert.That(_source.HasCurrentBackup, Is.True);
            _source.DeleteAllHistory();
            Assert.That(_source.ReadHistory(0, 10).TotalCount, Is.Zero);
            _source.ConfirmImport(_source.PreviewBackup(_backup).Id);
            Assert.That(_source.ReadHistory(0, 10).TotalCount, Is.EqualTo(2));
        }

        /// <summary>
        /// A row whose text really holds U+FFFD, written as valid UTF-8, is a row like any other: only bytes that
        /// are not UTF-8 make a line damaged (code review recheck of I2).
        /// </summary>
        [Test]
        public void ARowWhoseTextHoldsAReplacementCharacterIsKept()
        {
            string path = Path.Combine(_sourceRoot, "PlayHistory.jsonl");
            var row = Newtonsoft.Json.Linq.JObject.Parse(File.ReadLines(path).First(line => !string.IsNullOrWhiteSpace(line)));
            row["recordId"] = "replacement-character-row";
            // Any text field will do; the chart key is one every row carries.
            row["scoreKey"] = "曲名�";
            File.AppendAllText(path, row.ToString(Newtonsoft.Json.Formatting.None) + "\n", new System.Text.UTF8Encoding(false));
            int before = _source.ReadHistory(0, 10).TotalCount;

            _source.ExportBackup(_backup);
            Assert.That(_source.LastExportSkippedRows, Is.Zero);
            _source.DeleteAllHistory();
            _source.ConfirmImport(_source.PreviewBackup(_backup).Id);
            Assert.That(_source.ReadHistory(0, 10).TotalCount, Is.EqualTo(before));
            Assert.That(_source.ReadHistory(0, 10).Records.Select(r => r.ScoreKey), Does.Contain("曲名�"));
        }

        [Test]
        public void IdenticalIdlessLegacyPlaysCanBeDeletedIndividuallyAndRestoredAfterClearing()
        {
            string path = Path.Combine(_sourceRoot, "PlayHistory.jsonl");
            const string LEGACY_PLAY = "{\"schemaVersion\":1,\"title\":\"legacy\"}";
            File.AppendAllLines(path, new[] { LEGACY_PLAY, LEGACY_PLAY });
            _source.ExportBackup(_backup);
            var selected = _source.ReadHistory(0, 10).Records.Last(p => p.Title == "legacy");
            _source.DeleteHistory(selected);
            string current = Path.Combine(SongPackageStorage.ActivePlayerDirectory(_sourceRoot), "PlayHistory.jsonl");
            Assert.That(File.ReadAllLines(current).Count(line => line == LEGACY_PLAY), Is.EqualTo(1));
            _source.DeleteAllHistory();
            _source.ConfirmImport(_source.PreviewBackup(_backup).Id);
            Assert.That(_source.ReadHistory(0, 10).Records.Count(p => p.Title == "legacy"), Is.EqualTo(2));
        }

        [Test]
        public void AHistoryReadAheadIsUsedOnlyWhileTheFileIsAsItWas()
        {
            var reader = new PlayerProfileStore(_sourceRoot);
            reader.History.Preload();
            Assert.That(reader.ReadHistory(0, 10).TotalCount, Is.EqualTo(2));
            Assert.That(reader.Read().Best30.Entries.Count, Is.EqualTo(2));

            // A play saved while (or after) the worker reads: the read-ahead is stale and read again.
            var late = new PlayerProfileStore(_sourceRoot);
            late.History.Preload();
            Save(_source, "c", "C");
            Assert.That(late.ReadHistory(0, 10).TotalCount, Is.EqualTo(3));

            var empty = new PlayerProfileStore(_targetRoot);
            empty.History.Preload();
            Assert.That(empty.ReadHistory(0, 10).TotalCount, Is.Zero);
        }

        /// <summary>
        /// Dates the saved purchases a minute apart, oldest first. Purchases made back to back can share one
        /// tick of the system clock, and the newest is then no longer told by its time.
        /// </summary>
        private static void SpacePurchases(string path, params string[] oldestFirst)
        {
            var spending = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path));
            var start = new DateTimeOffset(2026, 11, 22, 0, 0, 0, TimeSpan.Zero);
            for (int i = 0; i < oldestFirst.Length; i++)
                spending["transactions"][oldestFirst[i]]["time"] = start.AddMinutes(i);
            File.WriteAllText(path, spending.ToString());
        }

        private static void Save(PlayerProfileStore store, string id, string chart, int score = 1000000,
            string when = "2026-11-22T00:00:00Z")
        {
            var play = new CustomMusicScorePlayHistoryRecord
            {
                SchemaVersion = 3, RecordId = id, ScoreKey = chart, Ranked = true, EndReason = PlayResultKind.Completed,
                PlayedAtUtc = when, FormulaVersion = RankingRules.FORMULA_VERSION,
                MaximumScore = 1000000, Life = 100, PlayLevel = 30, TotalScore = score, TotalComboCount = 10
            };
            store.History.Submit(play, null, out _);
        }
    }
}
