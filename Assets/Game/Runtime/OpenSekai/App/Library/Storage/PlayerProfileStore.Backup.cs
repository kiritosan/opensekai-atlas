using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Storage;
using UnityEngine;

namespace OpenSekai.App.Library
{
    public sealed class ProfileImportPreview
    {
        public string Id { get; internal set; }
        public int Added { get; internal set; }
        public int Duplicates { get; internal set; }
        public IReadOnlyList<string> ConflictingIds { get; internal set; }
        public IReadOnlyList<int> MissingIdLines { get; internal set; }
        public int DanDefinitionsAdded { get; internal set; }
        public int DanAttemptsAdded { get; internal set; }
        public int DanDuplicates { get; internal set; }
        public IReadOnlyList<string> DanConflictingIds { get; internal set; }
        public int AchievementsAdded { get; internal set; }
        public int RetryStartsAdded { get; internal set; }
        public int PurchasesAdded { get; internal set; }
        public int PurchasesRemoved { get; internal set; }
        /// <summary>Score keys the backup knows the chart of and this device does not: their plays join that chart's in Best 30.</summary>
        internal int SameChartsAdded { get; set; }
        public bool CompanionsChanged { get; internal set; }
        public bool TrainingChanged { get; internal set; }
        public bool HasChanges => TrainingChanged || CompanionsChanged || SameChartsAdded > 0 || PurchasesRemoved > 0 || PurchasesAdded > 0 || RetryStartsAdded > 0 || Added > 0 || RestoresAppearance || DanDefinitionsAdded > 0 || DanAttemptsAdded > 0 || AchievementsAdded > 0;
        public bool RestoresAppearance { get; internal set; }
        public PlayerProfileSnapshot Result { get; internal set; }

        /// <summary>Goals the merged records newly reach, waiting to be unlocked.</summary>
        public IReadOnlyList<string> ReachedAchievementIds { get; internal set; }
    }

    public sealed partial class PlayerProfileStore
    {
        private ProfileImportPreview _preview;
        private RankingHistory _preparedHistory;
        private PlayHistorySummaryCache _preparedSummaries;
        private IReadOnlyDictionary<string, string> _preparedCharts;
        private long _previewHistoryLength;
        private string _previewFingerprint;
        private bool _busy;

        private void RequireIdle()
        {
            if (_busy) throw new InvalidOperationException("A backup operation is in progress.");
        }

        /// <summary>History lines the last export left out because they could not be read; 0 when none.</summary>
        public int LastExportSkippedRows { get; private set; }

        public void ExportBackup(string destination)
        {
            RequireIdle();
            long bytes = HistoryLength();
            LastExportSkippedRows = ProfileBackupArchive.Write(destination, HistoryPath, ReadAppearance(), DanWithoutDebugSlots(), ReadClaims(), Spending, SameChart.Aliases, trainingDirectory: TrainingDirectory);
            MarkBackupSaved(_directory, bytes);
        }

        public async Task ExportBackupAsync(string destination, CancellationToken cancel = default)
        {
            var copy = await WriteBackupCopyAsync(destination, cancel);
            MarkBackupSaved(copy.Directory, copy.Bytes);
        }

        internal async Task<(string Directory, long Bytes)> WriteBackupCopyAsync(string destination, CancellationToken cancel)
        {
            RequireIdle();
            string directory = _directory;
            string history = HistoryPath;
            long bytes = HistoryLength();
            var appearance = ReadAppearance();
            var dan = DanWithoutDebugSlots();
            var claims = ReadClaims();
            var spending = Spending;
            var sameCharts = SameChart.Aliases;
            LastExportSkippedRows = await RunBackupAsync(
                () => ProfileBackupArchive.Write(destination, history, appearance, dan, claims, spending, sameCharts, cancel, TrainingDirectory), cancel);
            return (directory, bytes);
        }

        public Task<ProfileImportPreview> PreviewBackupAsync(string zipPath, CancellationToken cancel = default)
        {
            RequireIdle();
            long bytes = HistoryLength();
            var before = ReadAchievements();
            var debug = DebugProfile;
            string fingerprint = LocalFingerprint();
            _ = SameChart.Aliases; // Loaded here: the worker only reads them.
            return RunBackupAsync(() => Prepare(zipPath, bytes, fingerprint, before, debug, cancel), cancel);
        }

        private async Task<T> RunBackupAsync<T>(Func<T> operation, CancellationToken cancel)
        {
            RequireIdle();
            _busy = true;
            try { return await Task.Run(operation, cancel); }
            finally { _busy = false; }
        }

        public ProfileImportPreview PreviewBackup(string zipPath)
        {
            RequireIdle();
            long bytes = HistoryLength();
            var before = ReadAchievements();
            _ = SameChart.Aliases;
            return Prepare(zipPath, bytes, LocalFingerprint(), before, DebugProfile, default);
        }

