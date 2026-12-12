using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Newtonsoft.Json;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Playback;
using UnityEngine;

namespace OpenSekai.App.Library
{
    // Calls from the live, page and file picker are on Unity's main thread.
    internal sealed class RankingHistory
    {
        private readonly string _path;
        private readonly PlayHistorySummaryCache _library;
        private Best30Index _board = new();
        private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
        private readonly Dictionary<string, CustomMusicScorePlayHistoryRecord> _pending = new(StringComparer.Ordinal);
        private long _playCoins;
        internal long PlayCoins
        {
            get { EnsureLoaded(); return _playCoins; }
        }

        private long _bytes = -1;
        private Task<Loaded> _preload;
        private RankingSettlement _last;
        private List<CustomMusicScorePlayHistoryRecord> _timeline = new();
        internal Func<DanArchive> DanSource { private get; set; }
        internal Func<AchievementClaims> ClaimsSource { private get; set; }

        /// <summary>
        /// Reads the 段位 archive and the claims for <see cref="Preload"/>, on a worker thread, with a stamp of
        /// the files they came from; <see cref="SourcesStamp"/> gives the stamp of the files as they are now.
        /// </summary>
        internal Func<(DanArchive Dan, AchievementClaims Claims, string Stamp)> PreloadSources { private get; set; }
        internal Func<string> SourcesStamp { private get; set; }
        private AchievementIndex _achievements;
        internal event Action Appended;

        private AchievementIndex Achievements => _achievements ??= AchievementIndex.Build(_timeline, DanSource?.Invoke(), ClaimsSource?.Invoke()?.RetryEvents);

        internal IReadOnlyList<AchievementProgress> ReadAchievements()
        {
            EnsureLoaded();
            return Achievements.Snapshot();
        }

        internal IReadOnlyList<AchievementProgress> ReadLegacyAchievements()
        {
            EnsureLoaded();
            return Achievements.LegacySnapshot();
        }

        private long _achievementRevision;
        internal long AchievementRevision
        {
            get { EnsureLoaded(); return _achievementRevision; }
        }

        internal void InvalidateAchievements()
        {
            _achievements = null;
            _achievementRevision++;
        }

        internal void AppendAchievement(AchievementEvent contribution)
        {
            _achievementRevision++;
            if (_achievements != null && !_achievements.TryAppend(contribution)) _achievements = null;
        }

        private RankingSettlement WithReached(RankingSettlement receipt)
        {
            var ids = Achievements.ForPlay(receipt.PlayId);
            if (ids.Count > 0 && ClaimsSource != null) ids = ClaimsSource().WithoutUnlocks(ids);
            return ids.Count == 0 ? receipt : new RankingSettlement(receipt.PlayId, receipt.ScoreKey, receipt.Eligibility,
                receipt.SaveState, receipt.Award, receipt.BasePoints, receipt.Before, receipt.After, ids, receipt.CoinReward);
        }

        internal bool Contains(CustomMusicScorePlayHistoryRecord record)
        {
            EnsureLoaded();
            return _timeline.Contains(record);
        }

        internal HistoryPage ReadPage(int offset, int limit)
        {
            if (offset < 0 || limit <= 0) throw new ArgumentOutOfRangeException();
            EnsureLoaded();
            int start = Math.Min(offset, _timeline.Count);
            return new HistoryPage(_timeline.Count,
                _timeline.GetRange(start, Math.Min(limit, _timeline.Count - start)).AsReadOnly());
        }

        internal void TransferPendingTo(RankingHistory next, string deletedId = null)
        {
            foreach (var pair in _pending)
                if (pair.Key != deletedId) next._pending[pair.Key] = pair.Value;
        }

        internal RankingHistory(string path, PlayHistorySummaryCache library)
        {
            _path = path;
            _library = library;
        }

        internal Best30Snapshot Read()
        {
            EnsureLoaded();
            return _board.Snapshot();
        }

