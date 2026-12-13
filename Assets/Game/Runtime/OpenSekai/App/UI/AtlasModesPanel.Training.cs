using System.Collections.Generic;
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
        private bool _showRadar;
        private bool _mastered;

        internal void OpenTraining(IReadOnlyList<SongPackageItem> items, string message)
        {
            _tab = TRAINING;
            Open(items, false);
            _message.text = message;
        }

        private void ChangeTraining(bool radar, bool mastered)
        {
            _showRadar = radar;
            _mastered = mastered;
            _page = 0;
            _message.text = "";
            Refresh();
        }

        private void BindTraining()
        {
            var log = TrainingJournal.Progress;
            _commands[0].Bind("错题本", () => ChangeTraining(false, false), !_showRadar && !_mastered);
            _commands[1].Bind("已掌握", () => ChangeTraining(false, true), !_showRadar && _mastered);
            _commands[2].Bind("能力雷达", () => ChangeTraining(true, false), _showRadar);
            if (_showRadar)
            {
                _info.text = $"最近 {log.Recent.Count} 局的 Perfect 率  ·  每项至少需要 20 个判定点";
                _radar.Show(log);
                return;
            }

            var installed = _items.Where(DanLibrarySong.IsCandidate).Where(Matches)
                .GroupBy(item => item.ScoreKey).ToDictionary(group => group.Key, group => group.First());
            var rows = log.Problems().Where(row => row.Latest.Mastered == _mastered && installed.ContainsKey(row.Chart)).ToArray();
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
