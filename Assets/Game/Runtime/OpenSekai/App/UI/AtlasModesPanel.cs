using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using Sekai;
using Sekai.Live;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    internal sealed partial class AtlasModesPanel : IDisposable
    {
        private const int EXPEDITION = 0;
        private const int GHOST = 1;
        private const int PATTERNS = 2;
        private const int FOOTPRINT = 3;
        private const int TRAINING = 4;
        private const int PAGE_ROWS = 4;
        private static readonly string[] _patternNames = { L.Mark("最密片段"), L.Mark("三键以上同押"), L.Mark("长条接划"), L.Mark("后段爆发"), L.Mark("纵连"), L.Mark("高速交互"), L.Mark("大跨度"), L.Mark("持续耐力"), L.Mark("左侧密集"), L.Mark("右侧密集"), L.Mark("多指占用"), L.Mark("尾杀") };

        private readonly RectTransform _root;
        private readonly HomePageTabs _tabs;
        private readonly TMP_InputField _search;
        private readonly TextMeshProUGUI _info;
        private readonly TextMeshProUGUI _closeLabel;
        private readonly TextMeshProUGUI _message;
        private readonly Button _previous;
        private readonly Button _next;
        private readonly AtlasAction[] _commands = new AtlasAction[5];
        private readonly AtlasRow[] _rows = new AtlasRow[PAGE_ROWS];
        private readonly AtlasRow[] _revisitRows = new AtlasRow[2];
        private readonly AtlasFootprintView _footprints;
        private readonly AtlasRow _dailyRow;
        private readonly Action<SongPackageItem, double, double> _preview;
        private readonly Action _stopPreview;
        private readonly Action _resumePreview;
        private bool _indexed;
        private AtlasChart[] _charts = Array.Empty<AtlasChart>();
        private IReadOnlyList<SongPackageItem> _items = Array.Empty<SongPackageItem>();
        private CancellationTokenSource _scan;
        private CancellationTokenSource _ghostScan;
        private Dictionary<string, GhostReplay> _ghosts;
        private CancellationTokenSource _operation;
        private ChartPattern _pattern;
        private PlayCalendar _calendar;
        private SongPackageItem _dailyChart;
        private bool _dailyCompleted;
        private IReadOnlyList<RevisitPick> _revisit = Array.Empty<RevisitPick>();
        private int _tab;
        private (PlayResult Result, MistakeSection Section)? _specialty;
        private int _page;
        private string _searchText = string.Empty;

        internal bool IsOpen => _root != null && _root.gameObject.activeSelf;
        internal SongPackageItem DjSelection { get; set; }
        private DjSession _dj;

        internal void PauseDj() => _dj?.Pause();

        internal void Back()
        {
            if (_dj != null && _dj.isActiveAndEnabled) _dj.Back();
            else Close();
        }

        private Action _djExit;

        internal void OpenDjFromLibrary(IReadOnlyList<SongPackageItem> items, Action onExit = null)
        {
            if (IsOpen) return;
            _items = items.ToArray();
            _root.gameObject.SetActive(true);
            _root.SetAsLastSibling();
            OpenDj(onExit != null);
            _djExit = onExit;
            _dj.Closed += Close;
        }

        private void OpenDj() => OpenDj(false);

        private void OpenDj(bool restoreSong)
        {
            if (_dj != null && _dj.isActiveAndEnabled) return;
            _stopPreview?.Invoke();
            var root = LibraryUi.CreateRect("AtlasDJ", _root);
            LibraryUi.Stretch(root);
            _dj = root.gameObject.AddComponent<DjSession>();
            _dj.Open(DjSelection, _items, restoreSong);
            _dj.LibraryRequested += ReturnToLibrary;
        }

        private void ReturnToLibrary()
        {
            _djExit = null;
            Close();
        }

        internal AtlasModesPanel(Transform parent, Action<SongPackageItem, double, double> preview,
            Action stopPreview, Action resumePreview)
        {
            _preview = preview;
            _stopPreview = stopPreview;
            _resumePreview = resumePreview;
            _root = LibraryUi.CreateRect("AtlasModes", parent);
            LibraryUi.Stretch(_root);
            Image shade = LibraryUi.CreateImage("Shade", _root, new Color(0f, 0f, 0f, 0.72f));
            LibraryUi.Stretch(shade.rectTransform);
            shade.raycastTarget = true;
            Image card = LibraryWidgets.Panel("AtlasCard", _root, LibraryTheme.Radius.PANEL, LibraryTheme.Colors.Ground);
            LibraryWidgets.Inset(card.rectTransform, 100f, 55f, 100f, 55f);
            LibraryWidgets.Outline(card, LibraryTheme.Radius.PANEL);
            RectTransform body = card.rectTransform;
            var title = LibraryWidgets.Label("Title", body, L.T("玩法与找谱"), 38f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.TopStrip(title.rectTransform, 36f, 450f, 18f, 60f);
            var dj = LibraryWidgets.PillButton("OpenDJ", body, "DJ  /  RADIO", OpenDj, 190, 53,
                DjBoard.Mint, new Color32(12, 18, 33, 255), 22, FontStyles.Bold);
            PlaceTopRight((RectTransform)dj.transform, 220, 24, 190, 53);
            Button close = LibraryWidgets.PillButton("Close", body, L.T("返回曲库"), Close, 170, 53,
                LibraryTheme.Colors.ControlActive, LibraryTheme.Colors.TextPrimary, sound: UiCue.Back);
            PlaceTopRight((RectTransform)close.transform, 30, 24, 170, 53);
            _closeLabel = close.GetComponentInChildren<TextMeshProUGUI>();
            _tabs = new HomePageTabs(body, new[] { L.T("谱面远征"), L.T("异步幽灵"), L.T("按手法找谱"), L.T("打歌足迹"), L.T("训练中心") }, SetTab, 148f, 52f, 22f);
            LibraryWidgets.Place(_tabs.Root, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(36f, -89f), _tabs.Root.sizeDelta);
            _search = LibraryWidgets.TextField("Filter", body, 54f, L.T("搜索曲名或作者"), LibraryIcon.Search);
            PlaceTopRight((RectTransform)_search.transform, 32, 88, 310, 54);
            _search.onValueChanged.AddListener(value => { _searchText = value.Trim(); _page = 0; Refresh(); });
            _info = LibraryWidgets.Label("Info", body, string.Empty, 23f, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.TopStrip(_info.rectTransform, 36, 36, 153, 51);
            for (int i = 0; i < _commands.Length; i++)
            {
                _commands[i] = new AtlasAction(body);
                LibraryWidgets.Place(_commands[i].Rect, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(36f + i * 204f, -211f), new Vector2(188, 52));
            }
            for (int i = 0; i < _rows.Length; i++) _rows[i] = new AtlasRow(body, 277f + i * 79f);
            _radar = new TrainingRadar(body);
            _footprints = new AtlasFootprintView(body);
            _dailyRow = new AtlasRow(body, 204f, left: 244f);
            for (int i = 0; i < _revisitRows.Length; i++)
                _revisitRows[i] = new AtlasRow(body, AtlasFootprintView.RevisitTop + i * 84f);
            _message = LibraryWidgets.Label("Message", body, string.Empty, 22f, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.BottomStrip(_message.rectTransform, 36, 325, 14, 57);
            _previous = LibraryWidgets.PillButton("Previous", body, L.T("上一页"), () => { _page--; Refresh(); }, 136, 48,
                LibraryTheme.Colors.ControlActive, LibraryTheme.Colors.TextPrimary);
            _next = LibraryWidgets.PillButton("Next", body, L.T("下一页"), () => { _page++; Refresh(); }, 136, 48,
                LibraryTheme.Colors.ControlActive, LibraryTheme.Colors.TextPrimary);
            Vector2 bottomRight = new Vector2(1f, 0f);
            LibraryWidgets.Place((RectTransform)_previous.transform, bottomRight, bottomRight, new Vector2(-176, 16), new Vector2(136, 48));
            LibraryWidgets.Place((RectTransform)_next.transform, bottomRight, bottomRight, new Vector2(-30, 16), new Vector2(136, 48));
            _root.gameObject.SetActive(false);
        }

        internal void Open(IReadOnlyList<SongPackageItem> items, bool returning,
            (PlayResult Result, MistakeSection Section)? specialty = null)
        {
            _items = items.ToArray();
            _root.gameObject.SetActive(true);
            _root.SetAsLastSibling();
            _page = 0;
            _message.text = string.Empty;
            _specialty = specialty;
            _closeLabel.text = specialty.HasValue ? L.T("返回结算") : L.T("返回曲库");
            if (specialty.HasValue)
            {
                _tab = PATTERNS;
                _pattern = ChartPattern.All;
            }
            else if (returning) _tab = EXPEDITION;
            _tabs.Apply(_tab);
            _scan?.Cancel();
            _scan = null;
            _charts = Array.Empty<AtlasChart>();
            _calendar = null;
            _recommendations = null;
            _plan = null;
            _indexed = false;
            if (_tab == GHOST) LoadGhosts().Forget();
            else Refresh();
            EnsureIndex();
        }

        private void EnsureIndex()
        {
            if (!_indexed && _scan == null && (_tab == PATTERNS ||
                (_tab == TRAINING && _goal == TrainingGoal.Daily && _plan == null))) Scan().Forget();
        }

        private async UniTask Scan()
        {
            _scan?.Cancel();
            var source = new CancellationTokenSource();
            _scan = source;
            Refresh();
            try
            {
                var config = new ChartConversionSettings(ResourceCatalog.LiveBundleConfig.Load());
                var items = _items;
                var charts = await Task.Run(() => AtlasChartIndex.Scan(items, config, source.Token), source.Token);
                if (!source.IsCancellationRequested && IsOpen && _scan == source)
                {
                    _indexed = true;
                    _charts = charts;
                    Refresh();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (IsOpen) ShowError(error);
            }
            finally
            {
                if (_scan == source) _scan = null;
                source.Dispose();
                if (IsOpen) Refresh();
            }
        }

        private void SetTab(int tab)
        {
            if (_operation != null) return;
            _tab = tab;
            _page = 0;
            _message.text = string.Empty;
            _tabs.Apply(tab);
            if (tab == GHOST) LoadGhosts().Forget();
            else Refresh();
            EnsureIndex();
        }

        private void Refresh()
        {
            if (!IsOpen) return;
            foreach (var command in _commands) command.Bind(null, null);
            foreach (var row in _rows) row.Hide();
            foreach (var row in _revisitRows) row.Hide();
            _dailyRow.Hide();
            _radar.Hide();
            if (_tab != FOOTPRINT) _footprints.Hide();
            _previous.gameObject.SetActive(false);
            _next.gameObject.SetActive(false);
            _search.gameObject.SetActive(_tab == GHOST || (_tab == TRAINING && ShowTrainingSearch) || (_tab == PATTERNS && !_specialty.HasValue));
            switch (_tab)
            {
                case EXPEDITION: BindExpedition(); break;
                case GHOST: BindGhosts(); break;
                case PATTERNS: BindPatterns(); break;
                case FOOTPRINT: BindFootprint(); break;
                case TRAINING: BindTraining(); break;
            }
        }

        private void BindExpedition()
        {
            var run = ExpeditionRun.Current;
            _commands[0].Bind(L.T("生成本周路线"), () => BeginExpedition(false));
            _commands[1].Bind(L.T("粘贴路线"), () => BeginExpedition(true));
            _commands[2].Bind(L.T("复制路线"), run == null ? null : () => Copy(run.Route.Share(), L.T("远征路线已复制。")));
            _commands[3].Bind(L.T("复制战报"), run is { Finished: true } ? () => Copy(ExpeditionSummary(run) + "\n"
                + run.RouteTaken + "\n" + run.Route.Share(), L.T("远征战报已复制。")) : null);
            if (run == null)
            {
                _info.text = _scan != null ? L.T("正在检查曲库…") : L.T("三站连打。后两站各有一条回血路线。");
                return;
            }
            _info.text = ExpeditionSummary(run);
            if (!run.Finished)
            {
                for (int choice = 0; choice < (run.Stage == 0 ? 1 : 2); choice++)
                {
                    int option = choice;
                    var song = run.Route.GetSong(run.Stage, choice);
                    string summary = choice == 0 ? L.T("继承当前生命") : L.T("通关回复 {0} 生命", ExpeditionRun.RECOVERY);
                    var item = _items.FirstOrDefault(value => value.ScoreKey == song.ScoreKey);
                    if (item?.Entry != null) summary = L.T("Lv.{0}  ·  {1}", item.Entry.Manifest.playLevel, summary);
                    _rows[choice].Bind(song.Title, summary, L.T("开打"), () => Launch((token, status) => run.PlayAsync(option, token, status)), null, null);
                }
            }
            if (!string.IsNullOrEmpty(run.LastResult))
                _rows[3].Bind(L.T("上一站"), run.LastResult, null, null, null, null);
            if (run.Finished) _rows[0].Bind(L.T("走过的路线"), run.RouteTaken, null, null, null, null);
        }

        private static string ExpeditionSummary(ExpeditionRun run)
        {
            string stage = run.Finished
                ? run.Cleared ? L.T("远征通关") : L.T("远征结束")
                : L.T("第 {0} / {1} 站", run.Stage + 1, ExpeditionRoute.STAGES);
            return L.T("{0} 周路线  ·  {1}  ·  生命 {2}  ·  总分 {3}",
                run.Route.Week, stage, run.Life, run.TotalScore.ToString("N0", CultureInfo.InvariantCulture));
        }

        private async void BeginExpedition(bool import)
        {
            if (_operation != null) return;
            var source = new CancellationTokenSource();
            _operation = source;
            try
            {
                if (import) ExpeditionRun.Begin(ExpeditionRoute.Parse(GUIUtility.systemCopyBuffer));
                else
                {
                    if (_scan != null) { _message.text = L.T("曲库仍在检查，请稍候。"); return; }
                    if (!_indexed) await Scan();
                    if (!_indexed || source.IsCancellationRequested || !IsOpen) return;
                    var items = _charts.Select(chart => chart.Item).ToArray();
                    _message.text = L.T("正在固定路线所用的谱面版本…");
                    var route = await Task.Run(() => ExpeditionRoute.Generate(items, DateTime.UtcNow), source.Token);
                    if (!IsOpen || source.IsCancellationRequested) return;
                    ExpeditionRun.Begin(route);
                }
                _message.text = string.Empty;
                Refresh();
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { if (IsOpen) ShowError(error); }
            finally
            {
                _operation = null;
                source.Dispose();
            }
        }

        private async UniTaskVoid LoadGhosts()
        {
            _ghostScan?.Cancel();
            var source = new CancellationTokenSource();
            _ghostScan = source;
            _ghosts = null;
            Refresh();
            try
            {
                var keys = _items.Where(DanLibrarySong.IsCandidate).Select(item => item.ScoreKey);
                var ghosts = await GhostReplayStore.ReadLibraryBests(keys, source.Token);
                if (!source.IsCancellationRequested && IsOpen && _ghostScan == source) _ghosts = ghosts;
            }
            catch (OperationCanceledException) { }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (IsOpen && _tab == GHOST && _ghostScan == source) ShowError(error);
            }
            finally
            {
                if (_ghostScan == source)
                {
                    _ghostScan = null;
                    if (_tab == GHOST) Refresh();
                }
                source.Dispose();
            }
        }

        private void BindGhosts()
        {
            var last = GhostReplayStore.LastChallenge;
            _commands[0].Bind(L.T("粘贴好友幽灵"), ImportGhost);
            if (last?.GhostReplay != null)
                _commands[1].Bind(L.T("复制对战记录"), () => Copy(GhostReplayStore.Export(last.GhostReplay), L.T("本局幽灵已复制。")));
            if (_ghosts == null)
            {
                _info.text = _ghostScan != null ? L.T("正在读取本机幽灵…") : L.T("暂时无法读取本机幽灵。");
                return;
            }
            if (_ghosts.Count == 0)
            {
                _info.text = L.T("还没有可用幽灵。回曲库用普通模式手动打完一局，即可保存个人最佳幽灵。");
                return;
            }
            var items = _items.Where(DanLibrarySong.IsCandidate).Where(item => _ghosts.ContainsKey(item.ScoreKey) && Matches(item)).ToArray();
            _info.text = items.Length == 0 ? L.T("没有符合搜索条件的幽灵。")
                : last?.GhostReplay == null ? L.N("{0} 张谱面有个人最佳幽灵。", "{0} 张谱面有个人最佳幽灵。", items.Length)
                : last.Title + "  ·  " + GhostReplayStore.DescribeChallenge(last, "  ·  ");
            BindPages(items.Length);
            for (int row = 0; row < _rows.Length && _page * PAGE_ROWS + row < items.Length; row++)
            {
                var item = items[_page * PAGE_ROWS + row];
                var replay = _ghosts[item.ScoreKey];
                _rows[row].Bind(LibraryModel.BuildTitle(item), L.T("Lv.{0}  ·  最佳 {1}",
                    item.Entry.Manifest.playLevel, replay.FinalScore.ToString("N0", CultureInfo.InvariantCulture)),
                    L.T("挑战自己"), () => PlayGhost(item, replay),
                    L.T("复制最佳"), () => Copy(GhostReplayStore.Export(replay), L.T("个人最佳幽灵已复制。")));
            }
        }

        private async void ChallengeOldSelf(SongPackageItem item)
        {
            if (_operation != null) return;
            try
            {
                var replay = await GhostReplayStore.ReadBest(item.ScoreKey);
                if (!IsOpen || _tab != FOOTPRINT) return;
                if (replay?.Matches(item.ScoreKey, PlaySessionContext.RULES_VERSION) == true) PlayGhost(item, replay);
                else Launch((token, status) => StartChart(item, token, status));
            }
            catch (Exception error) { if (IsOpen) ShowError(error); }
        }

        private void ImportGhost()
        {
            if (_operation != null) return;
            try
            {
                var replay = GhostReplayStore.Import(GUIUtility.systemCopyBuffer);
                if (replay.RulesVersion != PlaySessionContext.RULES_VERSION) throw new FormatException(L.T("幽灵使用了不同的计分规则。"));
                var item = _items.FirstOrDefault(value => DanLibrarySong.IsCandidate(value) && replay.Matches(value.ScoreKey, PlaySessionContext.RULES_VERSION));
                if (item == null) throw new FormatException(L.T("请先导入这份幽灵对应的谱面版本。"));
                PlayGhost(item, replay);
            }
            catch (Exception error) { ShowError(error); }
        }

        private void PlayGhost(SongPackageItem item, GhostReplay ghost) =>
            Launch((token, status) => StartChart(item, token, status, ghost: ghost));

        private void BindPatternButtons()
        {
            int offset = (int)_pattern / 4 * 4;
            _commands[4].Bind(offset == 0 ? L.T("进阶手法") : offset == 4 ? L.T("分区与尾杀") : L.T("基础手法"), () =>
            {
                _pattern = (ChartPattern)((offset + 4) % _patternNames.Length);
                _page = 0;
                Refresh();
            });
            for (int i = 0; i < 4; i++)
            {
                ChartPattern filter = (ChartPattern)(offset + i);
                _commands[i].Bind(L.T(_patternNames[offset + i]), () =>
                {
                    _pattern = filter;
                    _page = 0;
                    Refresh();
                }, _pattern == filter);
            }
        }

        private void BindPatterns()
        {
            if (_specialty is { } specialty)
            {
                BindRelatedPractice(specialty.Result, specialty.Section);
                return;
            }
            _info.text = _scan == null ? L.T("按谱面结构排序。每遍练习在过场后留出约 1.5 秒准备时间。") : L.T("正在分析已安装谱面…");
            BindPatternButtons();
            var charts = _charts.Where(chart => Matches(chart.Item) && chart.Patterns.PracticeClip(_pattern).HasValue)
                .OrderByDescending(chart => chart.Patterns.Rank(_pattern))
                .ThenBy(chart => LibraryModel.BuildTitle(chart.Item), StringComparer.CurrentCultureIgnoreCase).ToArray();
            BindPages(charts.Length);
            for (int row = 0; row < _rows.Length && _page * PAGE_ROWS + row < charts.Length; row++)
            {
                AtlasChart chart = charts[_page * PAGE_ROWS + row];
                ChartPatterns stats = chart.Patterns;
                var range = stats.PracticeClip(_pattern).Value;
                string name = _patternNames[(int)_pattern];
                string rank = _pattern is >= ChartPattern.Jacks and <= ChartPattern.Endurance
                    ? L.T("连续 {0} 键", stats.Rank(_pattern).ToString("0", CultureInfo.InvariantCulture))
                    : L.T("8 秒峰值 {0}", stats.Rank(_pattern).ToString("0", CultureInfo.InvariantCulture));
                string summary = L.T("Lv.{0}  ·  {1}  ·  {2}",
                    chart.Item.Entry.Manifest.playLevel, PracticeForm.Range(range.Start, range.End), rank);
                _rows[row].Bind(LibraryModel.BuildTitle(chart.Item), summary, L.T("试听"), () => _preview(chart.Item,
                    range.Start + chart.AudioOffset, range.End + chart.AudioOffset), L.T("练这段"),
                    () => PracticeSegment(chart, range, name), L.T("存剪辑"), () => SaveSegment(chart, range, name));
            }
            if (_scan == null && charts.Length == 0) _info.text = L.T("当前曲库没有符合筛选的可分析谱面。");
        }

        private void BindRelatedPractice(PlayResult original, MistakeSection section)
        {
            BindPatternButtons();
            _info.text = _scan != null ? L.T("跨曲专项练习 · 正在分析曲库…") : L.T("跨曲专项练习 · 选择手法");
            string originRange = PracticeForm.Range(section.Start, section.End);
            _rows[0].Bind(original.Title, L.T("原难段  ·  ") + originRange, L.T("练原段"),
                () => Launch((token, status) => StartReviewedPractice(original.PackageDirectory, original.ConstantScroll,
                    LibraryModes.MistakePractice(original, section), token, status)), null, null);
            if (AtlasChartIndex.FindPracticeMatch(_charts, original, _pattern) is not { } match)
            {
                if (_scan == null) _info.text = L.T("曲库中暂时没有另一张符合所选手法的谱面。");
                return;
            }
            var item = match.Chart.Item;
            string title = LibraryModel.BuildTitle(item);
            _rows[1].Bind(title,
                L.T("同类片段  ·  Lv.{0}  ·  {1}", item.Entry.Manifest.playLevel, PracticeForm.Range(match.From, match.To)),
                L.T("试听"), () => _preview?.Invoke(item, match.From + match.Chart.AudioOffset, match.To + match.Chart.AudioOffset),
                L.T("练同类段"), () => Launch((token, status) => StartReviewedPractice(item.Entry.RootDirectory, original.ConstantScroll,
                    LibraryModes.RelatedPractice(original, section, item.ScoreKey, title, match.From, match.To), token, status)));
        }

        private static UniTask<PlayStartResult> StartReviewedPractice(string directory, bool constantScroll,
            PracticePlan plan, CancellationToken token, Action<string> status) =>
            PlayService.Instance.StartAsync(new PlayRequest(directory, false, SceneManager.Scene.Library)
            {
                ConstantScroll = constantScroll,
                Practice = plan
            }, token, status);

        private void BindFootprint()
        {
            try
            {
                DateTime today = AtlasFootprintView.GameToday;
                if (_calendar?.Today != today) LoadFootprints(today);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                _footprints.Hide();
                ShowError(error);
                return;
            }
            PlayCalendar calendar = _calendar;
            _footprints.Show(calendar, _dailyCompleted);
            if (_dailyChart != null)
            {
                string title = L.T("每日一谱 · {0}", LibraryModel.BuildTitle(_dailyChart));
                string status = _dailyCompleted ? L.T("今日已完成") : L.T("今日待打");
                _dailyRow.Bind(title, L.T("Lv.{0}  ·  {1}", _dailyChart.Entry.Manifest.playLevel, status),
                    null, null, null, null, _dailyCompleted ? L.T("再打一次") : L.T("打今日谱"), PlayDailyChart);
            }
            bool playedToday = calendar.CountAt(calendar.TodayIndex) > 0;
            if (calendar.CurrentStreak == 0) _info.text = L.T("打一局就点亮今天的格子。");
            else
            {
                string streak = L.N("已连续打歌 {0} 天", "已连续打歌 {0} 天", calendar.CurrentStreak);
                _info.text = playedToday ? L.T("{0}，今天也来过了。", streak) : L.T("{0}，今天再打一局就能延续。", streak);
            }
            _commands[0].Bind(L.T("复制足迹"), () => Copy(calendar.Share(), L.T("打歌足迹已复制。")));
            for (int row = 0; row < _revisitRows.Length && row < _revisit.Count; row++)
            {
                RevisitPick pick = _revisit[row];
                var item = _items.FirstOrDefault(value => value.ScoreKey == pick.ScoreKey);
                if (item?.Entry == null) continue;
                string level = L.T("Lv.{0}  ·  ", item.Entry.Manifest.playLevel);
                if (pick.DaysAway is int days)
                    _revisitRows[row].Bind(LibraryModel.BuildTitle(item), level + L.N("{0} 天没打", "{0} 天没打", days) +
                        L.T("  ·  最佳 {0}", pick.BestScore.ToString("N0", CultureInfo.InvariantCulture)),
                        L.T("开打"), () => Launch((token, status) => StartChart(item, token, status)),
                        L.T("挑战旧我"), () => ChallengeOldSelf(item));
                else
                    _revisitRows[row].Bind(LibraryModel.BuildTitle(item), level + L.T("还没打过"),
                        L.T("开打"), () => Launch((token, status) => StartChart(item, token, status)), null, null);
            }
            if (_revisit.Count == 0)
                _message.text = _items.Any(DanLibrarySong.IsCandidate) ? L.T("曲库里的谱面最近都打过了。") : L.T("曲库里还没有可游玩的谱面。");
        }

        private void LoadFootprints(DateTime today)
        {
            var plays = AtlasFootprintView.ReadPlays(PlayerProfileStore.Local.ReadHistory(0, int.MaxValue)).ToArray();
            var playable = _items.Where(DanLibrarySong.IsCandidate).ToArray();
            var keys = playable.Select(item => item.ScoreKey);
            var daily = PlayCalendar.DailyChart(plays, keys, today);
            _dailyChart = playable.Where(item => item.ScoreKey == daily.ScoreKey)
                .OrderBy(item => item.Entry.RootDirectory, StringComparer.Ordinal).FirstOrDefault();
            _dailyCompleted = daily.PlayedToday;
            _calendar = PlayCalendar.Build(plays.Select(play => play.Day), today);
            _revisit = PlayCalendar.Revisit(plays, keys, today, _revisitRows.Length);
        }

        private void PlayDailyChart()
        {
            if (_calendar.Today != AtlasFootprintView.GameToday)
            {
                Refresh();
                _message.text = L.T("每日一谱已刷新。");
                return;
            }
            var item = _dailyChart;
            Launch((token, status) => StartChart(item, token, status));
        }

        private static PracticeTemplate SegmentTemplate(string name) => PracticeForm.ReadSequence(name, "0.8x, 1x");

        private void PracticeSegment(AtlasChart chart, (double Start, double End) range, string name)
        {
            var plan = LibraryModes.Clip(range.Start, range.End, SegmentTemplate(name), useLeadIn: true);
            Launch((token, status) => StartChart(chart.Item, token, status, plan));
        }

        private void SaveSegment(AtlasChart chart, (double Start, double End) range, string name)
        {
            try
            {
                PracticeClipStore.Shared.Save(new PracticeClip
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ChartKey = ClipsScreen.ChartKeyOf(chart.Item),
                    Song = LibraryModel.BuildTitle(chart.Item),
                    From = range.Start,
                    To = range.End,
                    Template = SegmentTemplate(name),
                    UseClipLeadIn = true
                });
                _message.text = L.T("片段已保存到「剪辑」。");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                ShowError(error);
            }
        }

        private static UniTask<PlayStartResult> StartChart(SongPackageItem item, CancellationToken token, Action<string> status,
            PracticePlan practice = null, GhostReplay ghost = null) =>
            PlayService.Instance.StartAsync(new PlayRequest(item.Entry.RootDirectory, false, SceneManager.Scene.Library)
            {
                Practice = practice,
                Ghost = ghost
            }, token, status);

        private async void Launch(Func<CancellationToken, Action<string>, UniTask<PlayStartResult>> play)
        {
            if (_operation != null) return;
            var source = new CancellationTokenSource();
            _operation = source;
            _stopPreview?.Invoke();
            try
            {
                var result = await play(source.Token, message => { if (IsOpen) _message.text = message; });
                if (!result.Started && IsOpen) _message.text = result.Message;
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { if (IsOpen) ShowError(error); }
            finally
            {
                _operation = null;
                source.Dispose();
            }
        }

        private bool Matches(SongPackageItem item) => _searchText.Length == 0
            || LibraryModel.BuildTitle(item).IndexOf(_searchText, StringComparison.OrdinalIgnoreCase) >= 0
            || (item.Entry.Manifest.userName ?? string.Empty).IndexOf(_searchText, StringComparison.OrdinalIgnoreCase) >= 0;

        private void BindPages(int count)
        {
            _page = Math.Clamp(_page, 0, Math.Max(0, (count - 1) / PAGE_ROWS));
            _previous.gameObject.SetActive(_page > 0);
            _next.gameObject.SetActive((_page + 1) * PAGE_ROWS < count);
        }

        private void ShowError(Exception error) =>
            _message.text = error is JsonException or ArgumentException or OverflowException
                ? L.T("剪贴板中的记录格式无效。") : error.Message;

        private void Copy(string text, string notice)
        {
            ClipboardImport.Copy(text);
            _message.text = notice;
        }

        internal void Close()
        {
            if (!IsOpen) return;
            if (_dj != null)
            {
                _dj.Closed -= Close;
                if (_dj.isActiveAndEnabled) _dj.Close();
                _dj = null;
            }
            _scan?.Cancel();
            _scan = null;
            _ghostScan?.Cancel();
            _operation?.Cancel();
            _footprints.Hide();
            _root.gameObject.SetActive(false);
            var exit = _djExit;
            _djExit = null;
            (exit ?? _resumePreview)?.Invoke();
        }

        public void Dispose()
        {
            _scan?.Cancel();
            _scan = null;
            _ghostScan?.Cancel();
            _operation?.Cancel();
            _footprints.Dispose();
        }

        private static void PlaceTopRight(RectTransform rect, float right, float top, float width, float height) =>
            LibraryWidgets.Place(rect, Vector2.one, Vector2.one, new Vector2(-right, -top), new Vector2(width, height));

        private sealed class AtlasAction
        {
            private readonly Button _button;
            private readonly TextMeshProUGUI _text;
            private Action _click;

            internal AtlasAction(Transform parent)
            {
                _button = LibraryWidgets.PillButton("Action", parent, string.Empty, () => _click?.Invoke(), 130, 48,
                    LibraryTheme.Colors.ControlActive, LibraryTheme.Colors.TextPrimary);
                _text = _button.GetComponentInChildren<TextMeshProUGUI>();
            }

            internal RectTransform Rect => (RectTransform)_button.transform;

            internal void Bind(string label, Action click, bool selected = false)
            {
                _click = click;
                _text.text = label ?? string.Empty;
                _button.interactable = !selected;
                _button.gameObject.SetActive(click != null);
            }
        }

        private sealed class AtlasRow
        {
            private readonly Image _body;
            private readonly TextMeshProUGUI _title;
            private readonly TextMeshProUGUI _detail;
            private readonly AtlasAction _first;
            private readonly AtlasAction _second;
            private readonly AtlasAction _third;

            internal AtlasRow(Transform parent, float top, float left = 36f)
            {
                _body = LibraryWidgets.Panel("ChartOption", parent, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
                LibraryWidgets.TopStrip(_body.rectTransform, left, 36, top, 76);
                _title = LibraryWidgets.Label("Title", _body.transform, string.Empty, 25,
                    LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
                _detail = LibraryWidgets.Label("Details", _body.transform, string.Empty, 20, LibraryTheme.Colors.TextSecondary);
                LibraryWidgets.TopStrip(_title.rectTransform, 20, 475, 6, 33);
                LibraryWidgets.TopStrip(_detail.rectTransform, 20, 475, 40, 29);
                _first = new AtlasAction(_body.transform);
                _second = new AtlasAction(_body.transform);
                _third = new AtlasAction(_body.transform);
                PlaceTopRight(_first.Rect, 314, 14, 142, 48);
                PlaceTopRight(_second.Rect, 164, 14, 142, 48);
                PlaceTopRight(_third.Rect, 14, 14, 142, 48);
            }

            internal void Hide() => _body.gameObject.SetActive(false);

            internal void Bind(string title, string details, string first, Action onFirst, string second, Action onSecond,
                string third = null, Action onThird = null)
            {
                _body.gameObject.SetActive(true);
                _title.text = title;
                _detail.text = details;
                _first.Bind(first, onFirst);
                _second.Bind(second, onSecond);
                _third.Bind(third, onThird);
            }
        }
    }
}
