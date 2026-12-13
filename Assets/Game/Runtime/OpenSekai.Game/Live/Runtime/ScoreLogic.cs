using System;
using OpenSekai.Shared.Settings;
using Sekai.Live;
using OpenSekai.Shared.Scoring;
using Sekai;
using System.Collections.Generic;

namespace Sekai.Core.Live
{
	public class ScoreLogic
	{
		private const int DEFAULT_TOTAL_SCORE = ScoreGauge.MAXIMUM_SCORE;
		private const int DAMAGE_REFERENCE_NOTE_COUNT = 1000;
		private const int MAX_STANDARD_NOTE_DAMAGE = 500;

		private readonly LiveBundleBuildData _liveBundleBuildData;
		private ScoreGauge _gauge = ScoreGauge.Standard;

		/// <summary>
		/// 已经分配过分数的音符数（不含装饰音符）。用于把 1,000,000 均匀摊到每个音符上：
		/// 第 i 个音符拿 round(1e6*(i+1)/n) - round(1e6*i/n)，n 个音符全 Perfect 时总分正好 =
		/// 1,000,000。直接按 1e6/n 取整会让每音符少一点，n=2019 的谱面满分只有 999,405。
		/// </summary>
		private int _scoredNoteCount;
		internal int RemainingNoteCount { get; private set; }
		internal bool UseSubtractiveScore { get; private set; }

		internal LiveScore HudScore
		{
			get
			{
				if (!UseSubtractiveScore) return _score;
				// A timed-out hold head consumes a judgement but no additive score slot.
				// Price the remaining Perfects starting at the next actual score slot.
				// A chart with no judged notes scores 0 in PlayResult; the HUD agrees instead of showing a full score (X-A5).
				var hud = _score;
				hud.totalScore += _score.totalComboCount > 0
					? CumulativeBaseScore(_scoredNoteCount + RemainingNoteCount) - CumulativeBaseScore(_scoredNoteCount)
					: 0;
				hud.rank = _gauge.RankOf(hud.totalScore);
				return hud;
			}
		}

		/// <summary>Live snapshot of the running session. Read-only from outside: only the board may write it.</summary>
		public LiveScore Score => _score;

		private LiveScore _score;
		private readonly HitTimingLog _timings = new();
		private MistakeSample[] _mistakes;
		private int _mistakeCount;
		private bool _mistakeOverflow;
		private readonly HashSet<NoteBase> _flicks = new();
		private readonly HashSet<NoteBase> _holdPoints = new();

		private void CountChartJudgments(MusicScore chart)
		{
			_flicks.Clear();
			_holdPoints.Clear();
			if (chart?.NoteArray == null) return;
			foreach (var root in chart.NoteArray)
			{
				if (root?.NoteList == null) continue;
				foreach (var part in root.NoteList)
					if (part is FlickNote or FrictionFlickNote && part.HasJudgment) _flicks.Add(part);
				if (chart.ScoringHoldChains != null || root is not LongNote bar || bar is GuideNote || bar.IsDecoration || bar.LinkedPointTail == null) continue;
				bool hasPoints = false;
				foreach (var point in bar.JudgedPoints)
				{
					if (!point.HasJudgment || point is not HoldPointNote) continue;
					_holdPoints.Add(point);
					hasPoints = true;
				}
				if (hasPoints) _score.holdChains++;
			}
			if (chart.ScoringHoldChains != null)
			{
				_score.holdChains = chart.ScoringHoldChains.Length;
				foreach (var chain in chart.ScoringHoldChains) _holdPoints.UnionWith(chain);
			}
			_score.flickJudgments = _flicks.Count;
			_score.holdPoints = _holdPoints.Count;
		}

		public int BaseNoteScore { get; set; }

		public bool IsPerfectCombo
		{
			get
			{
				if (_score.badCount != 0 || _score.missCount != 0 || _score.goodCount != 0)
				{
					return false;
				}
				// If all notes are Auto, it's not a perfect combo
				if (_score.autoCount == _score.totalComboCount)
				{
					return false;
				}
				return true;
			}
		}

		public bool IsAllPerfectCombo
		{
			get
			{
				if (_score.badCount != 0 || _score.missCount != 0 || _score.goodCount != 0 || _score.greatCount != 0)
				{
					return false;
				}
				// If all notes are Auto, it's not an all perfect combo
				if (_score.autoCount == _score.totalComboCount)
				{
					return false;
				}
				return _score.IsAllPerfect;
			}
		}

		private bool _fakePerfect;
		private OpenSekai.Shared.Playback.DanLiveSong _dan;

		public ScoreLogic(LiveBundleBuildData data)
		{
			_liveBundleBuildData = data;
			_score.life = 1000;
			_score.rank = ScoreRank.D;
		}

		/// <summary>The offsets of the hits judged so far, the ones the accuracy bar shows; a practice jump starts it again.</summary>
		public HitTimingSummary SummarizeTimings() => _timings.Summarize(LiveConfig.OnTimeWindowHalfSeconds * 1000f);

