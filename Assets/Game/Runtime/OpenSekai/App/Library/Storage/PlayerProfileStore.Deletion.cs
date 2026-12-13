using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Storage;
using UnityEngine;

namespace OpenSekai.App.Library
{
    public sealed partial class PlayerProfileStore
    {
        // Within an archive the journal is append-only. Any rewrite selects a fresh archive.
        private const string BACKUP_MARKER = "history-backup.bytes";

        // Older byte-only markers could describe an export that silently omitted a damaged
        // row or included a row the importer rejects. Require one verified export.
        private static string BackupMarker(long bytes) => "validated:" + bytes.ToString(CultureInfo.InvariantCulture);

        public bool HasCurrentBackup
        {
            get
            {
                string marker = Path.Combine(_directory, BACKUP_MARKER);
                return File.Exists(marker) && File.ReadAllText(marker) == BackupMarker(HistoryLength());
            }
        }

        internal void MarkBackupSaved(string directory, long bytes)
        {
            if (_directory == directory && HistoryLength() == bytes && SongPackageStorage.ActivePlayerDirectory(_root) == directory)
                AtomicFile.WriteAllText(Path.Combine(directory, BACKUP_MARKER), BackupMarker(bytes));
        }

        public void DeleteHistory(CustomMusicScorePlayHistoryRecord play)
        {
            if (play == null) throw new ArgumentNullException(nameof(play));
            ReplaceHistory(play);
        }

        public void DeleteAllHistory() => ReplaceHistory(null);

        private void ReplaceHistory(CustomMusicScorePlayHistoryRecord play)
        {
            RequireIdle();
            if (SongPackageStorage.ActivePlayerDirectory(_root) != _directory)
                throw new InvalidOperationException("The active archive changed.");
            bool backedUp = HasCurrentBackup;
            if (play == null && !backedUp) throw new InvalidOperationException("Export the current history first.");
            if (play != null && !History.Contains(play)) throw new InvalidOperationException("The selected run changed.");

            CancelPendingPreview();
            RetireInactiveGenerations();
            string id = Guid.NewGuid().ToString("N");
            string stage = Path.Combine(Archives, id);
            Directory.CreateDirectory(stage);
            try
            {
                string path = Path.Combine(stage, SongPackageStorage.PLAY_HISTORY_FILE_NAME);
                using (var writer = new StreamWriter(path, false, ProfileBackupArchive.Utf8))
                {
                    if (play != null) CopyExcept(play, writer);
                }
                if (File.Exists(DanPath)) File.Copy(DanPath, Path.Combine(stage, DAN_FILE));
                if (File.Exists(SpendingPath)) File.Copy(SpendingPath, Path.Combine(stage, SPENDING_FILE));
                if (TrainingDirectory != _legacyTraining)
                {
                    var directory = Path.Combine(stage, "training-data");
                    Directory.CreateDirectory(directory);
                    foreach (string file in TrainingArchive.Paths(TrainingDirectory))
                    {
                        string dest = Path.Combine(directory, Path.GetRelativePath(TrainingDirectory, file));
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        File.Copy(file, dest);
                    }
                }
                if (HasCompanions) File.Copy(CompanionPath, Path.Combine(stage, COMPANION_FILE));
                if (File.Exists(ProfilePath)) File.Copy(ProfilePath, Path.Combine(stage, PROFILE_FILE));
                var (history, summaries) = IndexHistory(path);
                history.DanSource = ReadDanArchive;
                var claims = ReadClaims().AfterHistoryDeletion(play);
                if (claims.Count > 0 || claims.RetryCount > 0) File.WriteAllText(Path.Combine(stage, ACHIEVEMENTS_FILE), JsonConvert.SerializeObject(claims));
                if (play != null) History.TransferPendingTo(history, play.RecordId);
                if (play != null && backedUp)
                    File.WriteAllText(Path.Combine(stage, BACKUP_MARKER), BackupMarker(new FileInfo(path).Length));
                ActivateHistory(id, history, summaries);
            }
            catch
            {
                if (_directory != stage) DiscardDirectory(stage);
                throw;
            }
        }

        private void CopyExcept(CustomMusicScorePlayHistoryRecord play, StreamWriter writer)
        {
            int lineNumber = 0;
            bool removed = false;
            foreach (string line in ProfileBackupArchive.LocalLines(HistoryPath))
            {
                lineNumber++;
                bool matches = lineNumber == play.SourceLine;
                if (!string.IsNullOrWhiteSpace(play.RecordId))
                {
                    // Duplicate copies of one ID represent a single timeline entry.
                    try { matches = JsonConvert.DeserializeObject<CustomMusicScorePlayHistoryRecord>(line)?.RecordId == play.RecordId; }
                    catch (JsonException) { matches = false; }
                }
                if (matches) removed = true;
                // A line export would leave out is not carried into the new archive either (I2).
                else if (!ProfileBackupArchive.IsDamagedHistoryLine(line)) writer.WriteLine(line);
            }
            if (!removed) throw new InvalidOperationException("The selected run no longer exists.");
        }

        // Also runs on the worker that prepares a backup's preview, so nothing here may teach SameChart.
        private static (RankingHistory, PlayHistorySummaryCache) IndexHistory(string path, IReadOnlyDictionary<string, string> incomingCharts = null)
        {
            var summaries = new PlayHistorySummaryCache();
            summaries.Prepare(path, incomingCharts);
            var history = new RankingHistory(path, summaries) { IncomingCharts = incomingCharts };
            history.Read();
            return (history, summaries);
        }

        private void ActivateHistory(string id, RankingHistory history, PlayHistorySummaryCache summaries)
        {
            string next = Path.Combine(Archives, id);
            // R-I4: the new generation reaches storage before the pointer names it. The generation it
            // replaces stays on disk as the pointer's fallback and is only retired at the next switch.
            foreach (string file in Directory.GetFiles(next, "*", SearchOption.AllDirectories)) AtomicFile.Sync(file);
            string previous = _directory == _root ? string.Empty : Path.GetFileName(_directory);
            AtomicFile.WriteAllText(Path.Combine(Archives, SongPackageStorage.PREVIOUS_ARCHIVE_POINTER), previous, durable: true);
            AtomicFile.WriteAllText(Path.Combine(Archives, SongPackageStorage.ACTIVE_ARCHIVE_POINTER), id, durable: true);
            _directory = next;
            if (ReferenceEquals(this, _local)) OpenSekai.App.Playback.TrainingJournal.Invalidate();
            _cachedDan = null;
            _cachedClaims = null;
            _spending = null;
            History = history;
            History.DanSource = ReadDanArchive;
            History.ClaimsSource = ReadClaims;
            Summaries = summaries;
        }

        /// <summary>
        /// Deletes generations no pointer needs any more, before a new switch: everything but the
        /// active one, and, once a generation is active, the original history in the songs folder.
        /// </summary>
        private void RetireInactiveGenerations()
        {
            if (Directory.Exists(Archives))
                foreach (string generation in Directory.GetDirectories(Archives))
                    if (generation != _directory && Guid.TryParseExact(Path.GetFileName(generation), "N", out _))
                        DiscardDirectory(generation);
            if (_directory == _root) return;
            // The initial archive shares its directory with installed songs.
            string original = Path.Combine(_root, SongPackageStorage.PLAY_HISTORY_FILE_NAME);
            try
            {
                File.Delete(original);
                File.Delete(PlayHistorySummaryCache.SnapshotPathOf(original));
                File.Delete(Path.Combine(_root, BACKUP_MARKER));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning("[Profile] Could not clean retired history: " + e.Message);
            }
        }
    }
}