        internal RankingSettlement Submit(CustomMusicScorePlayHistoryRecord play, RankingEligibility? exclusion,
            out CustomMusicScorePlayHistorySummary summary)
        {
            summary = null;
            try
            {
                // Runs are grouped by SameChart alone, so it must know this one's chart. A play's start teaches it
                // already; a run kept to save again may not have.
                if (!exclusion.HasValue && play.Ranked) SameChart.Learn(play.ScoreKey, play.ChartGroup);
                EnsureLoaded();
                if (exclusion.HasValue)
                    return _board.Evaluate(play, HistorySaveState.NotRecorded, exclusion);
                if (_ids.Contains(play.RecordId))
                {
                    var existing = _last?.PlayId == play.RecordId ? _last : Replay(play.RecordId);
                    _pending.Remove(play.RecordId);
                    return WithReached(existing);
                }

                // Load existing progress before the write; a failed append cannot award anything.
                _ = Achievements;
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                summary = _library.Append(_path, play);
                _bytes = new FileInfo(_path).Length;
                _ids.Add(play.RecordId);
                int index = _timeline.BinarySearch(play, Comparer<CustomMusicScorePlayHistoryRecord>.Create(CompareTime));
                _timeline.Insert(index < 0 ? ~index : index, play);
                _pending.Remove(play.RecordId);
                _last = _board.Evaluate(play, HistorySaveState.Saved);
                _playCoins += _last.CoinReward;
                AppendAchievement(AchievementEvent.FromPlay(play));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning("[Ranking] " + e.Message);
                _bytes = -1; // Re-read first: an interrupted write might already contain the whole record.
                if (exclusion.HasValue) return _board.Evaluate(play, HistorySaveState.NotRecorded, exclusion);
                _pending[play.RecordId] = play;
                return _board.Evaluate(play, HistorySaveState.SaveFailed);
            }
            var saved = WithReached(_last);
            Appended?.Invoke();
            return saved;
        }

        internal RankingSettlement Retry(string playId, out CustomMusicScorePlayHistorySummary summary) =>
            Retry(playId, out summary, out _);

        /// <param name="summaryKey">The key the written run's summary is kept under; null when nothing was written.</param>
        internal RankingSettlement Retry(string playId, out CustomMusicScorePlayHistorySummary summary, out string summaryKey)
        {
            summary = null;
            summaryKey = null;
            if (_pending.TryGetValue(playId, out var play))
            {
                var written = Submit(play, null, out summary);
                if (summary != null) summaryKey = CustomMusicScorePlayHistoryStorage.SummaryKeyOf(play.ScoreKey);
                return written;
            }
            EnsureLoaded();
            var receipt = _last?.PlayId == playId ? _last : _ids.Contains(playId) ? Replay(playId) : null;
            return receipt == null ? null : WithReached(receipt);
        }

        internal void Reload() => EnsureLoaded(true);

        /// <summary>
        /// Starts reading the history on a worker thread, for an app that will show it soon. The
        /// first read that needs it takes the result if the file is still the size it was then,
        /// and otherwise reads it again as usual. Nothing here is shared with the worker but the path.
        /// </summary>
        internal void Preload()
        {
            if (_bytes >= 0 || _preload != null) return;
            string path = _path;
            var sources = PreloadSources;
            // Read here, on the main thread: the worker groups the old runs by what the game knows now (SameChart).
            var aliases = KnownCharts;
            int revision = SameChart.Revision;
            _preload = Task.Run(() =>
            {
                Loaded loaded = Load(path, aliases, revision);
                if (sources == null) return loaded;
                // The achievement index is the other long part of a first read (history × every goal);
                // it is built here too, for the store to take when the 段位 and claim files are unchanged (X-D6).
                var (dan, claims, stamp) = sources();
                loaded.Achievements = AchievementIndex.Build(loaded.Timeline, dan, claims?.RetryEvents);
                loaded.SourcesStamp = stamp;
                return loaded;
            });
        }

        private void EnsureLoaded(bool force = false)
        {
            long bytes = File.Exists(_path) ? new FileInfo(_path).Length : 0;
            if (!force && _bytes == bytes)
            {
                if (_aliasRevision != SameChart.Revision) Regroup();
                return;
            }
            Loaded loaded = force ? null : TakePreload(bytes);
            loaded ??= Load(_path, KnownCharts, SameChart.Revision);
            _timeline = loaded.Timeline;
            InvalidateAchievements();
            if (loaded.Achievements != null && loaded.SourcesStamp != null && loaded.SourcesStamp == SourcesStamp?.Invoke())
                _achievements = loaded.Achievements;
            _board = loaded.Board;
            _played = loaded.Played;
            _boardAliases = loaded.Aliases;
            _aliasRevision = loaded.AliasRevision;
            _ids.Clear();
            _ids.UnionWith(loaded.Ids);
            _last = loaded.Last;
            _playCoins = loaded.PlayCoins;
            _bytes = bytes;
            if (_aliasRevision != SameChart.Revision) Regroup();
        }

        private IReadOnlyDictionary<string, string> _boardAliases;
        private Dictionary<string, string> _played;
        private int _aliasRevision = -1;

        /// <summary>
        /// What the game knows of the copies of one chart (SameChart), and, for a backup being previewed, what the backup
        /// says of the others: <see cref="SameChart"/> learns that only when the player confirms the import.
        /// </summary>
        private IReadOnlyDictionary<string, string> KnownCharts => SameChart.With(SameChart.Aliases, IncomingCharts);