		public virtual void Setup(LiveBootDataBase bootData, MusicScore musicScore)
		{
			_score = default;
			CountChartJudgments(musicScore);
			_gauge = ScoreGauge.Create(bootData?.MusicData?.Score);
			// The live's own settings snapshot decides; the stored settings only when there is none.
			var settings = bootData?.LiveSettingData ?? LiveSettingsStore.Shared.Load();
			_fakePerfect = settings.UsesAutoFakePerfectMode;
			UseSubtractiveScore = settings.UseSubtractiveScore;
			int totalCombo = LiveUtility.CalculateTotalComboCount(musicScore);
			if (totalCombo <= 0)
			{
				totalCombo = bootData?.MusicData?.TotalNoteCount ?? 0;
			}
			_score.totalComboCount = totalCombo;
			RemainingNoteCount = totalCombo;
			_timings.Reset(totalCombo);
			_dan = (bootData as FreeLiveBootData)?.DanSong;
			_mistakeCount = 0;
			_mistakeOverflow = false;
			if (bootData is FreeLiveBootData free && !free.IsAuto && _dan == null
				&& (free.Practice == null || free.Practice.Review != null || free.Practice.Adaptive != null)
				&& free.ReturnScene == SceneManager.Scene.Library)
			{
				if (_mistakes == null || _mistakes.Length < totalCombo)
					_mistakes = new MistakeSample[totalCombo];
			}
			else _mistakes = null;
			_score.life = _dan?.StartingLife ?? musicScore?.InitialLife
				?? (_liveBundleBuildData != null && _liveBundleBuildData.Life > 0 ? _liveBundleBuildData.Life : 1000);
			_score.rank = ScoreRank.D;
			_score.totalScore = 0;
			_scoredNoteCount = 0;
			BaseNoteScore = totalCombo > 0 ? UnityEngine.Mathf.Max(1, DEFAULT_TOTAL_SCORE / totalCombo) : 0;
		}

		public virtual void ExecuteEvent(EventBase eventBase)
		{
		}

		public virtual void UpdateCombo(NoteBase note)
		{
			// Decoration notes are auto-judged and should not affect combo
			if (note == null || note.Result == NoteResult.None || !note.HasJudgment)
			{
				return;
			}

			RemainingNoteCount = System.Math.Max(0, RemainingNoteCount - 1);
			NoteResult effectiveResult = note.Result;
			// In Fake Perfect mode, treat Auto as Perfect for combo counting
			if (effectiveResult == NoteResult.Auto && _fakePerfect)
			{
				effectiveResult = NoteResult.Perfect;
			}

			_score.combo = effectiveResult < NoteResult.Great ? 0 : _score.combo + 1;
			if (_score.combo > _score.maxCombo)
			{
				_score.maxCombo = _score.combo;
			}
		}

		public virtual void UpdateNoteResult(NoteBase note)
		{
			// Decoration notes are auto-judged and should not affect score counts
			if (note != null && !note.HasJudgment)
			{
				return;
			}

			switch (note?.Result)
			{
				case NoteResult.Perfect:
					if (_flicks.Remove(note)) _score.perfectFlicks++;
					if (_holdPoints.Remove(note)) _score.perfectHoldPoints++;
					_score.perfectCount++;
					break;
				case NoteResult.Great:
					_score.greatCount++;
					break;
				case NoteResult.Good:
					_score.goodCount++;
					break;
				case NoteResult.Auto:
					_score.autoCount++;
					break;
				case NoteResult.Bad:
					_score.badCount++;
					break;
				case NoteResult.Miss:
					_score.missCount++;
					break;
			}

			float? offset = TimingOffset(note);
			if (offset is float milliseconds && AccuracyBarView.GradeBand(note.Result) is int grade)
				_timings.Add(milliseconds, grade);
			RecordMistakeSample(note, offset);
			if (note != null && note.Description == NoteResultDescription.Fast)
			{
				_score.fastCount++;
			}
			else if (note != null && note.Description == NoteResultDescription.Late)
			{
				_score.lateCount++;
			}
			else if (note != null && note.Description == NoteResultDescription.FlickMiss)
			{
				_score.flickCount++;
			}
		}

		/// <summary>Keeps the hit's offset by the same rule the accuracy bar draws it.</summary>
		private static float? TimingOffset(NoteBase note) =>
			note?.TimingSample is float sample && !note.IsSkip && AccuracyBarView.RecordsInputTime(note.Category)
			&& AccuracyBarView.GradeBand(note.Result).HasValue
				? (sample - note.MusicScoreInfo.time) * 1000f : null;

