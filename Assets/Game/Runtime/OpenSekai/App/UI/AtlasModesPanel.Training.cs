using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using OpenSekai.App.Library;
using UnityEngine;
using System.Linq;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;

namespace OpenSekai.App.UI
{
    internal sealed partial class AtlasModesPanel
    {
        private readonly TrainingRadar _radar;
        private TrainingGoal _goal;
        private TrainingRecommendations _recommendations;
        private bool ShowTrainingSearch => _goal < TrainingGoal.Radar || _goal > TrainingGoal.Daily;
        private const string DAILY_KEY = "atlas.daily-training.v1";

        internal sealed class TodayPlan
        {
            public DateTime Day { get; set; }
            public List<TrainingRecommendations.TaskItem> Tasks { get; set; }
        }

        private TodayPlan _plan;
        private string _planDirectory;

        internal void OpenTraining(IReadOnlyList<SongPackageItem> items, string message)
        {
            _tab = TRAINING;
            Open(items, false);
            _message.text = message;
        }

        private void ChangeTraining(TrainingGoal goal)
        {
            _goal = goal;
            _page = 0;
            _message.text = "";
            Refresh();
            EnsureIndex();
        }

        private void BindTraining()
        {
            var log = TrainingJournal.Progress;
            _commands[0].Bind("错题本", () => ChangeTraining(TrainingGoal.Notebook), _goal == TrainingGoal.Notebook);
            _commands[1].Bind("已掌握", () => ChangeTraining(TrainingGoal.Mastered), _goal == TrainingGoal.Mastered);
            var (caption, page) = _goal switch
            {
                TrainingGoal.Radar => ("进阶雷达", TrainingGoal.Advanced),
                TrainingGoal.Advanced => ("偏移趋势", TrainingGoal.Timing),
                TrainingGoal.Timing => ("今日报告", TrainingGoal.Report),
                _ => ("能力雷达", TrainingGoal.Radar)
            };
            _commands[2].Bind(caption, () => ChangeTraining(page));
            _commands[3].Bind("今日训练", () => ChangeTraining(TrainingGoal.Daily), _goal == TrainingGoal.Daily);
            var next = _goal switch
            {
                TrainingGoal.Fc => TrainingGoal.Ap,
                TrainingGoal.Ap => TrainingGoal.Ranking,
                _ => TrainingGoal.Fc
            };
            _commands[4].Bind(next == TrainingGoal.Ap ? "切换至 AP" : next == TrainingGoal.Ranking ? "切换至 B30" : "冲分 · FC",
                () => ChangeTraining(next));
            if (_goal >= TrainingGoal.Daily)
            {
                try
                {
                    _recommendations ??= new TrainingRecommendations(_items,
                        PlayerProfileStore.Local.ReadHistory(0, int.MaxValue).Records, CustomMusicScorePlayHistoryStorage.ReadBest30());
                    if (_goal == TrainingGoal.Daily) BindDaily(log);
                    else BindTargets();
                }
                catch (Exception error) { _info.text = "暂时无法生成推荐"; ShowError(error); }
                return;
            }
            if (_goal == TrainingGoal.Timing || _goal == TrainingGoal.Report)
            {
                try
                {
                    if (_goal == TrainingGoal.Timing) BindTiming(log);
                    else BindReport(log);
                }
                catch (Exception error) { _info.text = "暂时无法读取训练数据"; ShowError(error); }
                return;
            }
            if (_goal == TrainingGoal.Advanced)
            {
                _info.text = "进阶雷达  ·  按谱面等级等权统计  ·  每项至少 20 个有效样本";
                _radar.Show(log, true);
                return;
            }
            if (_goal == TrainingGoal.Radar)
            {
                _info.text = $"最近 {log.Recent.Count} 局的 Perfect 率  ·  每项至少需要 20 个判定点";
                _radar.Show(log);
                return;
            }

            var installed = _items.Where(DanLibrarySong.IsCandidate).Where(Matches)
                .GroupBy(item => item.ScoreKey).ToDictionary(group => group.Key, group => group.First());
            var rows = log.Problems().Where(row => row.Latest.Mastered == (_goal == TrainingGoal.Mastered) && installed.ContainsKey(row.Chart)).ToArray();
            _info.text = rows.Length > 0
                ? $"最近 {log.Recent.Count} 局  ·  {rows.Length} 个片段  ·  0.8 倍速起练，达成率 ≥ 95% 且不断连，原速连续 3 遍即掌握"
                : log.Recent.Count == 0 ? "用原生引擎完成一局普通手动演奏后，这里会收录掉分最多的三个片段。"
                : "没有匹配的片段。仅显示已安装且谱面版本相同的曲目。";
            BindPages(rows.Length);
            for (int i = 0; i < PAGE_ROWS && _page * PAGE_ROWS + i < rows.Length; i++)
            {
                var row = rows[_page * PAGE_ROWS + i];
                var item = installed[row.Chart];
                var problem = row.Latest;
                string details = $"{PracticeForm.Range(problem.Start, problem.End)}  ·  入选 {row.Times} 次"
                    + $"  ·  最近 {problem.Accuracy:P1}  ·  MISS {problem.Misses}";
                _rows[i].Bind(LibraryModel.BuildTitle(item), details, "自适应", () => Train(item, problem),
                    "原速练习", () => Launch((token, status) => StartChart(item, token, status,
                        LibraryModes.Clip(problem.Start, problem.End + .6, PracticeForm.ReadSequence("原速复习", "1x"), true))),
                    "打全曲", () => Launch((token, status) => StartChart(item, token, status)));
            }
        }

