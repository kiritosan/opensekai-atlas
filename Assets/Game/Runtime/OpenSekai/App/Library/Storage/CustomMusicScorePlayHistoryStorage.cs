using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using OpenSekai.Shared.Playback;
using Sekai.Core.Live;
using UnityEngine;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Packages;
using CriWare;
using Sekai;

namespace OpenSekai.App.Library
{
	public static class CustomMusicScorePlayHistoryStorage
	{
		private static PlayHistorySummaryCache Cache => PlayerProfileStore.Local.Summaries;

		/// <summary>
		/// Raised after a run was appended, with the key its summary is kept under (<see cref="SummaryKeyOf(string)"/>) and that summary, so
		/// an open library page can redraw just that package instead of reloading the history.
		/// </summary>
		public static event Action<string, CustomMusicScorePlayHistorySummary> Recorded;

		private static RankingHistory _ranking;
		internal static RankingHistory Ranking
		{
			get => _ranking ?? PlayerProfileStore.Local.History;
			// Restoring the slot must not create the local store (and read this machine's profile) just to compare.
			set => _ranking = PlayerProfileStore.IsLocalHistory(value) ? null : value;
		}

		/// <summary>The history set in place of the local store's, or null: what tests save and restore.</summary>
		internal static RankingHistory RankingOverride
		{
			get => _ranking;
			set => _ranking = value;
		}

		public static Best30Snapshot ReadBest30() => Ranking.Read();

		public static RankingSettlement RetrySave(string playId)
		{
			var receipt = Ranking.Retry(playId, out var summary, out string summaryKey);
			if (summary != null) Recorded?.Invoke(summaryKey, summary);
			return WithDisplayRanking(receipt);
		}

		/// <summary>Entry point for a result page, including a load error before the live scene started.</summary>
		public static RankingSettlement ForDisplay(PlayResult result)
		{
			if (result.Settlement != null) return WithDisplayRanking(result.Settlement);
			RankingEligibility eligibility;
			if (result.Kind == PlayResultKind.LoadError) eligibility = RankingEligibility.LoadError;
			// A dynamic-stage run is recorded like any other; this is one whose recording failed (docs/plans/next-sekai-stage-engine.md, 4.4).
			else if (result.IsNextSekaiEngine) eligibility = result.IsAuto ? RankingEligibility.Auto : RankingEligibility.NextSekaiEngine;
			else throw new InvalidOperationException("This result was produced without a history recorder.");
			var standing = new RankingStanding(ReadBest30().Total, null, null);
			return WithDisplayRanking(new RankingSettlement(string.Empty, string.Empty, eligibility,
				HistorySaveState.NotRecorded, ClearAward.None, 0, standing, standing));
		}

		private static RankingSettlement WithDisplayRanking(RankingSettlement receipt)
		{
			if (receipt == null || _ranking != null || !(PlayerProfileStore.Local.DebugRankingScore is long total)) return receipt;
			RankingStanding Display(RankingStanding value) => new RankingStanding(total, value.ChartBest, value.ChartPosition);
			return new RankingSettlement(receipt.PlayId, receipt.ScoreKey, receipt.Eligibility, receipt.SaveState, receipt.Award,
				receipt.BasePoints, Display(receipt.Before), Display(receipt.After), receipt.ReachedAchievementIds, receipt.CoinReward);
		}

		internal static RankingSettlement Finish(FreeLiveBootData boot, LiveScore score, PlayResultKind kind,
			long musicTimeMs, long musicLengthMs, string sessionId, string chartHash, int rulesVersion)
		{
			var manifest = string.IsNullOrEmpty(boot.CustomMusicScorePath) ? null
				: CustomMusicScoreStorage.LoadEntry(boot.CustomMusicScorePath)?.Manifest;
			var record = CreateRecord(boot, manifest, score, kind, musicTimeMs, musicLengthMs, sessionId, chartHash, rulesVersion);
			RankingEligibility? exclusion = null;
			if (!boot.IsCustomMusicScore || boot.MusicData?.IsTestPlay == true) exclusion = RankingEligibility.TestPlay;
			else if (boot.IsAuto) exclusion = RankingEligibility.Auto;
			// Like an autoplay, a practice is never written to the history: no best, play count or Ranking Score.
			else if (boot.Practice != null) exclusion = RankingEligibility.Practice;
			var receipt = Ranking.Submit(record, exclusion, out var summary);
			if (summary != null) Recorded?.Invoke(SummaryKeyOf(record), summary);
			return receipt;
		}