        internal IReadOnlyDictionary<string, string> IncomingCharts { private get; set; }

        /// <summary>
        /// Builds Best 30 again from the runs in memory once SameChart changed. The best of each chart does not depend
        /// on the order the runs are taken in.
        /// </summary>
        private void Regroup()
        {
            var aliases = SameChart.With(KnownCharts, _played);
            _aliasRevision = SameChart.Revision;
            var board = new Best30Index(aliases);
            foreach (var record in _timeline)
                if (CanRank(record)) board.Evaluate(record, HistorySaveState.Saved);
            _board = board;
            _boardAliases = aliases;
        }

        /// <summary>The preloaded history when it read the file as it is now; null otherwise.</summary>
        private Loaded TakePreload(long bytes)
        {
            Task<Loaded> preload = _preload;
            _preload = null;
            if (preload == null) return null;
            try
            {
                Loaded loaded = preload.GetAwaiter().GetResult();
                return loaded.Bytes == bytes ? loaded : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static Loaded Load(string path, IReadOnlyDictionary<string, string> aliases, int aliasRevision)
        {
            // The size first: a play appended while this reads makes it look stale, never current.
            long bytes = File.Exists(path) ? new FileInfo(path).Length : 0;
            var records = new List<CustomMusicScorePlayHistoryRecord>();
            var charts = new PlayedCharts();
            foreach (var record in Records(path))
            {
                records.Add(record);
                charts.Add(record);
            }
            var played = charts.ToDictionary();
            aliases = SameChart.With(aliases, played);
            var loaded = new Loaded
            {
                Bytes = bytes, Board = new Best30Index(aliases), Played = played, Aliases = aliases, AliasRevision = aliasRevision
            };
            foreach (var record in records)
            {
                if (!string.IsNullOrWhiteSpace(record.RecordId) && !loaded.Ids.Add(record.RecordId)) continue;
                loaded.Timeline.Add(record);
                if (CanRank(record))
                {
                    loaded.Last = loaded.Board.Evaluate(record, HistorySaveState.Saved);
                    loaded.PlayCoins += loaded.Last.CoinReward;
                }
            }
            loaded.Timeline.Sort(CompareTime);
            return loaded;
        }

        private sealed class Loaded
        {
            internal Best30Index Board;
            internal Dictionary<string, string> Played;
            internal IReadOnlyDictionary<string, string> Aliases;
            internal int AliasRevision;
            internal readonly HashSet<string> Ids = new(StringComparer.Ordinal);
            internal readonly List<CustomMusicScorePlayHistoryRecord> Timeline = new();
            internal RankingSettlement Last;
            internal long PlayCoins;
            internal long Bytes;
            internal AchievementIndex Achievements;
            internal string SourcesStamp;
        }

        // An explicit retry of an older committed play returns its original before/after standings.
        private RankingSettlement Replay(string playId)
        {
            var board = new Best30Index(_boardAliases);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var record in Records(_path))
            {
                if (!ids.Add(record.RecordId)) continue;
                if (!CanRank(record) && record.RecordId != playId) continue;
                var receipt = board.Evaluate(record, HistorySaveState.Saved);
                if (record.RecordId == playId) return receipt;
            }
            return null;
        }

        private static IEnumerable<CustomMusicScorePlayHistoryRecord> Records(string path)
        {
            if (!File.Exists(path)) yield break;
            int lineNumber = 0;
            // Shared for writing: a read (the worker's read-ahead above all) must never make a play's save
            // fail with a sharing violation. A line appended meanwhile is at worst cut off, which is skipped,
            // and the size taken before the read already marks such a read stale.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                CustomMusicScorePlayHistoryRecord record;
                try { record = JsonConvert.DeserializeObject<CustomMusicScorePlayHistoryRecord>(line); }
                catch (JsonException) { continue; } // A truncated final line cannot invalidate earlier plays.
                if (record == null) continue;
                record.SourceLine = lineNumber;
                yield return record;
            }
        }

        private static bool CanRank(CustomMusicScorePlayHistoryRecord record) =>
            record.SchemaVersion == 3 && !string.IsNullOrWhiteSpace(record.RecordId);

        private static int CompareTime(CustomMusicScorePlayHistoryRecord a, CustomMusicScorePlayHistoryRecord b)
        {
            int order = b.PlayedAtTicks.CompareTo(a.PlayedAtTicks);
            return order != 0 ? order : string.CompareOrdinal(a.RecordId, b.RecordId);
        }
    }
}
