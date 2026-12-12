using OpenSekai.Shared.Storage;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using OpenSekai.Infrastructure.Packages;
using UnityEngine;

namespace OpenSekai.App.Library
{
	/// <summary>
	/// The play-history summaries (best run, last played, play count), kept in memory and saved next
	/// to the history as one snapshot. Every read is served from it: a launch reads the snapshot, and
	/// the full history is only folded again when there is no usable snapshot or on
	/// <see cref="Reload"/> (the refresh button). Each appended run is folded into its own summary
	/// and the snapshot is saved right after. Summaries are kept and saved per score key; the copies
	/// of one chart on two servers (SameChart) are grouped for the reader, so they can be grouped
	/// differently once the game learns more, or is corrected.
	/// </summary>
	internal sealed class PlayHistorySummaryCache
	{
		// 4: failed and abandoned runs count as plays (X-D1). 5: kept per score key, with the charts played.
		private const int SNAPSHOT_VERSION = 5;

		private Dictionary<string, CustomMusicScorePlayHistorySummary> _byScore;
		private Dictionary<string, string> _charts;
		private readonly Dictionary<string, CustomMusicScorePlayHistorySummary> _grouped = new(StringComparer.Ordinal);
		private readonly IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> _view;
		private int _groupedRevision = -1;
		private bool _chartsLearned;
		private string _path;
		private long _historyBytes;

		internal PlayHistorySummaryCache()
		{
			_view = new ReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary>(_grouped);
		}

		/// <summary>Where the snapshot for a history file lives: PlayHistory.jsonl → PlayHistory.summary.json.</summary>
		internal static string SnapshotPathOf(string historyPath)
		{
			return Path.ChangeExtension(historyPath, ".summary.json");
		}

		internal IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> Load(string historyPath)
		{
			if (_byScore == null || !IsSameFile(historyPath))
			{
				long bytes = HistoryBytes(historyPath);
				if (ReadSnapshot(historyPath, bytes) is { } saved) Take(historyPath, bytes, saved.Summaries, saved.Charts);
				else Prepare(historyPath);
			}

			Group();
			return _view;
		}

		/// <summary>Folds the whole history file again and replaces the snapshot: the refresh button's resync.</summary>
		internal IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> Reload(string historyPath)
		{
			Prepare(historyPath);
			Group();
			return _view;
		}

		/// <summary>
		/// Folds the whole history file without grouping it, so it may run on a worker thread: a backup being previewed,
		/// whose charts the game only learns when this cache is first read, after the import.
		/// </summary>
		/// <param name="incomingCharts">What the backup says of the charts; kept in the snapshot, so it comes in with the plays.</param>
		internal void Prepare(string historyPath, IReadOnlyDictionary<string, string> incomingCharts = null)
		{
			long bytes = HistoryBytes(historyPath);
			var played = new PlayedCharts();
			var summaries = File.Exists(historyPath)
				? CustomMusicScorePlayHistoryStorage.Summarize(File.ReadLines(historyPath), played)
				: new Dictionary<string, CustomMusicScorePlayHistorySummary>(StringComparer.Ordinal);
			Dictionary<string, string> charts = played.ToDictionary();
			if (incomingCharts != null)
				foreach (KeyValuePair<string, string> pair in incomingCharts) charts[pair.Key] = pair.Value;
			Take(historyPath, bytes, summaries, charts);
			WriteSnapshot();
		}

		private void Take(string path, long bytes, Dictionary<string, CustomMusicScorePlayHistorySummary> summaries, Dictionary<string, string> charts)
		{
			_path = path;
			_historyBytes = bytes;
			_byScore = summaries;
			_charts = charts;
			_chartsLearned = false;
			_groupedRevision = -1;
		}

		/// <summary>
		/// Puts the copies of one chart together, again whenever SameChart changed. The charts this history was played as
		/// are taught to SameChart first, so that a package is looked up by the same keys (<see cref="CustomMusicScorePlayHistoryStorage.SummaryKeyOf"/>).
		/// </summary>
		private void Group()
		{
			if (!_chartsLearned)
			{
				_chartsLearned = true;
				SameChart.Learn(_charts);
			}

			IReadOnlyDictionary<string, string> aliases = SameChart.Aliases;
			if (_groupedRevision == SameChart.Revision) return;
			_groupedRevision = SameChart.Revision;
			_grouped.Clear();
			foreach (KeyValuePair<string, CustomMusicScorePlayHistorySummary> pair in _byScore)
			{
				string key = SameChart.Resolve(aliases, pair.Key);
				_grouped[key] = _grouped.TryGetValue(key, out var other)
					? CustomMusicScorePlayHistoryStorage.Merge(other, pair.Value) : pair.Value;
			}
		}