		/// <summary>
		/// The key a run's summary is kept under: the chart key it shares with its copies on other servers when it has
		/// one (<see cref="SameChart"/>), else its score key. Best 30 groups runs by the same key.
		/// </summary>
		internal static string SummaryKeyOf(CustomMusicScorePlayHistoryRecord record, IReadOnlyDictionary<string, string> aliases = null) =>
			record == null ? null : SameChart.Resolve(aliases ?? SameChart.Loaded, record.ScoreKey, record.ChartGroup);

		/// <summary>The key a package's summary is found under; see <see cref="SummaryKeyOf(CustomMusicScorePlayHistoryRecord, IReadOnlyDictionary{string, string})"/>.</summary>
		internal static string SummaryKeyOf(string scoreKey) => SameChart.Resolve(SameChart.Loaded, scoreKey);

		/// <summary>
		/// One summary per score key (the content hash of the package's score file; records
		/// without one are ignored): the best run, the latest play time and the play count. Served
		/// from the cache, which a launch fills from the saved summary snapshot; new runs are folded in
		/// as they are appended. Queries expose a read-only view of the cached summaries.
		/// </summary>
		public static IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> LoadSummaries()
		{
			string path = null;
			try
			{
				path = CustomMusicScoreStorage.PlayHistoryPath;
				return Cache.Load(path);
			}
			catch (Exception exception)
			{
				// The path is resolved once: evaluating it again here could throw out of the fallback (R-C-g9).
				Debug.LogWarningFormat("Failed to summarize custom music score play history. path:{0} error:{1}", path, exception.Message);
				return new System.Collections.ObjectModel.ReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary>(
					new Dictionary<string, CustomMusicScorePlayHistorySummary>(StringComparer.Ordinal));
			}
		}

		/// <summary>Folds the whole history file again and saves a fresh snapshot: the refresh button's resync.</summary>
		public static IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> ReloadSummaries()
		{
			string path = null;
			try
			{
				path = CustomMusicScoreStorage.PlayHistoryPath;
				return Cache.Reload(path);
			}
			catch (Exception exception)
			{
				Debug.LogWarningFormat("Failed to reload custom music score play history. path:{0} error:{1}", path, exception.Message);
				return LoadSummaries();
			}
		}

		internal static Dictionary<string, CustomMusicScorePlayHistorySummary> Summarize(IEnumerable<string> lines)
		{
			var records = new List<CustomMusicScorePlayHistoryRecord>();
			foreach (string line in lines)
			{
				if (string.IsNullOrWhiteSpace(line))
				{
					continue;
				}

				try
				{
					var record = JsonConvert.DeserializeObject<CustomMusicScorePlayHistoryRecord>(line);
					if (record != null) records.Add(record);
				}
				catch (JsonException)
				{
					// One damaged line (a write cut short) must not hide every other record.
				}
			}

			var summaries = new Dictionary<string, CustomMusicScorePlayHistorySummary>(StringComparer.Ordinal);
			IReadOnlyDictionary<string, string> aliases = AliasesWith(SameChart.Loaded, records);
			foreach (var record in records) Fold(summaries, record, aliases);
			return summaries;
		}