        private ProfileImportPreview Prepare(string zipPath, long bytes, string fingerprint, IReadOnlyList<AchievementProgress> before,
            ProfileDebugGrants debug, CancellationToken cancel)
        {
            if (SongPackageStorage.ActivePlayerDirectory(_root) != _directory)
                throw new InvalidOperationException("The active archive changed.");
            CancelPendingPreview();
            // Any unselected generation from an interrupted preview/commit is disposable.
            RetireInactiveGenerations();

            string id = Guid.NewGuid().ToString("N");
            string stage = Path.Combine(Archives, id);
            Directory.CreateDirectory(stage);
            try
            {
                string incoming = Path.Combine(stage, "incoming.jsonl");
                var (appearance, incomingDan, incomingClaims, incomingSpending, incomingCharts, incomingCompanions, incomingTraining) = ProfileBackupArchive.Unpack(zipPath, incoming);
                string merged = Path.Combine(stage, ProfileBackupArchive.HISTORY);
                var preview = Merge(incoming, merged, cancel);
                File.Delete(incoming);
                var training = TrainingArchive.Read(TrainingDirectory);
                preview.TrainingChanged = training.Merge(incomingTraining);
                if (!training.Empty) training.Stage(Path.Combine(stage, "training-data"));
                var companions = ReadCompanions();
                preview.CompanionsChanged = companions.Merge(incomingCompanions);
                if (HasCompanions || preview.CompanionsChanged)
                    File.WriteAllText(Path.Combine(stage, COMPANION_FILE), companions.Encode());
                var dan = LoadDanArchive();
                if (dan.Definitions.Count != 0 || dan.Attempts.Count != 0) preview.RestoresAppearance = false;
                dan.Merge(incomingDan, preview);
                File.WriteAllText(Path.Combine(stage, DAN_FILE), JsonConvert.SerializeObject(dan));
                var claims = LoadClaims();
                int priorRetries = claims.RetryCount;
                preview.AchievementsAdded = claims.Merge(incomingClaims);
                preview.RetryStartsAdded = claims.RetryCount - priorRetries;
                File.WriteAllText(Path.Combine(stage, ACHIEVEMENTS_FILE), JsonConvert.SerializeObject(claims));
                var spending = LoadSpending();
                int localPurchases = spending.Count;
                var addedPurchases = spending.Merge(incomingSpending);
                // Keep the receipts until activation so even an interrupted commit can finish resetting equipped items.
                if (spending.Count > 0)
                    File.WriteAllText(Path.Combine(stage, SPENDING_FILE), JsonConvert.SerializeObject(spending));
                if (!preview.RestoresAppearance) appearance = ReadAppearance();
                File.WriteAllText(Path.Combine(stage, PROFILE_FILE), JsonConvert.SerializeObject(appearance));
                preview.SameChartsAdded = incomingCharts.Keys.Count(key => !SameChart.Loaded.ContainsKey(key));
                var (history, summaries) = IndexHistory(merged, incomingCharts);
                history.DanSource = () => dan;
                history.ClaimsSource = () => claims;
                var after = claims.Apply(history);
                var pending = new HashSet<string>(after.Where(goal => goal.State == AchievementState.Claimable).Select(goal => goal.Id));
                preview.ReachedAchievementIds = AchievementIndex.NewlyReached(before, after).Where(pending.Contains).ToList().AsReadOnly();
                var retained = spending.Reconcile(CoinIncome(history, claims), out long balance);
                preview.PurchasesAdded = addedPurchases.Count(retained.ContainsId);
                preview.PurchasesRemoved = localPurchases - (retained.Count - preview.PurchasesAdded);
                preview.Result = new PlayerProfileSnapshot(appearance, history.Read(), dan, () => claims.Rewards(history), retained, balance, debug);
                cancel.ThrowIfCancellationRequested();
                preview.Id = id;
                _previewHistoryLength = bytes;
                _previewFingerprint = fingerprint;
                _preparedHistory = history;
                _preparedSummaries = summaries;
                _preparedCharts = incomingCharts;
                _preview = preview;
                return preview;
            }
            catch
            {
                DiscardDirectory(stage);
                throw;
            }
        }

