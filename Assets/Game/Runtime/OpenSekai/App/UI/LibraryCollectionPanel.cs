using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Playback;
using OpenSekai.App.Library;
using OpenSekai.Infrastructure.Packages;
using Sekai;
using Sekai.Live;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed class LibraryCollectionPanel : IDisposable
    {
        private readonly LibraryModal _modal, _trend;
        private BackgroundGalleryPanel _gallery;
        private readonly VectorGraphic _graph;
        private readonly TextMeshProUGUI[] _points = new TextMeshProUGUI[10];
        private readonly LibraryPresenter _presenter;
        private readonly TextMeshProUGUI _stats, _history, _message;
        private readonly TMP_InputField _input;
        private readonly Button _favorite, _pin, _previous, _next, _membership, _delete;
        private SongPackageItem _item;
        private string _list;
        private bool _armed;
        private CancellationTokenSource _load;
        private LibraryCollections Lists => _presenter.Collections;
        internal bool IsOpen => _modal.IsOpen;

        internal LibraryCollectionPanel(Transform parent, LibraryPresenter presenter)
        {
            _presenter = presenter;
            var root = LibraryUi.CreateRect("Collections", parent);
            LibraryUi.Stretch(root);
            _modal = new LibraryModal(root, new Vector2(880, 568), "谱面统计与歌单", Close, withSubtitle: true);
            _modal.Subtitle.richText = false;
            _stats = Label("Stats", 0);
            _history = Label("History", 40);
            LibraryWidgets.TopStrip(_history.rectTransform, 0, 190, 40, 38);
            LibraryWidgets.TopStrip(_stats.rectTransform, 0, 190, 0, 38);
            _stats.enableAutoSizing = _history.enableAutoSizing = true;
            _stats.fontSizeMax = _history.fontSizeMax = 23;
            Add("Trend", "成绩曲线", 620, 10, 180, ShowTrend);
            var trend = LibraryUi.CreateRect("SongTrend", parent);
            LibraryUi.Stretch(trend);
            _trend = new LibraryModal(trend, new Vector2(1080, 568), "成绩曲线", () => _trend.Close(), withSubtitle: true);
            _trend.Subtitle.richText = false;
            _graph = VectorGraphic.Create("Score", _trend.Body);
            LibraryWidgets.Place(_graph.rectTransform, Vector2.up, Vector2.one * .5f, new Vector2(500, -125), new Vector2(1000, 164));
            for (int i = 0; i < _points.Length; i++)
            {
                var point = _points[i] = LibraryWidgets.Label("Point", _trend.Body, "", 18,
                    LibraryTheme.Colors.TextPrimary, alignment: TextAlignmentOptions.Center);
                LibraryWidgets.Place(point.rectTransform, Vector2.up, Vector2.up, new Vector2(i * 100, -215), new Vector2(100, 125));
            }
            _trend.Close();
            _favorite = Add("Favorite", "", 0, 90, 390, () => Toggle(LibraryCollections.FAVORITES));
            _pin = Add("Pin", "", 410, 90, 390, () => Toggle(LibraryCollections.PINNED));
            _input = LibraryWidgets.TextField("Name", _modal.Body, 58, "新歌单名称（最多 20 字）");
            _input.characterLimit = 20;
            _input.richText = false;
            LibraryWidgets.TopStrip(_input.GetComponent<RectTransform>(), 0, 224, 164, 58);
            Add("Create", "新建并加入", 594, 164, 206, Create);
            _previous = Add("Previous", "上一个", 0, 238, 112, () => Move(-1));
            _membership = Add("Membership", "", 124, 238, 388, () => Toggle(_list));
            _next = Add("Next", "下一个", 524, 238, 112, () => Move(1));
            _delete = Add("DeleteList", "删除歌单", 648, 238, 152, Delete);
            _message = Label("Notice", 318);
            LibraryWidgets.TopStrip(_message.rectTransform, 0, 212, 318, 38);
            _message.enableAutoSizing = true;
            _message.fontSizeMax = 23;
            Add("Backgrounds", "背景图库", 600, 311, 200,
                () => (_gallery ??= new BackgroundGalleryPanel(parent)).Open(_item.ScoreKey));
            _modal.Close();
        }

        private TextMeshProUGUI Label(string id, float top)
        {
            var label = LibraryWidgets.Label(id, _modal.Body, "", 23, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.TopStrip(label.rectTransform, 0, 0, top, 38);
            label.richText = false;
            return label;
        }

        private Button Add(string id, string label, float x, float y, float width, UnityEngine.Events.UnityAction action)
        {
            var button = LibraryWidgets.PillButton(id, _modal.Body, label, action, width, 58,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 22);
            LibraryWidgets.Place((RectTransform)button.transform, Vector2.up, Vector2.up,
                new Vector2(x, -y), new Vector2(width, 58));
            var caption = button.GetComponentInChildren<TextMeshProUGUI>();
            caption.richText = false;
            caption.enableAutoSizing = true;
            caption.fontSizeMin = 14;
            caption.fontSizeMax = 22;
            return button;
        }

        internal void Open(SongPackageItem item)
        {
            _item = item;
            _input.text = "";
            _list = Lists.Names.FirstOrDefault();
            _modal.Subtitle.text = LibraryModel.BuildTitle(item);
            var history = _presenter.HistoryFor(item);
            _history.text = $"历史游玩 {history?.PlayCount ?? 0} 次  ·  最高分 "
                + (history?.Best is { } best ? $"{best.TotalScore:N0}  ·  {best.Rank}" : "暂无");
            _stats.text = "正在分析谱面…";
            Refresh();
            _modal.Open();
            _load?.Cancel();
            _load = new CancellationTokenSource();
            Analyze(item, _load).Forget();
        }

        private async UniTaskVoid Analyze(SongPackageItem item, CancellationTokenSource source)
        {
            try
            {
                var config = new ChartConversionSettings(ResourceCatalog.LiveBundleConfig.Load());
                var token = source.Token;
                var charts = await Task.Run(() => AtlasChartIndex.Scan(new[] { item }, config, token), token);
                if (source.IsCancellationRequested) return;
                var stats = charts.FirstOrDefault()?.Patterns;
                if (stats == null || stats.DurationSeconds <= 0) { _stats.text = "暂无可分析的谱面时长与密度"; return; }
                int seconds = (int)Math.Round(stats.DurationSeconds);
                _stats.text = $"谱面时长 {seconds / 60}:{seconds % 60:00}  ·  平均 {stats.NotesPerSecond:F2} NPS"
                    + $"  ·  最密 8 秒 {stats.HighlightNotes} 个判定点";
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (!source.IsCancellationRequested) _stats.text = "谱面分析失败";
                Debug.LogWarning(error.Message);
            }
            finally
            {
                if (_load == source) _load = null;
                source.Dispose();
            }
        }

        private void Toggle(string name)
        {
            Lists.Toggle(name, _item);
            Save();
        }

        private void Create()
        {
            string name = _input.text.Trim();
            if (!Lists.Create(name, _item)) { Refresh("请输入有效且不重复的歌单名称"); return; }
            _input.text = "";
            _list = name;
            Save();
        }

        private void Move(int direction)
        {
            var names = Lists.Names.ToList();
            _list = names[(names.IndexOf(_list) + direction + names.Count) % names.Count];
            Refresh();
        }

        private void Delete()
        {
            if (!_armed)
            {
                _armed = true;
                SetLabel(_delete, "确认删除");
                _message.text = "再次点击将删除整个歌单，保留曲包和成绩";
                return;
            }
            Lists.Delete(_list);
            _list = Lists.Names.FirstOrDefault();
            Save();
        }

        private void Save()
        {
            _presenter.SaveCollections();
            Refresh("已保存，可在「分组 → 收藏与歌单」中浏览");
        }

        private static void SetLabel(Button button, string text) =>
            button.GetComponentInChildren<TextMeshProUGUI>(true).text = text;

        private void Refresh(string message = "在曲库的「分组 → 收藏与歌单」中浏览")
        {
            _armed = false;
            _message.text = message;
            SetLabel(_favorite, Lists.Contains(LibraryCollections.FAVORITES, _item) ? "取消收藏" : "收藏");
            SetLabel(_pin, Lists.Contains(LibraryCollections.PINNED, _item) ? "取消置顶" : "置顶");
            SetLabel(_delete, "删除歌单");
            _previous.interactable = _next.interactable = Lists.Names.Skip(1).Any();
            _membership.interactable = _delete.interactable = _list != null;
            SetLabel(_membership, _list == null ? "暂无自定义歌单" :
                (Lists.Contains(_list, _item) ? "移出 · " : "加入 · ") + _list);
        }

        private void ShowTrend()
        {
            try
            {
                string key = CustomMusicScorePlayHistoryStorage.SummaryKeyOf(_item.ScoreKey);
                var history = TrainingHistory.Completed().Where(p => TrainingHistory.Key(p) == key)
                    .OrderBy(p => p.PlayedAtTicks).ToArray();
                var recent = history.Skip(Math.Max(0, history.Length - 10)).ToArray();
                string First(bool ap)
                {
                    int index = Array.FindIndex(history, p => p.IsAllPerfect || (!ap && p.IsFullCombo));
                    return index < 0 ? "—" : $"{history[index].GameDay}（第 {index + 1} 局）";
                }
                _trend.Title.text = history.Length == 0 ? "还没有手动完成记录" :
                    $"最高分 {history.Max(p => p.TotalScore):N0}  ·  最近 {recent.Length} 局，由旧到新";
                _trend.Subtitle.text = $"首次 FC  {First(false)}    ·    首次 AP  {First(true)}";
                for (int i = 0; i < _points.Length; i++)
                {
                    if (i >= recent.Length) { _points[i].text = ""; continue; }
                    var p = recent[i];
                    _points[i].text = $"第 {history.Length - recent.Length + i + 1} 局\n{p.TotalScore:N0}\nP {100d * p.PerfectCount / p.TotalComboCount:F1}%\n断 {p.GoodCount + p.BadCount + p.MissCount}";
                }
                int low = recent.Length == 0 ? 0 : recent.Min(p => p.TotalScore);
                int range = recent.Length == 0 ? 0 : recent.Max(p => p.TotalScore) - low;
                _graph.Show((mesh, _) =>
                {
                    Color32 color = LibraryTheme.Colors.DefaultAccent;
                    var ink = VectorMesh.Ink.Of(color.r, color.g, color.b);
                    float last = 0;
                    for (int i = 0; i < recent.Length; i++)
                    {
                        float x = i * 100 - 450;
                        float y = range == 0 ? 0 : 140f * (recent[i].TotalScore - low) / range - 70;
                        if (i > 0) mesh.Line(x - 100, last, x, y, 3, ink);
                        mesh.Line(x - 5, y, x + 5, y, 10, ink);
                        last = y;
                    }
                }, 1f);
                _trend.Open();
            }
            catch (Exception) { _message.text = "无法读取成绩记录"; }
        }

        internal void Close()
        {
            if (_gallery?.IsOpen == true) { _gallery.Close(); return; }
            if (_trend.IsOpen) { _trend.Close(); return; }
            _load?.Cancel();
            _modal.Close();
        }

        public void Dispose()
        {
            _load?.Cancel();
            _gallery?.Dispose();
            _trend.Dispose();
            _modal.Dispose();
        }
    }
}