		/// <summary>
		/// <paramref name="known"/>, plus what the history's own Ranked runs say: a run that recorded its chart key tells
		/// which chart its score key is, for the runs of that copy recorded before chart keys (or on another device).
		/// </summary>
		internal static IReadOnlyDictionary<string, string> AliasesWith(
			IReadOnlyDictionary<string, string> known, IEnumerable<CustomMusicScorePlayHistoryRecord> records)
		{
			Dictionary<string, string> more = null;
			foreach (var record in records)
			{
				if (record == null || !record.Ranked || string.IsNullOrEmpty(record.ChartGroup) || string.IsNullOrEmpty(record.ScoreKey)
					|| known.ContainsKey(record.ScoreKey) || more?.ContainsKey(record.ScoreKey) == true) continue;
				if (more == null)
				{
					more = new Dictionary<string, string>(known.Count + 1, StringComparer.Ordinal);
					foreach (var pair in known) more[pair.Key] = pair.Value;
				}
				more[record.ScoreKey] = record.ChartGroup;
			}
			return more ?? known;
		}

		/// <summary>
		/// Moves the summaries kept under a score key that now has a chart key into that chart's summary. Merging two
		/// summaries gives the one their runs together would fold to, so this agrees with folding the history again.
		/// </summary>
		internal static void Regroup(Dictionary<string, CustomMusicScorePlayHistorySummary> summaries, IReadOnlyDictionary<string, string> aliases)
		{
			if (aliases == null || aliases.Count == 0) return;
			List<string> moved = null;
			foreach (string key in summaries.Keys)
				if (aliases.TryGetValue(key, out string chart) && chart != key) (moved ??= new List<string>()).Add(key);
			if (moved == null) return;
			foreach (string key in moved)
			{
				var summary = summaries[key];
				summaries.Remove(key);
				string chart = aliases[key];
				summaries[chart] = summaries.TryGetValue(chart, out var other) ? Merge(other, summary) : summary;
			}
		}

		internal static CustomMusicScorePlayHistorySummary Merge(CustomMusicScorePlayHistorySummary a, CustomMusicScorePlayHistorySummary b)
		{
			var best = a.Best == null ? b.Best : b.Best == null ? a.Best : IsBetterResult(b.Best, a.Best) ? b.Best : a.Best;
			string last = CustomMusicScorePlayHistoryRecord.UtcTicks(b.LastPlayedAtUtc) > CustomMusicScorePlayHistoryRecord.UtcTicks(a.LastPlayedAtUtc)
				? b.LastPlayedAtUtc : a.LastPlayedAtUtc;
			return new CustomMusicScorePlayHistorySummary(best, last ?? string.Empty, a.PlayCount + b.PlayCount);
		}

		/// <summary>
		/// Adds one run to its package's summary: the last-played time moves forward and the play count
		/// goes up for every run, and a completed run becomes the best when it beats the current best
		/// (a failed or abandoned one never does, so Best may stay null). Null when the record has no
		/// score key. The summary is kept under <see cref="SummaryKeyOf(CustomMusicScorePlayHistoryRecord, IReadOnlyDictionary{string, string})"/>.
		/// </summary>
		internal static CustomMusicScorePlayHistorySummary Fold(Dictionary<string, CustomMusicScorePlayHistorySummary> summaries,
			CustomMusicScorePlayHistoryRecord record, IReadOnlyDictionary<string, string> aliases = null)
		{
			if (record == null || string.IsNullOrEmpty(record.ScoreKey))
			{
				return null;
			}

			// Failed and abandoned runs used to be dropped whole, so 次游玩 and 上次游玩 skipped them (X-D1).
			bool completed = !record.EndReason.HasValue || record.EndReason == PlayResultKind.Completed;
			string key = SummaryKeyOf(record, aliases);
			summaries.TryGetValue(key, out var previous);
			var best = previous?.Best;
			string lastPlayed = previous?.LastPlayedAtUtc ?? string.Empty;
			var summary = new CustomMusicScorePlayHistorySummary(
				completed && (best == null || IsBetterResult(record, best)) ? record : best,
				record.PlayedAtTicks > CustomMusicScorePlayHistoryRecord.UtcTicks(lastPlayed) ? record.PlayedAtUtc : lastPlayed,
				(previous?.PlayCount ?? 0) + 1);
			summaries[key] = summary;

			return summary;
		}