        private void BindTargets()
        {
            var targets = _recommendations.Targets(_goal).Where(c => Matches(c.Item)).ToArray();
            string description = _goal switch
            {
                TrainingGoal.Fc => "冲 FC  ·  尚未全连，最少仅 1–3 个断连判定",
                TrainingGoal.Ap => "冲 AP  ·  已全连，最好仅 1–10 个 Great",
                _ => "冲 Best 30  ·  按已核验 Ranked 谱面取得 AP 时的理论增量排序"
            };
            _info.text = description + $"  ·  {targets.Length} 张";
            BindPages(targets.Length);
            for (int i = 0; i < PAGE_ROWS && _page * PAGE_ROWS + i < targets.Length; i++)
            {
                var target = targets[_page * PAGE_ROWS + i];
                var item = target.Item;
                string gap = _goal switch
                {
                    TrainingGoal.Fc => $"最少 {target.Breaks} 个断连判定",
                    TrainingGoal.Ap => $"最少 {target.Greats} 个 Great",
                    _ => $"AP 可提升至多 {target.Potential} 点"
                };
                string best = target.Best > 0 ? $"最高 {target.Best:N0}" : "暂无通关成绩";
                _rows[i].Bind(LibraryModel.BuildTitle(item), $"Lv.{target.Level}  ·  {best}  ·  {gap}",
                    "挑战", () => Launch((token, status) => StartChart(item, token, status)), null, null);
            }
        }

        private void LoadPlan()
        {
            string directory = PlayerProfileStore.Local.TrainingDirectory;
            if (_planDirectory != directory) { _planDirectory = directory; _plan = null; }
            if (_plan == null)
            {
                try { _plan = JsonConvert.DeserializeObject<TodayPlan>(TrainingArchive.Preference(DAILY_KEY)); }
                catch (JsonException) { _plan = null; }
            }
        }

        private void BindTiming(TrainingProgress log)
        {
            var trend = log.TimingTrend().ToArray();
            _info.text = trend.Length == 0 ? "偏移趋势  ·  更新后完成手动演奏即可积累数据" :
                "偏移趋势  ·  从近到远每 10 局一组，负值偏早，正值偏晚";
            int i = 0;
            foreach (var t in trend)
            {
                int first = i * 10 + 1;
                _rows[i++].Bind($"第 {first}–{first + t.Games - 1} 局  ·  平均 {t.Mean:+0.0;-0.0;0} ms  ·  标准差 {t.Spread:F1} ms",
                    $"{t.Hits} 次命中  ·  FAST {t.Fast}  ·  LATE {t.Late}", null, null, null, null);
            }
            if (i < 2) return;
            string bias = trend.All(t => t.Mean <= -5) ? "持续偏早" : trend.All(t => t.Mean >= 5) ? "持续偏晚" : "未见一致偏移";
            _rows[i].Bind(bias, "各组平均偏移同向且均达到 5 ms 才标记。请在相同设备、速度下复核。", null, null, null, null);
        }