        public PlayerProfileSnapshot ConfirmImport(string previewId)
        {
            RequirePreview(previewId);
            // Any local write since the preview (a 段位 attempt, a claimed achievement, a purchase, a new
            // name) would be overwritten by the preview's merged copies, not only a new history line (X-D3).
            if (HistoryLength() != _previewHistoryLength || LocalFingerprint() != _previewFingerprint ||
                SongPackageStorage.ActivePlayerDirectory(_root) != _directory)
            {
                CancelPendingPreview();
                throw new InvalidOperationException("Local player data changed. Preview the backup again.");
            }
            var result = _preview.Result;
            if (!_preview.HasChanges)
            {
                CancelPendingPreview();
                return result;
            }
            History.TransferPendingTo(_preparedHistory);
            ActivateHistory(previewId, _preparedHistory, _preparedSummaries);
            // Only once the import is in. The summary snapshot that came in with it holds them too, so stopping here loses nothing.
            SameChart.Learn(_preparedCharts);
            ForgetPreview();
            // The merge is in from here on. A failed write while settling the coins must not be
            // reported as "nothing changed": the next coin read settles them again (R-D-g3).
            try
            {
                ReadCoins();
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                UnityEngine.Debug.LogWarning("[Profile] The backup is in; settling the coins failed and will be retried: " + exception.Message);
            }
            return result;
        }

        public void CancelImport(string previewId)
        {
            RequirePreview(previewId);
            CancelPendingPreview();
        }

        private void RequirePreview(string id)
        {
            RequireIdle();
            if (_preview == null || _preview.Id != id) throw new InvalidOperationException("Unknown backup preview.");
        }

        private void CancelPendingPreview()
        {
            if (_preview == null) return;
            DiscardDirectory(Path.Combine(Archives, _preview.Id));
            ForgetPreview();
        }

        private void ForgetPreview()
        {
            _preview = null;
            _preparedHistory = null;
            _preparedSummaries = null;
            _preparedCharts = null;
        }

        private static void DiscardDirectory(string directory)
        {
            try { Directory.Delete(directory, true); }
            catch (DirectoryNotFoundException) { }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning("[Profile] Could not clean temporary archive: " + e.Message);
            }
        }

        private long HistoryLength() => File.Exists(HistoryPath) ? new FileInfo(HistoryPath).Length : 0;

        /// <summary>Length and write time of every file a backup import replaces, as one comparable string.</summary>
        private string LocalFingerprint()
        {
            var parts = new List<string>();
            foreach (string path in new[] { HistoryPath, DanPath, ClaimsPath, SpendingPath, ProfilePath, CompanionPath })
            {
                var file = new FileInfo(path);
                parts.Add(file.Exists ? file.Length + ":" + file.LastWriteTimeUtc.Ticks : "-");
            }
            foreach (string path in TrainingArchive.Paths(TrainingDirectory))
            {
                var file = new FileInfo(path);
                parts.Add(file.Name + ":" + file.Length + ":" + file.LastWriteTimeUtc.Ticks);
            }
            return string.Join("|", parts);
        }

        private ProfileImportPreview Merge(string incoming, string merged, CancellationToken cancel)
        {
            var known = new Dictionary<string, string>(StringComparer.Ordinal);
            var missing = new List<int>();
            var conflicts = new List<string>();
            var preview = new ProfileImportPreview();
            bool hasLocalPlays = false;
            using var writer = new StreamWriter(merged, false, ProfileBackupArchive.Utf8);
            if (File.Exists(HistoryPath))
                foreach (string line in ProfileBackupArchive.LocalLines(HistoryPath))
                {
                    cancel.ThrowIfCancellationRequested();
                    // Legacy rows and unknown fields stay verbatim; a line export would leave out is dropped
                    // here as well, so the merged journal can always be exported again (I2).
                    if (ProfileBackupArchive.IsDamagedHistoryLine(line)) continue;
                    writer.WriteLine(line);
                    var row = ProfileBackupArchive.TryLocalRow(line);
                    if (row == null) continue;
                    hasLocalPlays = true;
                    string id = (string)row["recordId"];
                    if (!string.IsNullOrWhiteSpace(id)) known.TryAdd(id, line);
                }
            preview.RestoresAppearance = !hasLocalPlays && !File.Exists(ProfilePath);
            int lineNumber = 0;
            foreach (string line in File.ReadLines(incoming, ProfileBackupArchive.Utf8))
            {
                cancel.ThrowIfCancellationRequested();
                lineNumber++;
                var (row, record) = ProfileBackupArchive.ReadHistoryRow(line, lineNumber);
                if (string.IsNullOrWhiteSpace(record.RecordId))
                {
                    // In an empty journal even identical legacy runs can be restored verbatim.
                    // During a merge they have no stable key for deduplication.
                    if (hasLocalPlays) { missing.Add(lineNumber); continue; }
                    writer.WriteLine(line);
                    preview.Added++;
                    continue;
                }
                if (known.TryGetValue(record.RecordId, out string previous))
                {
                    if (JToken.DeepEquals(ProfileBackupArchive.Parse(previous), row)) preview.Duplicates++;
                    else conflicts.Add(record.RecordId);
                    continue;
                }
                writer.WriteLine(line);
                known.Add(record.RecordId, line);
                preview.Added++;
            }
            preview.ConflictingIds = conflicts.AsReadOnly();
            preview.MissingIdLines = missing.AsReadOnly();
            return preview;
        }

    }
}