		private static bool IsBetterResult(CustomMusicScorePlayHistoryRecord current, CustomMusicScorePlayHistoryRecord best)
		{
			int comparison = current.TotalScore.CompareTo(best.TotalScore);
			if (comparison != 0)
			{
				return comparison > 0;
			}

			comparison = current.MaxCombo.CompareTo(best.MaxCombo);
			if (comparison != 0)
			{
				return comparison > 0;
			}

			comparison = current.PerfectCount.CompareTo(best.PerfectCount);
			if (comparison != 0)
			{
				return comparison > 0;
			}

			comparison = current.MissCount.CompareTo(best.MissCount);
			if (comparison != 0)
			{
				return comparison < 0;
			}

			comparison = current.BadCount.CompareTo(best.BadCount);
			if (comparison != 0)
			{
				return comparison < 0;
			}

			comparison = current.GoodCount.CompareTo(best.GoodCount);
			if (comparison != 0)
			{
				return comparison < 0;
			}

			return current.PlayedAtTicks > best.PlayedAtTicks;
		}

		internal static string GameDayOf(DateTimeOffset localTime) =>
			localTime.DateTime.AddHours(-4).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

		private static CustomMusicScorePlayHistoryRecord CreateRecord(FreeLiveBootData bootData, CustomMusicScoreManifest manifest, LiveScore score,
			PlayResultKind kind, long musicTimeMs, long musicLengthMs, string sessionId, string chartHash, int rulesVersion)
		{
			var finished = DateTimeOffset.Now;
			var award = RankingRules.Award(kind, bootData.IsAuto, score);
			bool isAllPerfect = award == ClearAward.AllPerfect;
			bool isFullCombo = isAllPerfect || award == ClearAward.FullCombo;
			string clearType = isAllPerfect ? "all_perfect" : isFullCombo ? "full_combo"
				: kind == PlayResultKind.Completed ? "clear" : kind == PlayResultKind.Retired ? "retired" : "life_zero";

			return new CustomMusicScorePlayHistoryRecord
			{
				SchemaVersion = 3,
				EndReason = kind,
				MaximumScore = RankingRules.MAXIMUM_SCORE,
				FormulaVersion = RankingRules.FORMULA_VERSION,
				SessionId = sessionId ?? string.Empty,
				ChartHash = chartHash ?? string.Empty,
				RulesVersion = rulesVersion,
				RecordId = sessionId,
				PlayedAtUtc = finished.UtcDateTime.ToString("O"),
				GameDay = GameDayOf(finished),
				RetrySourceId = bootData.RetrySourceId,
				RetrySource = bootData.RetrySource,
				FlickJudgments = score.flickJudgments,
				PerfectFlicks = score.perfectFlicks,
				HoldChains = score.holdChains,
				HoldPoints = score.holdPoints,
				PerfectHoldPoints = score.perfectHoldPoints,
				AppVersion = Application.version,
				LivePlayMode = bootData.LivePlayMode.ToString(),
				ScoreKey = bootData.CustomMusicScoreKey,
				Ranked = bootData.CustomMusicScoreRanked,
				ChartGroup = bootData.CustomMusicScoreRanked ? bootData.CustomMusicScoreGroup : null,
				CustomMusicScoreId = bootData.CustomMusicScoreId,
				CustomMusicScorePath = bootData.CustomMusicScorePath ?? string.Empty,
				Title = bootData.MusicData?.Music?.title ?? manifest?.title ?? string.Empty,
				ScoreTitle = bootData.CustomMusicScoreTitle ?? manifest?.scoreTitle ?? string.Empty,
				AuthorName = bootData.CustomMusicScoreAuthorName ?? manifest?.userName ?? string.Empty,
				Difficulty = bootData.MusicData?.DifficultyString ?? manifest?.musicDifficultyType ?? string.Empty,
				PlayLevel = bootData.MusicData?.PlayLevel ?? manifest?.playLevel ?? 0,
				ScoreFileName = manifest?.scoreFileName ?? string.Empty,
				AudioFileName = manifest?.audioFileName ?? string.Empty,
				JacketFileName = manifest?.jacketFileName ?? string.Empty,
				MusicTimeMs = musicTimeMs,
				MusicLengthMs = musicLengthMs,
				TotalScore = score.totalScore,
				TechnicalScore = score.technicalScore,
				Rank = score.rank.ToString(),
				Life = score.life,
				ClearType = clearType,
				IsFullCombo = isFullCombo,
				IsAllPerfect = isAllPerfect,
				MaxCombo = score.maxCombo,
				TotalComboCount = score.totalComboCount,
				PerfectCount = score.perfectCount,
				GreatCount = score.greatCount,
				GoodCount = score.goodCount,
				BadCount = score.badCount,
				MissCount = score.missCount,
				FastCount = score.fastCount,
				LateCount = score.lateCount,
				FlickMissCount = score.flickCount,
				AutoCount = score.autoCount,
				NoteSpeed = bootData.LiveSettingData?.NoteSpeed ?? 0f,
				TimingAdjust = bootData.LiveSettingData?.TimingAdjustData ?? 0f,
				NoteSkinIndex = bootData.LiveSettingData?.NoteSkinIndex ?? 0
			};
		}
	}

