using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using LitMotion;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Diagnostics;
using OpenSekai.Shared.Localization;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Remembers which course the 段位 page started, so the library scene that loads when the
    /// course ends opens the page on its result, once.
    /// </summary>
    internal static class DanResultHandoff
    {
        private static string _definitionId;

        internal static void Await(string definitionId) => _definitionId = definitionId;

        internal static void Forget() => _definitionId = null;

        /// <summary>True (and forgotten) when <paramref name="service"/> just ended the course the page started.</summary>
        internal static bool TakeFinished(DanChallengeService service)
        {
            if (_definitionId == null || service?.Definition == null || service.Attempt == null) return false;
            if (service.Phase != DanPhase.Finished && service.Phase != DanPhase.Error) return false;
            if (!string.Equals(service.Definition.Id, _definitionId, StringComparison.Ordinal)) return false;
            _definitionId = null;
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => _definitionId = null;
    }

    /// <summary>
    /// The 段位 part: the player's saved courses on the left, the chosen one on the right (its plate,
    /// songs, damage table and recent attempts), with 开始挑战, 复制分享, 编辑 and 佩戴. 新建段位 opens
    /// the maker, 粘贴段位 reads a shared text. Starting checks every song first, then hands the first
    /// one to the live scene; the course overlay carries the rest, and the library scene that loads
    /// afterwards opens this page on the result. Like the other parts it builds its own camera and
    /// canvas in the Library scene. Every read and write goes through <see cref="PlayerProfileStore"/>
    /// and <see cref="DanChallengeService"/> on the main thread.
    /// </summary>
    public sealed class DanScreen : HomePageScreen
    {
        private readonly List<DanRecord> _records = new List<DanRecord>();
        private readonly Dictionary<string, DanSongInfo> _songs = new Dictionary<string, DanSongInfo>(StringComparer.Ordinal);
        private PlayerProfileStore _store;
        private Camera _camera;
        private GameObject _canvasRoot;
        private GraphicRaycaster _raycaster;
        private Image _glow;
        private Image _curtain;
        private MotionHandle _curtainMotion;
        private UiToast _toast;
        private LibrarySettingsPanel _settings;
        private DanEditorPanel _editor;
        private DanSharePanel _share;
        private DanPreparePanel _prepare;
        private SonolusHashMismatchPanel _mismatch;
        private DanDeletePanel _delete;
        private DanResultPage _result;
        private CancellationTokenSource _starting;
        private DanDefinition _startingDefinition;
        private bool _presented;
        private Task _songLookups;
        private BindAheadState _boundAhead;
        private IEnumerator<object> _bindAhead;

        /// <summary>The back button (and back with nothing open): leave the part.</summary>
        internal event Action BackRequested;

        internal bool IsPresented => _presented;

        /// <summary>True from 开始挑战 until the first song is handed over, or the start fails or is cancelled.</summary>
        internal bool IsStarting => _starting != null;

        /// <summary>The store the page reads and edits; the local profile unless a tool swapped in another.</summary>
        internal PlayerProfileStore Store
        {
            get => _store ?? PlayerProfileStore.Local;
            set => _store = value;
        }

        internal DanView View { get; private set; }

        internal RectTransform ModalLayer { get; private set; }

        internal IReadOnlyList<DanRecord> Records => _records;

        /// <summary>The course on the right; null when there are none.</summary>
        internal DanRecord Selected { get; private set; }

        internal string LoadError { get; private set; }

        internal DanResultPage Result => _result;

        internal DanEditorPanel Editor => _editor;

        internal DanSharePanel Share => _share;

        internal DanPreparePanel Prepare => _prepare;

        internal static DanScreen Create(bool deferBuild = false)
        {
            var host = new GameObject("DanScreen");
            DanScreen screen = host.AddComponent<DanScreen>();
            screen.BeginLayout(screen.Build(), deferBuild);
            if (ServerChartDownloads.Current != null) ServerChartDownloads.Current.Imported += screen.OnWebChartImported;
            return screen;
        }

        /// <summary>
        /// The award ceremony's ring is an 802-pixel texture; drawn in its build step it took most of a
        /// frame, so it is drawn on a worker thread before the build starts.
        /// </summary>
        internal override LibraryShapes.RoundPreload ShapesForEntry()
        {
            var shapes = new LibraryShapes.RoundPreload();
            shapes.Add(DanAwardCeremony.RING_RADIUS, DanAwardCeremony.RING_THICKNESS);
            return shapes;
        }

        internal override bool PrepareContent(Vector2 canvasSize, double deadline)
        {
            bool built = base.PrepareContent(canvasSize, deadline);
            if (!built) return false;
            _songLookups ??= WarmSongLookups();
            if (_songLookups.IsCompleted) BindAheadStep();
            return true;
        }

        /// <summary>
        /// Telling whether a course's library songs are installed means hashing their audio. The
        /// home prepares this page before it is opened, which is when that is done, in the
        /// background, so that opening it does not wait for the files.
        /// </summary>
        private Task WarmSongLookups()
        {
            try
            {
                var links = new List<string>();
                foreach (DanDefinition definition in Store.ReadDanDefinitions()) links.AddRange(definition.Songs);
                return DanLibrarySong.WarmAudioHashes(links, SongPackageManager.Shared);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is InvalidDataException || exception is FormatException)
            {
                // Opening the page reads the same files and is where a failure is reported.
                return Task.CompletedTask;
            }
        }

        /// <summary>
        /// Draws the courses once while the page is still hidden, a step per call (<see cref="DanView.BindAhead"/>).
        /// Opening the page reads and binds them again, but finds the rows, the song lines and their first
        /// layout already made, which was most of its first frame.
        /// </summary>
        private void BindAheadStep()
        {
            if (_boundAhead == BindAheadState.Done) return;
            using (FrameSpans.Measure("dan.ahead"))
            {
                if (_boundAhead == BindAheadState.NotStarted)
                {
                    ReadRecords();
                    _bindAhead = View.BindAhead();
                    _boundAhead = BindAheadState.Running;
                    return;
                }

                if (_bindAhead.MoveNext()) return;
            }

            _bindAhead.Dispose();
            _bindAhead = null;
            _boundAhead = BindAheadState.Done;
        }

        protected override bool IsDrawnAhead => _boundAhead == BindAheadState.Done;

        private enum BindAheadState
        {
            NotStarted,
            Running,
            Done
        }

        // ---------------------------------------------------------------- presentation

        internal override void SetPresented(bool presented, bool animate)
        {
            FinishBuild();
            _presented = presented;
            _curtainMotion.TryCancel();
            _curtainMotion = default;
            _curtain.gameObject.SetActive(false);
            _camera.enabled = presented;
            _raycaster.enabled = presented;
            if (!presented)
            {
                _starting?.Cancel();
                _settings?.Hide();
                _editor.Close();
                _share.Cancelled = null;
                _share.Close();
                _delete.Close();
                if (!IsStarting) _prepare.Hide();
                _result.Hide();
                _toast.Hide();
            }
            // The camera, not the canvas: once shown or drawn ahead the canvas stays on (12.1).
            ShowCanvas(presented);
            if (!presented) return;
            // Opening binds everything below; a draw ahead that had not finished has nothing left to do.
            _bindAhead?.Dispose();
            _bindAhead = null;
            _boundAhead = BindAheadState.Done;
            Reload();
            if (!animate) return;
            _curtain.gameObject.SetActive(true);
            _curtain.transform.SetAsLastSibling();
            _curtainMotion = LMotion.Create(1f, 0f, LibraryTheme.Motion.SLOW)
                .WithEase(LibraryTheme.Motion.FADE_EASE)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() => _curtain.gameObject.SetActive(false))
                .Bind(alpha => _curtain.color = WithAlpha(LibraryTheme.Colors.Ground, alpha));
            View.PlayEnter();
        }

        internal void PlayExit(Action onCovered)
        {
            if (!_presented)
            {
                onCovered?.Invoke();
                return;
            }

            _curtainMotion.TryCancel();
            _curtain.gameObject.SetActive(true);
            _curtain.transform.SetAsLastSibling();
            _curtain.raycastTarget = true;
            _curtainMotion = LMotion.Create(0f, 1f, LibraryTheme.Motion.STANDARD)
                .WithEase(LibraryTheme.Motion.EXIT_EASE)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() =>
                {
                    _curtainMotion = default;
                    onCovered?.Invoke();
                })
                .Bind(alpha => _curtain.color = WithAlpha(LibraryTheme.Colors.Ground, alpha));
        }

        /// <summary>The Android back key: cancels a start, closes what is open. False with nothing open.</summary>
        internal bool TryHandleBack()
        {
            if (_curtainMotion.IsActive()) return true;
            if (_mismatch?.IsOpen == true)
            {
                _mismatch.Decline();
                return true;
            }

            if (_starting != null)
            {
                _starting.Cancel();
                return true;
            }

            if (_prepare.IsOpen)
            {
                _prepare.Hide();
                UiSound.Play(UiCue.Close);
                return true;
            }

            if (_editor.IsOpen)
            {
                UiSound.Play(_editor.Back());
                return true;
            }

            if (_share.IsOpen)
            {
                _share.Close();
                UiSound.Play(UiCue.Close);
                return true;
            }

            if (_delete.IsOpen)
            {
                _delete.Close();
                UiSound.Play(UiCue.Close);
                return true;
            }

            if (_settings != null && _settings.IsOpen)
            {
                _settings.Back();
                return true;
            }

            if (_result.IsOpen)
            {
                if (!_result.TryHandleBack()) CloseResult();
                return true;
            }

            return false;
        }

        internal void Back()
        {
            // The arrow goes back the same way as the back key: a panel open on the result page first.
            if (_result.IsOpen)
            {
                if (!_result.TryHandleBack()) CloseResult();
                return;
            }

            BackRequested?.Invoke();
        }

        internal void OpenSettings()
        {
            if (_settings == null) _settings = LibrarySettingsPanel.Create(ModalLayer, null);
            _settings.transform.SetAsLastSibling();
            _settings.Show();
        }

        internal void ShowToast(string message) => _toast.Show(message, 2.8f);

        private void OnWebChartImported()
        {
            if (!_presented) return;
            _songs.Clear();
            View.Bind();
            DanRecord record = Find(_startingDefinition?.Id);
            if (_prepare.IsOpen && record != null) _prepare.RefreshSongs(SongsOf(record));
        }

        // ---------------------------------------------------------------- data

        internal void Reload()
        {
            ReadRecords();
            View.Bind();
        }

        /// <summary>Reads the courses, their attempts and plates, and picks the chosen one again.</summary>
        private void ReadRecords()
        {
            string selected = Selected?.Definition.Id;
            _records.Clear();
            _songs.Clear();
            FrameSpans.Scope reading = FrameSpans.Measure("dan.read");
            try
            {
                IReadOnlyList<DanDefinition> definitions = Store.ReadDanDefinitions();
                IReadOnlyList<DanAttempt> history = Store.ReadDanHistory();
                var medals = Store.ReadDanMedalKeys();
                var earned = new HashSet<string>(medals.Earned, StringComparer.Ordinal);
                var attempts = new Dictionary<string, List<DanAttempt>>(StringComparer.Ordinal);
                foreach (DanAttempt attempt in history)
                {
                    if (!attempts.TryGetValue(attempt.DefinitionId, out List<DanAttempt> list))
                    {
                        attempts[attempt.DefinitionId] = list = new List<DanAttempt>();
                    }

                    list.Add(attempt);
                }

                // Newest saved first: the store keeps the order courses were saved in.
                for (int i = definitions.Count - 1; i >= 0; i--)
                {
                    DanDefinition definition = definitions[i];
                    attempts.TryGetValue(definition.Id, out List<DanAttempt> list);
                    bool passed = earned.Contains(definition.Id);
                    _records.Add(new DanRecord(definition, (IReadOnlyList<DanAttempt>)list ?? Array.Empty<DanAttempt>(),
                        passed, passed && medals.Worn.Contains(Medal.DanKey(definition.Id))));
                }

                LoadError = null;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Dan] Could not read the courses: " + exception);
                LoadError = exception is InvalidDataException ? L.T("段位数据无法识别，请检查运行日志") : L.T("段位读取失败，请稍后重试");
            }

            reading.Dispose();
            Selected = Find(selected) ?? (_records.Count > 0 ? _records[0] : null);
            UpdateGlow();
        }

        internal void Select(DanRecord record)
        {
            if (record == null || record == Selected) return;
            Selected = record;
            UiSound.Play(UiCue.Select);
            UpdateGlow();
            View.BindSelection();
        }

        internal void Select(string definitionId)
        {
            DanRecord record = Find(definitionId);
            if (record == null) return;
            Selected = record;
            UpdateGlow();
            View.Bind();
        }

        /// <summary>The songs of <paramref name="record"/>'s course, each with what the device and its attempts know.</summary>
        internal IReadOnlyList<DanSongInfo> SongsOf(DanRecord record)
        {
            var songs = new List<DanSongInfo>();
            if (record == null) return songs;
            IReadOnlyList<string> links = record.Definition.Songs;
            for (int i = 0; i < links.Count; i++)
            {
                if (!_songs.TryGetValue(links[i], out DanSongInfo info))
                {
                    info = DanSongInfo.Resolve(links[i], SavedTitle(record, i));
                    _songs[links[i]] = info;
                }

                songs.Add(info);
            }

            return songs;
        }

        private static string SavedTitle(DanRecord record, int index)
        {
            foreach (DanAttempt attempt in record.Attempts)
            {
                if (index < attempt.Songs.Count) return attempt.Songs[index].Title;
            }

            return null;
        }

        private DanRecord Find(string id)
        {
            if (id == null) return null;
            foreach (DanRecord record in _records)
            {
                if (string.Equals(record.Definition.Id, id, StringComparison.Ordinal)) return record;
            }

            return null;
        }

        private void UpdateGlow()
        {
            Color32 tint = Selected != null ? DanStyles.ParseColor(Selected.Definition.Color) : HomeTheme.Colors.Violet;
            _glow.color = HomeTheme.Colors.WithAlpha(tint, 40);
        }

        // ---------------------------------------------------------------- making and sharing

        internal void OpenCreate()
        {
            if (IsStarting) return;
            _editor.Open(null);
        }

        internal void OpenEdit()
        {
            if (IsStarting || Selected == null) return;
            _editor.Open(Selected.Definition);
        }

        /// <param name="cancelled">Run if the card closes without saving.</param>
        internal void OpenPaste(string text = null, Action cancelled = null)
        {
            if (IsStarting) return;
            _share.Open(text);
            _share.Cancelled = cancelled;
        }

        /// <summary>True while a challenge is starting or a card is open over the page.</summary>
        internal bool HasOpenCard => IsStarting || _prepare.IsOpen || _editor.IsOpen || _share.IsOpen || _delete.IsOpen
            || (_settings != null && _settings.IsOpen) || _result.IsOpen;

        internal void CopyShare()
        {
            if (Selected == null) return;
            ClipboardImport.Copy(Selected.Definition.ShareText);
            UiSound.Play(UiCue.Success);
            ShowToast(L.T("已复制分享文本。好友可在「段位 → 粘贴段位」打开并挑战同一套段位"));
        }

        private bool SaveEdited(DanDefinition original, DanDefinition definition)
        {
            if (!Save(definition)) return false;
            UiSound.Play(UiCue.Success);
            ShowToast(original == null ? L.T("已保存「{0}」", definition.Label)
                : L.T("已另存为新的段位，原段位与它的记录都保留"));
            return true;
        }

        private void SaveShared(DanDefinition definition)
        {
            if (!Save(definition)) return;
            UiSound.Play(UiCue.Success);
            ShowToast(L.T("已保存「{0}」，可以开始挑战了", definition.Label));
        }

        private void ShowShared(DanDefinition definition)
        {
            Select(definition.Id);
            ShowToast(L.T("这个段位已在本机"));
        }

        private bool Save(DanDefinition definition)
        {
            try
            {
                Store.SaveDanDefinition(definition);
            }
            catch (InvalidOperationException)
            {
                UiSound.Play(UiCue.Blocked);
                ShowToast(L.T("备份正在进行，完成后再保存段位"));
                return false;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Debug.LogWarning("[Dan] Could not save a course: " + exception.Message);
                UiSound.Play(UiCue.Error);
                ShowToast(L.T("段位保存失败，请重试"));
                return false;
            }

            Reload();
            Select(definition.Id);
            return true;
        }

        private bool IsSaved(DanDefinition definition) => Find(definition.Id) != null;

        // ---------------------------------------------------------------- deleting

        /// <summary>删除 on the chosen course: asks first, saying what goes with it.</summary>
        internal void RequestDelete()
        {
            DanRecord record = Selected;
            if (record == null) return;
            DanChallengeService service = DanChallengeService.Local;
            bool running = service.Phase == DanPhase.Preparing || service.Phase == DanPhase.StartingSong
                || service.Phase == DanPhase.Playing || service.Phase == DanPhase.BetweenSongs;
            if (IsStarting || running && string.Equals(service.Definition?.Id, record.Definition.Id, StringComparison.Ordinal))
            {
                UiSound.Play(UiCue.Blocked);
                ShowToast(L.T("这个段位正在挑战，结束后再删除"));
                return;
            }

            _delete.Show(record, () => DeleteCourse(record.Definition));
        }

        private void DeleteCourse(DanDefinition definition)
        {
            int index = _records.FindIndex(r => string.Equals(r.Definition.Id, definition.Id, StringComparison.Ordinal));
            try
            {
                Store.DeleteDanDefinition(definition.Id);
            }
            catch (InvalidOperationException)
            {
                UiSound.Play(UiCue.Blocked);
                ShowToast(L.T("备份正在进行，完成后再删除段位"));
                return;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Debug.LogWarning("[Dan] Could not delete a course: " + exception.Message);
                UiSound.Play(UiCue.Error);
                ShowToast(L.T("删除失败：文件无法写入"));
                return;
            }

            Reload();
            // The course that took its place in the list, or the one above when it was the last.
            if (_records.Count > 0) Select(_records[Mathf.Clamp(index, 0, _records.Count - 1)].Definition.Id);
            UiSound.Play(UiCue.Delete);
            ShowToast(L.T("已删除「{0}」", definition.Label));
        }

        // ---------------------------------------------------------------- wearing

        /// <summary>佩戴 / 卸下 on the chosen course: wears its plate, or takes it off when it is worn.</summary>
        internal void ToggleEquip()
        {
            if (Selected == null) return;
            if (!Selected.Earned)
            {
                UiSound.Play(UiCue.Blocked);
                ShowToast(L.T("通过这个段位后才能佩戴它的段位牌"));
                return;
            }

            string label = Selected.Definition.Label;
            bool wearing = !Selected.Equipped;
            if (SetWorn(Selected.Definition, wearing, out string replaced))
            {
                UiSound.Play(wearing ? UiCue.Success : UiCue.ToggleOff);
                ShowToast(!wearing ? L.T("已卸下段位牌") : L.T("已佩戴「{0}」", label) + Replaced(replaced));
            }
        }

        private bool EquipFromResult(DanDefinition definition)
        {
            if (!SetWorn(definition, true, out string replaced)) return false;
            ShowToast(L.T("已佩戴「{0}」", definition.Label) + (replaced != null ? Replaced(replaced) : L.T("，个人信息和首页会展示这块段位牌")));
            return true;
        }

        // L10N: Follows "已佩戴「…」" in the same toast; {0} names the medal that gave up its slot.
        private static string Replaced(string medal) => medal != null ? L.T("，换下了「{0}」", medal) : string.Empty;

        /// <summary>Wears a 段位's plate or takes it off; <paramref name="replaced"/> names the medal that gave up its slot.</summary>
        private bool SetWorn(DanDefinition definition, bool wear, out string replaced)
        {
            replaced = null;
            string key = Medal.DanKey(definition.Id);
            try
            {
                if (wear)
                {
                    IReadOnlyList<Medal> before = Store.Read().WornMedals;
                    Medal last = before[Store.WearMedal(key)];
                    if (last != null && !string.Equals(last.Key, key, StringComparison.Ordinal)) replaced = MedalCopy.Name(last);
                }
                else
                {
                    Store.RemoveMedal(key);
                }
            }
            catch (InvalidOperationException exception)
            {
                Debug.LogWarning("[Dan] Could not wear the medal: " + exception.Message);
                UiSound.Play(UiCue.Blocked);
                ShowToast(L.T("暂时无法佩戴，请稍后再试"));
                return false;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Debug.LogWarning("[Dan] Could not wear the medal: " + exception.Message);
                UiSound.Play(UiCue.Error);
                ShowToast(L.T("段位牌佩戴设置保存失败，请重试"));
                return false;
            }

            Reload();
            return true;
        }

        // ---------------------------------------------------------------- playing

        internal void StartSelected()
        {
            if (Selected != null) StartChallenge(Selected.Definition);
        }

        internal void StartChallenge(DanDefinition definition)
        {
            if (definition == null || IsStarting) return;
            DanChallengeService service = DanChallengeService.Local;
            if (service.Phase == DanPhase.Preparing || service.Phase == DanPhase.StartingSong
                || service.Phase == DanPhase.Playing || service.Phase == DanPhase.BetweenSongs)
            {
                UiSound.Play(UiCue.Blocked);
                ShowToast(L.T("已有一场挑战正在进行"));
                return;
            }

            UiSound.Play(UiCue.Start);
            _songs.Clear();
            _startingDefinition = definition;
            DanRecord record = Find(definition.Id);
            _prepare.Show(definition, record != null ? SongsOf(record) : SongsOf(new DanRecord(definition, Array.Empty<DanAttempt>(), false, false)));
            RunStartAsync(definition).Forget();
        }

        private void RetryStart()
        {
            if (_startingDefinition != null) StartChallenge(_startingDefinition);
        }

        private void CancelStart() => _starting?.Cancel();

        private UniTask<bool> ConfirmMismatchAsync(SonolusHashMismatch mismatch, CancellationToken token)
        {
            _mismatch ??= new SonolusHashMismatchPanel(ModalLayer);
            return _mismatch.AskAsync(mismatch, token);
        }

        private async UniTaskVoid RunStartAsync(DanDefinition definition)
        {
            var cancellation = new CancellationTokenSource();
            _starting = cancellation;
            DanChallengeService service = DanChallengeService.Local;
            service.Changed += OnServiceChanged;
            // Before the start: the library scene can begin unloading as soon as the first song is handed over.
            DanCourseOverlay.Ensure();
            DanResultHandoff.Await(definition.Id);
            bool started = false;
            try
            {
                PlayStartResult result = await service.StartAsync(definition, cancellation.Token, ConfirmMismatchAsync);
                started = result.Started;
                if (this == null || started) return;
                if (result.Status == PlayStartStatus.Cancelled)
                {
                    _prepare.Hide();
                    ShowToast(L.T("已取消挑战"));
                    Reload();
                    return;
                }

                UiSound.Play(UiCue.Error);
                _prepare.Apply(DanPhase.Error, Mathf.Max(1, service.SongNumber), result.Message ?? service.Error);
                Reload();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                if (this == null) return;
                UiSound.Play(UiCue.Error);
                _prepare.Apply(DanPhase.Error, Mathf.Max(1, service.SongNumber), L.T("开局失败，请检查运行日志。"));
            }
            finally
            {
                service.Changed -= OnServiceChanged;
                if (!started) DanResultHandoff.Forget();
                if (_starting == cancellation) _starting = null;
                cancellation.Dispose();
            }
        }

        private void OnServiceChanged()
        {
            DanChallengeService service = DanChallengeService.Local;
            if (this == null || !_prepare.IsOpen) return;
            if (service.Phase == DanPhase.Preparing || service.Phase == DanPhase.StartingSong || service.Phase == DanPhase.Playing)
            {
                _prepare.Apply(service.Phase, service.SongNumber, null);
            }
        }

        // ---------------------------------------------------------------- result

        /// <summary>Opens the result of the course <see cref="DanChallengeService.Local"/> just ended.</summary>
        internal void ShowCourseResult()
        {
            DanChallengeService service = DanChallengeService.Local;
            if (service.Definition == null || service.Attempt == null) return;
            Reload();
            Select(service.Definition.Id);
            DanRecord record = Find(service.Definition.Id);
            ShowResult(new DanResultModel(service.Definition, service.Attempt, service.NewlyAwarded, record?.Equipped == true,
                service.Phase != DanPhase.Error ? null
                    : service.SaveFailed ? L.T("成绩没能保存：{0}", service.Error) : L.T("后续曲目没能开始：{0}", service.Error),
                SongsOf(record ?? new DanRecord(service.Definition, Array.Empty<DanAttempt>(), false, false)),
                service.ReachedAchievementIds), true);
        }

        /// <param name="animate">False shows where the opening settles, for screenshots.</param>
        internal void ShowResult(DanResultModel model, bool animate)
        {
            _prepare.Hide();
            _result.Show(model, animate);
        }

        private void CloseResult()
        {
            _result.Hide();
            Reload();
            View.PlayEnter();
        }

        // ---------------------------------------------------------------- building

        private IEnumerator<object> Build()
        {
            _camera = CreateCamera();
            _camera.enabled = false;
            _camera.transform.SetParent(transform, false);
            _canvasRoot = new GameObject("DanCanvas", typeof(RectTransform));
            _canvasRoot.SetActive(false);
            _canvasRoot.transform.SetParent(transform, false);
            Canvas canvas = _canvasRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = _camera;
            canvas.planeDistance = 1f;
            canvas.sortingOrder = 10;
            CanvasScaler scaler = _canvasRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            _raycaster = _canvasRoot.AddComponent<GraphicRaycaster>();
            _raycaster.enabled = false;
            // Set up while inactive, so the scaler's OnEnable sees its settings and sizes the canvas now;
            // then active with the canvas off, so each piece pays for its first layout in the build step
            // that makes it and showing the page only switches the canvas on.
            _canvasRoot.SetActive(true);
            canvas.enabled = false;
            PageCanvas = canvas;

            var root = (RectTransform)_canvasRoot.transform;
            Image background = LibraryUi.CreateImage("Background", root, LibraryTheme.Colors.Ground);
            LibraryUi.Stretch(background.rectTransform);
            _glow = AddGlow(root, "GlowPlate", HomeTheme.Colors.Violet, 0.16f, new Vector2(0f, 1f), new Vector2(380f, -300f), 1700f);
            AddGlow(root, "GlowViolet", HomeTheme.Colors.Violet, 0.1f, new Vector2(1f, 0f), new Vector2(-320f, 160f), 1600f);
            AddGlow(root, "GlowRose", HomeTheme.Colors.Rose, 0.05f, new Vector2(0.65f, 1f), new Vector2(0f, 60f), 1100f);

            yield return null;
            View = new DanView(root, this, stepwise: true);
            while (View.Steps.MoveNext()) yield return null;
            yield return null;
            // The result page and the editor are each several frames' work: they build a piece per step.
            _result = new DanResultPage(root, CloseResult, StartChallenge, EquipFromResult, stepwise: true);
            while (_result.Steps.MoveNext()) yield return null;
            ModalLayer = LibraryUi.CreateRect("Modals", root);
            LibraryUi.Stretch(ModalLayer);
            yield return null;
            _editor = new DanEditorPanel(ModalLayer, SaveEdited, ShowToast, stepwise: true);
            while (_editor.Steps.MoveNext()) yield return null;
            yield return null;
            _share = new DanSharePanel(ModalLayer, IsSaved, SaveShared, ShowShared, stepwise: true);
            while (_share.Steps.MoveNext()) yield return null;
            yield return null;
            _delete = new DanDeletePanel(ModalLayer);
            yield return null;
            _prepare = new DanPreparePanel(ModalLayer, CancelStart, RetryStart, () =>
            {
                _prepare.Hide();
                UiSound.Play(UiCue.Close);
            }, stepwise: true);
            while (_prepare.Steps.MoveNext()) yield return null;
            yield return null;
            _toast = new UiToast(root, 48f, HomeTheme.Colors.Violet);

            _curtain = LibraryUi.CreateImage("Curtain", root, LibraryTheme.Colors.Ground);
            LibraryUi.Stretch(_curtain.rectTransform);
            _curtain.raycastTarget = true;
            _curtain.gameObject.SetActive(false);
        }

        private static Image AddGlow(RectTransform root, string name, Color32 tint, float alpha, Vector2 anchor, Vector2 position, float size)
        {
            Image glow = LibraryUi.CreateImage(name, root, new Color(tint.r / 255f, tint.g / 255f, tint.b / 255f, alpha));
            glow.sprite = LibraryShapes.Glow();
            glow.raycastTarget = false;
            LibraryWidgets.Place(glow.rectTransform, anchor, new Vector2(0.5f, 0.5f), position, new Vector2(size, size));
            return glow;
        }

        private static Color WithAlpha(Color32 color, float alpha)
        {
            Color value = color;
            value.a = alpha;
            return value;
        }

        private static Camera CreateCamera()
        {
            var cameraObject = new GameObject("DanScreenCamera", typeof(Camera));
            Camera camera = cameraObject.GetComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = LibraryTheme.Colors.Ground;
            camera.cullingMask = ~0;
            camera.depth = 105f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            return camera;
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            _curtainMotion.TryCancel();
            if (ServerChartDownloads.Current != null) ServerChartDownloads.Current.Imported -= OnWebChartImported;
            // A start that already handed the first song over keeps running; only a pending one is cancelled.
            _starting?.Cancel();
            _toast?.Dispose();
            View?.Dispose();
            _editor?.Dispose();
            _share?.Dispose();
            _prepare?.Dispose();
            _mismatch?.Dispose();
            _delete?.Dispose();
            _result?.Dispose();
            if (_camera != null) Destroy(_camera.gameObject);
        }
    }
}