		/// <summary>
		/// Appends one run to the history, folds it into its package's summary and saves the snapshot.
		/// Returns that package's summary after the fold.
		/// </summary>
		internal CustomMusicScorePlayHistorySummary Append(string historyPath, CustomMusicScorePlayHistoryRecord record)
		{
			Load(historyPath);
			if (_historyBytes != HistoryBytes(historyPath)) Reload(historyPath);
			using (var stream = new FileStream(historyPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read))
			{
				// An interrupted append can leave an incomplete JSON object without a final newline.
				// Keep the next completed record on a line the history reader can recover independently.
				bool needsSeparator = false;
				if (stream.Length > 0)
				{
					stream.Seek(-1, SeekOrigin.End);
					needsSeparator = stream.ReadByte() != '\n';
				}
				using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, leaveOpen: true))
				{
					if (needsSeparator) writer.WriteLine();
					writer.WriteLine(JsonConvert.SerializeObject(record));
				}
				_historyBytes = stream.Length;
			}
			CustomMusicScorePlayHistoryStorage.Fold(_byScore, record);
			// What SameChart knows rather than the name this run recorded, which may be older or corrected since: the
			// snapshot teaches it again if the table is lost.
			if (!string.IsNullOrEmpty(record.ScoreKey) && SameChart.Aliases.TryGetValue(record.ScoreKey, out string chart))
				_charts[record.ScoreKey] = chart;
			WriteSnapshot();
			return CustomMusicScorePlayHistoryStorage.Fold(_grouped, record, CustomMusicScorePlayHistoryStorage.SummaryKeyOf(record.ScoreKey));
		}

		private bool IsSameFile(string path)
		{
			return string.Equals(_path, path, StringComparison.OrdinalIgnoreCase);
		}

		private static long HistoryBytes(string path) => File.Exists(path) ? new FileInfo(path).Length : 0L;

		private static (Dictionary<string, CustomMusicScorePlayHistorySummary> Summaries, Dictionary<string, string> Charts)? ReadSnapshot(
			string historyPath, long historyBytes)
		{
			string path = SnapshotPathOf(historyPath);
			if (!File.Exists(path))
			{
				return null;
			}

			try
			{
				Snapshot snapshot = JsonConvert.DeserializeObject<Snapshot>(File.ReadAllText(path));
				if (snapshot?.summaries == null || snapshot.charts == null || snapshot.version != SNAPSHOT_VERSION || snapshot.historyBytes != historyBytes)
				{
					return null;
				}

				var summaries = new Dictionary<string, CustomMusicScorePlayHistorySummary>(StringComparer.Ordinal);
				foreach (KeyValuePair<string, Entry> pair in snapshot.summaries)
				{
					// A package played only to a fail or an exit has plays but no best.
					if (string.IsNullOrEmpty(pair.Key) || pair.Value == null || pair.Value.best == null && pair.Value.playCount <= 0)
					{
						continue;
					}

					summaries[pair.Key] = new CustomMusicScorePlayHistorySummary(
						pair.Value.best, pair.Value.lastPlayedAtUtc ?? string.Empty, pair.Value.playCount);
				}
				return (summaries, snapshot.charts);
			}
			catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
				|| exception is JsonException)
			{
				// An unreadable snapshot only costs one fold of the history.
				Debug.LogWarning("[Library] Could not read the play history summary: " + exception.Message);
				return null;
			}
		}

		private void WriteSnapshot()
		{
			var snapshot = new Snapshot { version = SNAPSHOT_VERSION, historyBytes = _historyBytes, charts = _charts };
			foreach (KeyValuePair<string, CustomMusicScorePlayHistorySummary> pair in _byScore)
			{
				snapshot.summaries[pair.Key] = new Entry
				{
					best = pair.Value.Best,
					lastPlayedAtUtc = pair.Value.LastPlayedAtUtc,
					playCount = pair.Value.PlayCount
				};
			}

			try
			{
				AtomicFile.WriteAllText(SnapshotPathOf(_path), JsonConvert.SerializeObject(snapshot));
			}
			catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
			{
				// The history itself is already written; a rebuild recovers the snapshot.
				Debug.LogWarning("[Library] Could not save the play history summary: " + exception.Message);
			}
		}

		private sealed class Snapshot
		{
			public int version;
			public long historyBytes;
			public Dictionary<string, Entry> summaries = new Dictionary<string, Entry>(StringComparer.Ordinal);
			public Dictionary<string, string> charts;
		}

		private sealed class Entry
		{
			public CustomMusicScorePlayHistoryRecord best;
			public string lastPlayedAtUtc;
			public int playCount;
		}
	}
}