	/// <summary>What the play history says about one package: its best run and how recently it was played.</summary>
	public sealed class CustomMusicScorePlayHistorySummary
	{
		internal CustomMusicScorePlayHistorySummary(CustomMusicScorePlayHistoryRecord best, string lastPlayed, int plays)
		{
			Best = best;
			LastPlayedAtUtc = lastPlayed;
			PlayCount = plays;
		}

		public CustomMusicScorePlayHistoryRecord Best { get; }

		/// <summary>ISO 8601 UTC time of the latest run; empty when no record carries a time.</summary>
		public string LastPlayedAtUtc { get; }

		public int PlayCount { get; }
	}

	public sealed class CustomMusicScorePlayHistoryRecord
	{
		// Locates a legacy run without an ID, even if another line has identical contents.
		internal int SourceLine { get; set; }

		[JsonProperty("schemaVersion")]
		public int SchemaVersion { get; init; }

		[JsonProperty("recordId")]
		public string RecordId { get; init; }

		/// <summary>Hash of the source chart file content; empty for records written before it existed.</summary>
		[JsonProperty("chartHash")]
		public string ChartHash { get; init; }

		/// <summary>Judgement/scoring rules that produced this record; 0 means legacy unknown.</summary>
		[JsonProperty("rulesVersion")]
		public int RulesVersion { get; init; }

		/// <summary>Live session that produced this record; empty for legacy records.</summary>
		[JsonProperty("sessionId")]
		public string SessionId { get; init; }

		/// <summary>
		/// Content hash of the package's score file when the run was played; the key
		/// the library groups runs under. Empty for records written before it existed (not shown).
		/// </summary>
		[JsonProperty("scoreKey")]
		public string ScoreKey { get; init; }

		[JsonProperty("ranked")]
		public bool Ranked { get; init; }

		/// <summary>
		/// The key the chart shares with its copies on other servers (Sbuga and sekai.best's Project SEKAI charts), set on
		/// Ranked plays since it existed; Best 30 and the stored scores count those copies as one chart. Absent otherwise.
		/// </summary>
		[JsonProperty("chartGroup", NullValueHandling = NullValueHandling.Ignore)]
		public string ChartGroup { get; init; }

		[JsonProperty("playedAtUtc")]
		public string PlayedAtUtc
		{
			get => _playedAtUtc;
			init
			{
				_playedAtUtc = value;
				PlayedAtTicks = UtcTicks(value);
			}
		}

		private readonly string _playedAtUtc;
		internal long PlayedAtTicks { get; private init; } = long.MinValue;

		// Old rows may have no usable timestamp. They sort below every dated run.
		internal static long UtcTicks(string value) =>
			DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
				System.Globalization.DateTimeStyles.AssumeUniversal, out var when)
				? when.UtcDateTime.Ticks : long.MinValue;