        private void BindReport(TrainingProgress log)
        {
            LoadPlan();
            var today = AtlasFootprintView.GameToday;
            var tasks = _plan?.Day == today ? _plan.Tasks : null;
            var records = TrainingHistory.Completed();
            string day = today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var plays = records.Where(p => p.GameDay == day).ToArray();
            var old = records.Where(p => string.CompareOrdinal(p.GameDay, day) < 0).ToLookup(TrainingHistory.Key);
            var songs = plays.GroupBy(TrainingHistory.Key).ToArray();
            var gains = songs.Where(g => old.Contains(g.Key)).Select(g =>
                (Title: g.First().Title, Gain: g.Max(p => p.TotalScore) - old[g.Key].Max(p => p.TotalScore)))
                .Where(x => x.Gain > 0).OrderByDescending(x => x.Gain).ToArray();
            _info.text = $"今日报告  ·  {day}  ·  凌晨 4 点换日";
            _rows[0].Bind($"任务 {tasks?.Count(t => t?.Done == true) ?? 0} / {tasks?.Count ?? 0}",
                $"新掌握 { (log.MasteryDay == today ? log.MasteredToday : 0)} 个片段", null, null, null, null);
            _rows[1].Bind($"手动完成 {plays.Length} 局  ·  {songs.Length} 张谱面",
                $"FC（含 AP）{plays.Count(p => p.IsFullCombo || p.IsAllPerfect)} 局  ·  AP {plays.Count(p => p.IsAllPerfect)} 局", null, null, null, null);
            _rows[2].Bind($"刷新个人最佳 {gains.Length} 张", "与今天之前的最高分比较，首次完成不计入", null, null, null, null);
            if (gains.Length > 0) _rows[3].Bind("进步最多  ·  +" + gains[0].Gain.ToString("N0"),
                gains[0].Title, null, null, null, null);
        }

        private void BindDaily(TrainingProgress log)
        {
            var today = AtlasFootprintView.GameToday;
            var items = _items.Where(DanLibrarySong.IsCandidate).GroupBy(i => i.ScoreKey)
                .ToDictionary(group => group.Key, group => group.First());
            LoadPlan();
            if (_plan?.Day != today || _plan.Tasks == null || _plan.Tasks.Count is < 1 or > PAGE_ROWS
                || _plan.Tasks.Any(t => t?.Chart == null || !items.ContainsKey(t.Chart)))
            {
                if (!_indexed) { _plan = null; _info.text = "正在分析曲库并安排今日训练…"; return; }
                _plan = new TodayPlan { Day = today, Tasks = _recommendations.Daily(log, _charts, today) };
                SavePlan();
            }
            int count = _plan.Tasks.Count;
            _info.text = count == 0 ? "请先安装可游玩的曲包。" :
                $"今日训练  ·  已完成 {_plan.Tasks.Count(t => t.Done)} / {count}  ·  练完请标记完成，每天凌晨 4 点更新";
            for (int i = 0; i < count; i++)
            {
                var task = _plan.Tasks[i];
                var item = items[task.Chart];
                bool clip = task.To > task.From;
                string pattern = task.Label == "专项" && (uint)task.Pattern < _patternNames.Length ? _patternNames[task.Pattern] + "  ·  " : "";
                string details = clip ? pattern + PracticeForm.Range(task.From, task.To) + "  ·  0.8x → 1x 循环" : "完整演奏";
                _rows[i].Bind(task.Label + "  ·  " + LibraryModel.BuildTitle(item),
                    $"Lv.{item.Entry.Manifest.playLevel}  ·  {details}", clip ? "练片段" : "开打",
                    () => Launch((token, status) => StartChart(item, token, status,
                        clip ? LibraryModes.Clip(task.From, task.To, SegmentTemplate(task.Label), true) : null)),
                    task.Done ? "撤销完成" : "标记完成", () =>
                    {
                        if (today == AtlasFootprintView.GameToday) { task.Done = !task.Done; SavePlan(); }
                        Refresh();
                        EnsureIndex();
                    });
            }
        }

        private void SavePlan()
        {
            TrainingArchive.SavePreference(DAILY_KEY, JsonConvert.SerializeObject(_plan));
        }

        private void Train(SongPackageItem item, TrainingProgress.Problem problem)
        {
            var adaptive = new AdaptiveClip
            {
                Chart = item.ScoreKey,
                Target = new MistakeSection(problem.Start, problem.End, default),
                Expected = problem.Judgments,
                OnExit = progress => TrainingJournal.Finish(problem, progress)
            };
            var plan = new PracticePlan(problem.Start, problem.End + .6, PracticeForm.ReadSequence("自适应", "0.8x"),
                (parent, controls) => ClipPassOverlay.Create(parent, controls, adaptive.Progress),
                LibraryModes.SpeedFollows, LibraryModes.JudgmentFollows, kind: PracticePlanKind.Clip)
            {
                UseClipLeadIn = true,
                Adaptive = adaptive
            };
            Launch((token, status) => StartChart(item, token, status, plan));
        }
    }
}
