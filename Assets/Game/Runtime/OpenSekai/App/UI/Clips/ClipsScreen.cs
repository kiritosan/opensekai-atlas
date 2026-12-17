using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using LitMotion;
using Newtonsoft.Json;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Playback;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>What the 剪辑 editor holds: the chart, the range and the sequence as typed, and the saved clip it came from.</summary>
    internal sealed class ClipDraft
    {
        /// <summary>The saved clip being edited; null for one not saved yet.</summary>
        internal string ClipId;
        internal string ChartKey;
        internal string From = string.Empty;
        internal string To = string.Empty;
        internal string Sequence = "1x";
        internal string TemplateName = string.Empty;

        /// <summary>Set when the range was kept on the chart: the page saves the clip as it opens again.</summary>
        internal bool SaveOnReturn;
    }

    /// <summary>
    /// Remembers what the 剪辑 page had in its editor when it started a practice, so the library
    /// scene that loads when the practice ends opens the page again where the player left it, once.
    /// </summary>
    internal static class ClipsReturnHandoff
    {
        private static ClipDraft _draft;

        internal static void Await(ClipDraft draft) => _draft = draft;

        internal static void Forget() => _draft = null;

        /// <summary>The draft the page started a practice from, forgotten as it is taken; null when there is none.</summary>
        internal static ClipDraft Take()
        {
            ClipDraft draft = _draft;
            _draft = null;
            return draft;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => _draft = null;
    }

    /// <summary>
    /// The 剪辑 part: the saved clips grouped by song on the left; on the right the editor for the
    /// chosen clip (or a new one): the chart, the range, the practice sequence with the saved
    /// templates, and the two options a practice runs with. 开始练习 plays the editor's range under
    /// its sequence; the page opens again on the same clip when the practice ends. Like the other
    /// parts it builds its own camera and canvas in the Library scene.
    /// </summary>
    public sealed class ClipsScreen : HomePageScreen
    {
        /// <summary>The picker's empty list when the library has packages but no chart a clip can take.</summary>
        internal static string NoCandidates => L.T("曲库中没有可用于剪辑的谱面");

        private readonly List<PracticeClip> _records = new List<PracticeClip>();
        private IReadOnlyList<PracticeTemplate> _templates = Array.Empty<PracticeTemplate>();
        private IReadOnlyList<SongPackageItem> _items = Array.Empty<SongPackageItem>();
        private PlayService _playback;
        private Func<IReadOnlyList<SongPackageItem>> _loadItems;
        private PracticeClipStore _clipStore;
        private PracticeTemplateStore _templateStore;
        private Task<SavedClips> _entryRead;
        // Counts reloads, so a read that finishes after a newer reload is dropped.
        private int _reads;
        // What waits for the clips to be read: a draft coming back from practice.
        private Action _afterRead;
        private Task<SavedClips> _layoutRead;
        private IEnumerator<object> _entryWidgets;
        private bool _entryWidgetsReady;
        private Camera _camera;
        private GameObject _canvasRoot;
        private GraphicRaycaster _raycaster;
        private Image _curtain;
        private MotionHandle _curtainMotion;
        private UiToast _toast;
        private LibrarySettingsPanel _settings;
        private DanLibraryPicker _picker;
        private ClipDeletePanel _delete;
        private CancellationTokenSource _starting;
        private bool _presented;
        private bool _chosen;

        /// <summary>The back button (and back with nothing open): leave the part.</summary>
        internal event Action BackRequested;

        internal bool IsPresented => _presented;

        internal bool IsStarting => _starting != null;

        /// <summary>Where the clips are kept; the player's own file unless a tool swapped in another.</summary>
        internal PracticeClipStore ClipStore
        {
            get => _clipStore ?? PracticeClipStore.Shared;
            set => _clipStore = value;
        }

        /// <summary>Where the templates are kept; the player's own file unless a tool swapped in another.</summary>
        internal PracticeTemplateStore TemplateStore
        {
            get => _templateStore ?? PracticeTemplateStore.Shared;
            set => _templateStore = value;
        }

        internal ClipsView View { get; private set; }

        internal RectTransform ModalLayer { get; private set; }

        /// <summary>Saved clips, by song and then by where they start.</summary>
        internal IReadOnlyList<PracticeClip> Records => _records;

        internal IReadOnlyList<PracticeTemplate> Templates => _templates;

        /// <summary>The saved clip in the editor; null while it holds a new one.</summary>
        internal PracticeClip Selected { get; private set; }

        /// <summary>The chart in the editor; null before one is chosen, or when the library no longer has it.</summary>
        internal SongPackageItem Song { get; private set; }

        internal string LoadError { get; private set; }

        internal DanLibraryPicker Picker => _picker;

        internal static ClipsScreen Create(PlayService playback, Func<IReadOnlyList<SongPackageItem>> loadItems, bool deferBuild = false)
        {
            var host = new GameObject("ClipsScreen");
            ClipsScreen screen = host.AddComponent<ClipsScreen>();
            screen._playback = playback;
            screen._loadItems = loadItems;
            screen.BeginLayout(screen.Build(), deferBuild);
            return screen;
        }

        // ---------------------------------------------------------------- presentation

        internal override bool PrepareSelectedEntry(Vector2 canvasSize, double deadline)
        {
            _entryRead ??= ReadEntryAsync();
            return base.PrepareSelectedEntry(canvasSize, deadline) && _entryRead.IsCompleted;
        }

        private Task<SavedClips> ReadEntryAsync()
        {
            var clips = ClipStore;
            var templates = TemplateStore;
            return Task.Run(() => ReadSavedClips(clips, templates));
        }

        internal override bool PrepareContent(Vector2 canvasSize, double deadline)
        {
            if (!_entryWidgetsReady) _layoutRead ??= _entryRead ?? ReadEntryAsync();
            if (!base.PrepareContent(canvasSize, deadline)) return false;
            if (_entryWidgetsReady) return true;
            if (!_layoutRead.IsCompleted) return false;
            var saved = _layoutRead.GetAwaiter().GetResult();
            _entryWidgets ??= View.PrepareEntryWidgets(saved.Records).GetEnumerator();
            do
            {
                if (_entryWidgets.MoveNext()) continue;
                _entryWidgets.Dispose();
                _entryWidgets = null;
                _layoutRead = null;
                _entryWidgetsReady = true;
                break;
            } while (Time.realtimeSinceStartupAsDouble < deadline);
            return _entryWidgetsReady;
        }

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
                _picker.Close();
                _delete.Close();
                _toast.Hide();
            }
            // The camera, not the canvas: once shown or drawn ahead the canvas stays on (12.1).
            ShowCanvas(presented);
            if (!presented) return;
            // Read off the main thread; the page shows what it held until the read is in (X-G8).
            Task<SavedClips> read = _entryRead ?? ReadEntryAsync();
            _entryRead = null;
            if (read.IsCompleted) Reload(ResultOf(read));
            else ReloadWhenRead(read, ++_reads).Forget();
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
            if (_starting != null)
            {
                _starting.Cancel();
                return true;
            }

            if (_picker.IsOpen)
            {
                // Collapse for a dropdown list it closed, Close for the card.
                UiSound.Play(_picker.Back());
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

            return false;
        }

        internal void Back() => BackRequested?.Invoke();

        internal void OpenSettings()
        {
            if (_settings == null) _settings = LibrarySettingsPanel.Create(ModalLayer, null);
            _settings.transform.SetAsLastSibling();
            _settings.Show();
        }

        internal void ShowToast(string message) => _toast.Show(message, 2.6f);

        // ---------------------------------------------------------------- data

        /// <summary>Reads the clips, the templates and the library again, keeping what the editor holds.</summary>
        internal void Reload() => Reload(ReadSavedClips(ClipStore, TemplateStore));

        /// <summary>True while the page waits for its clips to be read.</summary>
        internal bool IsReading { get; private set; }

        private async UniTaskVoid ReloadWhenRead(Task<SavedClips> read, int version)
        {
            IsReading = true;
            bool destroyed = await UniTask.WaitUntil(() => read.IsCompleted, cancellationToken: destroyCancellationToken)
                .SuppressCancellationThrow();
            if (destroyed || version != _reads) return;
            IsReading = false;
            Reload(ResultOf(read));
        }

        /// <summary>A read that failed in a way <see cref="ReadSavedClips"/> did not expect still shows as a read error.</summary>
        private static SavedClips ResultOf(Task<SavedClips> read) =>
            read.IsFaulted ? new SavedClips { Error = read.Exception?.GetBaseException() } : read.GetAwaiter().GetResult();

        private sealed class SavedClips
        {
            internal PracticeClip[] Records = Array.Empty<PracticeClip>();
            internal IReadOnlyList<PracticeTemplate> Templates = Array.Empty<PracticeTemplate>();
            internal Exception Error;
        }

        private static SavedClips ReadSavedClips(PracticeClipStore clips, PracticeTemplateStore templates)
        {
            var saved = new SavedClips();
            try
            {
                saved.Records = clips.Load()
                    .OrderBy(clip => clip.Song, StringComparer.CurrentCulture)
                    .ThenBy(clip => clip.ChartKey, StringComparer.Ordinal)
                    .ThenBy(clip => clip.From).ToArray();
                saved.Templates = templates.Load();
            }
            catch (Exception exception) when (StorageError(exception))
            {
                saved.Error = exception;
            }
            return saved;
        }

        private void Reload(SavedClips saved)
        {
            _reads++;
            IsReading = false;
            _records.Clear();
            _records.AddRange(saved.Records);
            _templates = saved.Templates;
            LoadError = null;
            if (saved.Error != null)
            {
                Debug.LogWarning("[Clips] Could not read the clips: " + saved.Error);
                LoadError = saved.Error is IOException or UnauthorizedAccessException ? L.T("剪辑读取失败，请稍后重试") : L.T("剪辑数据无法识别，请检查运行日志");
            }

            try { _items = _loadItems?.Invoke() ?? Array.Empty<SongPackageItem>(); }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                _items = Array.Empty<SongPackageItem>();
            }

            // The first time in the editor opens on the first clip, or on a new one; afterwards it keeps what it holds.
            if (Selected != null) Selected = _records.FirstOrDefault(clip => clip.Id == Selected.Id);
            if (!_chosen)
            {
                _chosen = true;
                if (_records.Count > 0)
                {
                    Load(_records[0]);
                }
                else
                {
                    View.Bind();
                    View.ShowDraft(new ClipDraft());
                }

                return;
            }

            if (Song != null) Song = Find(ChartKeyOf(Song)) ?? Song;
            View.Bind();
            Action after = _afterRead;
            _afterRead = null;
            after?.Invoke();
        }

        /// <summary>Puts a saved clip in the editor.</summary>
        internal void Select(PracticeClip clip)
        {
            if (clip == null || IsStarting) return;
            UiSound.Play(UiCue.Select);
            Load(clip);
            if (Song == null) ShowToast(L.T("曲库里找不到这张谱面，请重新选择"));
        }

        /// <summary>A new clip on the same chart, with the same sequence: only the range starts over.</summary>
        internal void NewClip()
        {
            if (IsStarting) return;
            ClipDraft draft = View.ReadDraft();
            draft.ClipId = null;
            draft.From = string.Empty;
            draft.To = string.Empty;
            Selected = null;
            View.Bind();
            View.ShowDraft(draft);
            ShowToast(Song != null ? L.T("设定起止时间后保存为新剪辑") : L.T("先选一张谱面，再设定起止时间"));
        }

        internal void PickChart()
        {
            if (IsStarting) return;
            _picker.Show(() => _items, Song);
        }

        /// <summary>A chart from the picker. On another chart than the saved clip's, the editor becomes a new clip.</summary>
        private void Pick(SongPackageItem item)
        {
            _picker.Close();
            UiSound.Play(UiCue.Select);
            ClipDraft draft = View.ReadDraft();
            Song = item;
            if (Selected != null && Selected.ChartKey != ChartKeyOf(item))
            {
                Selected = null;
                draft.ClipId = null;
            }

            View.Bind();
            View.ShowDraft(draft);
        }

        internal void ApplyTemplate(PracticeTemplate template)
        {
            View.ShowTemplate(template.Name, PracticeForm.FormatSequence(template));
            UiSound.Play(UiCue.Select);
            ShowToast(L.T("已套用「{0}」", template.Name));
        }

        internal void SaveTemplate()
        {
            string name = View.TemplateName.Trim();
            if (name.Length == 0)
            {
                View.MarkTemplateName();
                Refuse(L.T("请先填写练习模板名称"));
                return;
            }

            try
            {
                bool replacing = _templates.Any(template => template.Name == name);
                TemplateStore.Save(PracticeForm.ReadSequence(name, View.Sequence));
                _templates = TemplateStore.Load();
                View.BindTemplates();
                UiSound.Play(UiCue.Success);
                ShowToast(replacing ? L.T("已更新模板「{0}」", name) : L.T("已存为模板「{0}」", name));
            }
            catch (FormatException exception)
            {
                View.MarkSequence();
                Refuse(exception.Message);
            }
            catch (Exception exception) when (StorageError(exception))
            {
                Refuse(L.T("练习模板保存失败：{0}", exception.Message));
            }
        }

        /// <summary>Removes a saved template. Clips keep their own copy of the sequence, so none of them changes.</summary>
        internal void DeleteTemplate(PracticeTemplate template)
        {
            try
            {
                TemplateStore.Delete(template.Name);
                _templates = TemplateStore.Load();
            }
            catch (Exception exception) when (StorageError(exception))
            {
                Refuse(L.T("练习模板删除失败：{0}", exception.Message));
                return;
            }

            View.BindTemplates();
            UiSound.Play(UiCue.Success);
            ShowToast(L.T("已删除模板「{0}」", template.Name));
        }

        internal void SaveClip()
        {
            string chartKey = Song != null ? ChartKeyOf(Song) : Selected?.ChartKey;
            if (chartKey == null)
            {
                Refuse(L.T("请先选择谱面"));
                return;
            }

            if (!TryRead(out double from, out double? to, out PracticeTemplate template)) return;
            bool update = Selected != null;
            var clip = new PracticeClip
            {
                Id = Selected?.Id ?? Guid.NewGuid().ToString("N"),
                Song = Song != null ? LibraryModel.BuildTitle(Song) : Selected.Song,
                ChartKey = chartKey,
                From = from,
                To = to,
                Template = template,
                UseClipLeadIn = Selected?.UseClipLeadIn == true && Selected.ChartKey == chartKey
            };

            try
            {
                ClipStore.Save(clip);
            }
            catch (Exception exception) when (StorageError(exception))
            {
                Refuse(L.T("剪辑保存失败：{0}", exception.Message));
                return;
            }

            Selected = clip;
            Reload();
            View.ScrollTo(clip);
            UiSound.Play(UiCue.Success);
            ShowToast(update ? L.T("已更新剪辑") : L.T("已保存剪辑"));
        }

        internal void RequestDelete()
        {
            if (Selected == null || IsStarting) return;
            PracticeClip clip = Selected;
            _delete.Show(clip, () =>
            {
                try
                {
                    ClipStore.Delete(clip.Id);
                }
                catch (Exception exception) when (StorageError(exception))
                {
                    Refuse(L.T("删除失败：{0}", exception.Message));
                    return;
                }

                ClipDraft draft = View.ReadDraft();
                draft.ClipId = null;
                Selected = null;
                Reload();
                View.ShowDraft(draft);
                UiSound.Play(UiCue.Success);
                ShowToast(L.T("已删除剪辑"));
            });
        }

        // ---------------------------------------------------------------- practice

        internal void StartPractice() => StartAsync(false).Forget();

        /// <summary>Opens the chart held still, to choose the range with two anchors on its progress bar.</summary>
        internal void PickRange()
        {
            // With no chart yet, the tap goes on to choosing one instead of only refusing.
            if (Song == null && !IsStarting)
            {
                ShowToast(Selected != null ? L.T("曲库里找不到这张谱面，请重新选择") : L.T("先选一张谱面，再选取片段"));
                PickChart();
                return;
            }

            StartAsync(true).Forget();
        }

        private async UniTaskVoid StartAsync(bool pick)
        {
            if (_starting != null) return;
            if (Song == null)
            {
                Refuse(Selected != null ? L.T("曲库里找不到这张谱面，请重新选择") : L.T("请先选择谱面"));
                return;
            }

            double from = 0d;
            double? to = null;
            PracticeTemplate template = null;
            if (pick)
            {
                // The picker starts from what is typed when it reads, and from the whole bar when it does
                // not. With no start typed it opens on the bar's own start, where the info page goes away.
                try
                {
                    (from, to) = PracticeForm.ReadRange(View.From, View.To, KnownSongSeconds(Song));
                    if (string.IsNullOrWhiteSpace(View.From)) from = double.MinValue;
                }
                catch (FormatException) { from = double.MinValue; to = null; }
            }
            else if (!TryRead(out from, out to, out template)) return;
            var cancel = new CancellationTokenSource();
            _starting = cancel;
            View.SetStarting(true);
            UiSound.Play(UiCue.Forward);
            ClipDraft draft = View.ReadDraft();
            draft.ClipId = Selected?.Id;
            draft.ChartKey = ChartKeyOf(Song);
            ClipsReturnHandoff.Await(draft);
            try
            {
                PracticePlan plan = pick
                    ? LibraryModes.Pick(from, to, (start, end) =>
                    {
                        draft.From = PracticeForm.Time(start);
                        draft.To = end.HasValue ? PracticeForm.Time(end.Value) : string.Empty;
                        draft.SaveOnReturn = true;
                    })
                    : LibraryModes.Clip(from, to, template,
                        useLeadIn: Selected?.UseClipLeadIn == true && Selected.ChartKey == draft.ChartKey);
                var request = new PlayRequest(Song.Entry.RootDirectory, false, Sekai.SceneManager.Scene.Library) { Practice = plan };
                PlayStartResult result = await _playback.StartAsync(request, cancel.Token, ShowToast);
                if (!result.Started)
                {
                    ClipsReturnHandoff.Forget();
                    if (!string.IsNullOrEmpty(result.Message)) Refuse(result.Message);
                }
            }
            catch (Exception exception) when (exception is FormatException or ArgumentException)
            {
                ClipsReturnHandoff.Forget();
                Refuse(exception.Message);
            }
            catch (OperationCanceledException)
            {
                ClipsReturnHandoff.Forget();
            }
            finally
            {
                _starting = null;
                cancel.Dispose();
                if (View != null) View.SetStarting(false);
            }
        }

        /// <summary>Opens the page on the draft a practice started from, with that chart chosen again.</summary>
        internal void Restore(ClipDraft draft)
        {
            _chosen = true;
            Selected = null;
            Song = null;
            // The draft goes on once the clips are in, which may be a few frames after the page shows.
            _afterRead = () => ApplyDraft(draft);
            SetPresented(true, false);
        }

        private void ApplyDraft(ClipDraft draft)
        {
            Selected = draft.ClipId != null ? _records.FirstOrDefault(clip => clip.Id == draft.ClipId) : null;
            Song = Find(draft.ChartKey);
            View.Bind();
            View.ShowDraft(draft);
            if (draft.SaveOnReturn) SaveClip();
        }

        // ---------------------------------------------------------------- helpers

        private void Load(PracticeClip clip)
        {
            Selected = clip;
            Song = Find(clip.ChartKey);
            View.Bind();
            View.ShowDraft(new ClipDraft
            {
                ClipId = clip.Id,
                ChartKey = clip.ChartKey,
                From = PracticeForm.Time(clip.From),
                To = clip.To.HasValue ? PracticeForm.Time(clip.To.Value) : string.Empty,
                Sequence = PracticeForm.FormatSequence(clip.Template),
                TemplateName = clip.Template.Name
            });
        }

        /// <summary>
        /// How long the song is, when known: what the package records, else what its music measured once
        /// loaded (a Sonolus package records 0). Unknown, the range is not checked here and the live keeps
        /// it to the song (X-G3).
        /// </summary>
        internal static double? KnownSongSeconds(SongPackageItem song)
        {
            SongPackageManifest manifest = song?.Entry?.Manifest;
            if (manifest == null) return null;
            if (manifest.secForMusicScoreMaker > 0) return manifest.secForMusicScoreMaker;
            long audio = song.Entry.AudioLengthMs;
            return audio > 0L ? audio / 1000d - manifest.fillerSec : (double?)null;
        }

        /// <summary>The editor's range and sequence; false (with the field marked and a hint shown) when one does not read.</summary>
        private bool TryRead(out double from, out double? to, out PracticeTemplate template)
        {
            from = 0d;
            to = null;
            template = null;
            try
            {
                (from, to) = PracticeForm.ReadRange(View.From, View.To, KnownSongSeconds(Song));
            }
            catch (FormatException exception)
            {
                View.MarkRange();
                Refuse(exception.Message);
                return false;
            }

            string name = View.TemplateName.Trim();
            try
            {
                // L10N: The name a clip's sequence is saved under when the template name is left empty.
                template = PracticeForm.ReadSequence(name.Length > 0 ? name : L.T("当前剪辑"), View.Sequence);
            }
            catch (FormatException exception)
            {
                View.MarkSequence();
                Refuse(exception.Message);
                return false;
            }

            return true;
        }

        private void Refuse(string message)
        {
            UiSound.Play(UiCue.Blocked);
            ShowToast(message);
        }

        private SongPackageItem Find(string chartKey)
        {
            if (string.IsNullOrEmpty(chartKey)) return null;
            foreach (SongPackageItem item in _items)
            {
                if (item.Entry != null && IsCandidate(item) && ChartKeyOf(item) == chartKey) return item;
            }

            return null;
        }

        internal static bool IsCandidate(SongPackageItem item) => item.HasManifest && item.HasAudio && item.HasScore;

        internal static string ChartKeyOf(SongPackageItem song) =>
            string.IsNullOrEmpty(song.ScoreKey) ? Path.GetFileName(song.Entry.RootDirectory) : song.ScoreKey;

        private static bool StorageError(Exception exception) => exception is IOException or UnauthorizedAccessException
            or InvalidDataException or JsonException or FormatException or ArgumentException;

        private IEnumerator<object> Build()
        {
            _camera = CreateCamera();
            _camera.enabled = false;
            _camera.transform.SetParent(transform, false);
            _canvasRoot = new GameObject("ClipsCanvas", typeof(RectTransform));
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
            AddGlow(root, "GlowViolet", HomeTheme.Colors.Violet, 0.16f, new Vector2(1f, 1f), new Vector2(-420f, -260f), 1800f);
            AddGlow(root, "GlowPeriwinkle", HomeTheme.Colors.Periwinkle, 0.08f, new Vector2(0f, 0f), new Vector2(300f, 120f), 1500f);
            AddGlow(root, "GlowRose", HomeTheme.Colors.Rose, 0.04f, new Vector2(0.4f, 1f), new Vector2(0f, 60f), 1100f);

            yield return null;
            View = new ClipsView(root, this, stepwise: true);
            while (View.Steps.MoveNext()) yield return null;
            yield return null;
            ModalLayer = LibraryUi.CreateRect("Modals", root);
            LibraryUi.Stretch(ModalLayer);
            yield return null;
            _picker = new DanLibraryPicker(ModalLayer, Pick, IsCandidate, stepwise: true, noCandidates: NoCandidates);
            while (_picker.Steps.MoveNext()) yield return null;
            yield return null;
            _delete = new ClipDeletePanel(ModalLayer);
            _toast = new UiToast(root, 48f, HomeTheme.Colors.Violet);

            _curtain = LibraryUi.CreateImage("Curtain", root, LibraryTheme.Colors.Ground);
            LibraryUi.Stretch(_curtain.rectTransform);
            _curtain.raycastTarget = true;
            _curtain.gameObject.SetActive(false);
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            _starting?.Cancel();
            _curtainMotion.TryCancel();
            View?.Dispose();
            _picker?.Dispose();
            _delete?.Dispose();
            _toast?.Dispose();
        }

        private static void AddGlow(RectTransform root, string name, Color32 tint, float alpha, Vector2 anchor, Vector2 position, float size)
        {
            Image glow = LibraryUi.CreateImage(name, root, new Color(tint.r / 255f, tint.g / 255f, tint.b / 255f, alpha));
            glow.sprite = LibraryShapes.Glow();
            glow.raycastTarget = false;
            LibraryWidgets.Place(glow.rectTransform, anchor, new Vector2(0.5f, 0.5f), position, new Vector2(size, size));
        }

        private static Color WithAlpha(Color32 color, float alpha)
        {
            Color value = color;
            value.a = alpha;
            return value;
        }

        private static Camera CreateCamera()
        {
            var cameraObject = new GameObject("ClipsScreenCamera", typeof(Camera));
            Camera camera = cameraObject.GetComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = LibraryTheme.Colors.Ground;
            camera.cullingMask = ~0;
            camera.depth = 108f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            return camera;
        }
    }
}