		[JsonProperty("gameDay")]
		public string GameDay { get; init; }
		[JsonProperty("retrySourceId")]
		public string RetrySourceId { get; init; }
		[JsonProperty("retrySource")]
		public string RetrySource { get; init; }
		[JsonProperty("flickJudgments")]
		public int? FlickJudgments { get; init; }
		[JsonProperty("perfectFlicks")]
		public int? PerfectFlicks { get; init; }
		[JsonProperty("holdChains")]
		public int? HoldChains { get; init; }
		[JsonProperty("holdPoints")]
		public int? HoldPoints { get; init; }
		[JsonProperty("perfectHoldPoints")]
		public int? PerfectHoldPoints { get; init; }

		[JsonProperty("appVersion")]
		public string AppVersion { get; init; }

		[JsonProperty("livePlayMode")]
		public string LivePlayMode { get; init; }

		[JsonProperty("customMusicScoreId")]
		public string CustomMusicScoreId { get; init; }

		[JsonProperty("customMusicScorePath")]
		public string CustomMusicScorePath { get; init; }

		[JsonProperty("title")]
		public string Title { get; init; }

		[JsonProperty("scoreTitle")]
		public string ScoreTitle { get; init; }

		[JsonProperty("authorName")]
		public string AuthorName { get; init; }

		[JsonProperty("difficulty")]
		public string Difficulty { get; init; }

		[JsonProperty("playLevel")]
		public int PlayLevel { get; init; }

		[JsonProperty("scoreFileName")]
		public string ScoreFileName { get; init; }

		[JsonProperty("audioFileName")]
		public string AudioFileName { get; init; }

		[JsonProperty("jacketFileName")]
		public string JacketFileName { get; init; }

		[JsonProperty("musicTimeMs")]
		public long MusicTimeMs { get; init; }

		[JsonProperty("musicLengthMs")]
		public long MusicLengthMs { get; init; }

		[JsonProperty("totalScore")]
		public int TotalScore { get; init; }

		[JsonProperty("technicalScore")]
		public int TechnicalScore { get; init; }

		[JsonProperty("rank")]
		public string Rank { get; init; }

		[JsonProperty("life")]
		public int Life { get; init; }

		[JsonProperty("clearType")]
		public string ClearType { get; init; }

		[JsonProperty("isFullCombo")]
		public bool IsFullCombo { get; init; }

		[JsonProperty("isAllPerfect")]
		public bool IsAllPerfect { get; init; }

		[JsonProperty("maxCombo")]
		public int MaxCombo { get; init; }

		[JsonProperty("totalComboCount")]
		public int TotalComboCount { get; init; }

		[JsonProperty("endReason")]
		public PlayResultKind? EndReason { get; init; }

		[JsonProperty("maximumScore")]
		public int MaximumScore { get; init; }

		[JsonProperty("formulaVersion")]
		public int FormulaVersion { get; init; }

		internal ClearAward Award()
		{
			if (EndReason != PlayResultKind.Completed || AutoCount != 0) return ClearAward.None;
			if (IsAllPerfect) return ClearAward.AllPerfect;
			return IsFullCombo ? ClearAward.FullCombo : ClearAward.Clear;
		}

		[JsonProperty("perfectCount")]
		public int PerfectCount { get; init; }

		[JsonProperty("greatCount")]
		public int GreatCount { get; init; }

		[JsonProperty("goodCount")]
		public int GoodCount { get; init; }

		[JsonProperty("badCount")]
		public int BadCount { get; init; }

		[JsonProperty("missCount")]
		public int MissCount { get; init; }

		[JsonProperty("fastCount")]
		public int FastCount { get; init; }

		[JsonProperty("lateCount")]
		public int LateCount { get; init; }

		[JsonProperty("flickMissCount")]
		public int FlickMissCount { get; init; }

		[JsonProperty("autoCount")]
		public int AutoCount { get; init; }

		[JsonProperty("noteSpeed")]
		public float NoteSpeed { get; init; }

		[JsonProperty("timingAdjust")]
		public float TimingAdjust { get; init; }

		[JsonProperty("noteSkinIndex")]
		public int NoteSkinIndex { get; init; }
	}
}