		private void RecordMistakeSample(NoteBase note, float? offset)
		{
			if (_mistakes == null || note == null || note.Result is NoteResult.None or NoteResult.Pass or NoteResult.Auto) return;
			if (_mistakeCount == _mistakes.Length)
			{
				_mistakeOverflow = true;
				return;
			}

			int? hold = note is HoldPointNote && note.Result == NoteResult.Miss ? note.ParentNote?.Id : null;
			_mistakes[_mistakeCount++] = new MistakeSample(note.MusicScoreInfo.time, note.Result, 100 - ScoreFor(note.Result, 100), offset, hold,
				note is NextRushDamageNote ? NoteCategory.Error : note.Category, (note.LaneStartF + note.LaneEndF) * .5f);
		}

		internal MistakeTimeline SummarizeMistakes(double start, double end) =>
			_mistakeOverflow || _mistakes == null ? null : MistakeTimeline.Create(
				_mistakes.AsSpan(0, _mistakeCount), start, end, LiveConfig.OnTimeWindowHalfSeconds * 1000f);

		internal MistakeStats? SummarizeSection(MistakeSection section) =>
			_mistakeOverflow || _mistakes == null ? null : MistakeTimeline.Summarize(
				_mistakes.AsSpan(0, _mistakeCount), section, LiveConfig.OnTimeWindowHalfSeconds * 1000f);

		public virtual int CalculateAddScore(NoteBase note, float factor = 1f)
		{
			// Decoration notes do not contribute to score
			if (note == null || !note.HasJudgment)
			{
				return 0;
			}

			int noteBaseScore = TakeNextNoteBaseScore();
			int addScore = ScoreFor(note.Result, noteBaseScore);
			int actualAddScore = UnityEngine.Mathf.RoundToInt(addScore * factor);
			_score.totalScore += actualAddScore;
			UpdateScoreRank();
			return actualAddScore;
		}

		private static int ScoreFor(NoteResult result, int noteBaseScore) =>
			result switch
			{
				NoteResult.Perfect => noteBaseScore,
				NoteResult.Great => UnityEngine.Mathf.RoundToInt(noteBaseScore * 0.85f),
				NoteResult.Good => UnityEngine.Mathf.RoundToInt(noteBaseScore * 0.5f),
				NoteResult.Bad => UnityEngine.Mathf.RoundToInt(noteBaseScore * 0.2f),
				NoteResult.Auto => noteBaseScore,
				NoteResult.Pass => 0,
				_ => 0
			};

		/// <summary>
		/// 取当前音符应得的基分：把 1,000,000 累积摊分，第 i 个音符 = round(1e6*(i+1)/n) - round(1e6*i/n)。
		/// 这样 n 个音符全 Perfect 时最后一次正好补上前面所有截断误差，总分严格等于 1,000,000。
		/// </summary>
		private int TakeNextNoteBaseScore()
		{
			int total = _score.totalComboCount;
			if (total <= 0)
			{
				_scoredNoteCount++;
				return BaseNoteScore;
			}

			int index = _scoredNoteCount;
			int nextIndex = index + 1;
			_scoredNoteCount = nextIndex;
			return System.Math.Max(0, CumulativeBaseScore(nextIndex) - CumulativeBaseScore(index));
		}

		private int CumulativeBaseScore(int count) =>
			(int)(((long)DEFAULT_TOTAL_SCORE * count + _score.totalComboCount / 2) / _score.totalComboCount);

		public virtual void Damage(NoteBase note)
		{
			if (note == null)
			{
				return;
			}

			if (_dan != null)
			{
				if (!note.HasJudgment || note is NextRushDamageNote && note.Result != NoteResult.Miss) return;
				int life = System.Math.Max(0, _score.life - _dan.Damage.For(note.Result));
				if (life == _score.life) return;
				_score.life = life;
				_dan.LifeChanged?.Invoke(life);
				return;
			}

			if (note is NextRushDamageNote)
			{
				if (note.Result == NoteResult.Miss)
					_score.life = UnityEngine.Mathf.Max(0, _score.life - NextRushDamageNote.LIFE_PENALTY);
				return;
			}

			int totalCombo = _score.totalComboCount;
			if (totalCombo <= 0) return;

			int referenceDamage = note.Result switch
			{
				NoteResult.Bad => 15,
				NoteResult.Miss => 20,
				_ => 0
			};
			int damage = (int)System.Math.Ceiling((double)referenceDamage * DAMAGE_REFERENCE_NOTE_COUNT / totalCombo);
			damage = System.Math.Min(MAX_STANDARD_NOTE_DAMAGE, damage);
			_score.life = UnityEngine.Mathf.Max(0, _score.life - damage);
		}

		/// <summary>A 段位 song lost to the app leaving the screen ends as one whose life ran out.</summary>
		internal void DrainDanLife()
		{
			if (_dan == null || _score.life == 0) return;
			_score.life = 0;
			_dan.LifeChanged?.Invoke(0);
		}

		public virtual void UpdateScoreRank()
		{
			_score.rank = _gauge.RankOf(_score.totalScore);
		}
	}
}
