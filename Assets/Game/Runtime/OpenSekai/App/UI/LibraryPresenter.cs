using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using Sekai;
using UnityEngine;

namespace OpenSekai.App.UI
{
    internal sealed class LibraryPresenter : ILibraryBrowseHost, IDisposable
    {
        private const string PACKAGE_EXTENSION = ".oskp";
        private const string SORT_PREFERENCE = "library.sort";
        private const string GROUP_PREFERENCE = "library.group";
        private const string SELECTED_GROUP_PREFERENCE = "library.group.selected";
        private const string VIEW_PREFERENCE = "library.view";

        /// <summary>How long typing has to pause before the list filters to it.</summary>
        internal const int SEARCH_PAUSE_MS = 200;

        private readonly ILibraryView _view;
        private readonly SongPackageManager _packages;
        private readonly Func<PlayRequest, CancellationToken, Action<string>, UniTask<PlayStartResult>> _startPlay;
        private readonly Func<IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary>> _loadHistory;
        private readonly Action _reloadHistory;
        private readonly LibraryLoudnessScanner _loudness;
        private readonly bool _persistBrowsePreferences;
        private readonly Func<CancellationToken, UniTask> _searchPause;
        private readonly Func<CancellationToken, UniTask> _cardDrawn;
        private readonly Func<ApplicationLocalSettings.RandomEntryPosition> _randomPosition;
        // Where the list on screen shows 随机, so a saved setting redraws the list only when it moved it.
        private ApplicationLocalSettings.RandomEntryPosition _shownRandomPosition;
        private CancellationTokenSource _resyncCts;
        private CancellationTokenSource _searchCts;
        private readonly LibraryModel _model = new LibraryModel();
        private IReadOnlyList<SongPackageItem> _items = Array.Empty<SongPackageItem>();
        internal IReadOnlyList<SongPackageItem> AtlasItems => _items;
        // The page's own copy, so a recorded run can update one package without touching the loader's.
        private readonly Dictionary<string, CustomMusicScorePlayHistorySummary> _history =
            new Dictionary<string, CustomMusicScorePlayHistorySummary>(StringComparer.Ordinal);
        private LibraryListing _listing;
        private SongPackageItem _selected;
        private LibraryViewMode _viewMode = LibraryViewMode.List;
        private CancellationTokenSource _playbackCts;
        private CancellationTokenSource _importCts;
        private string _collectionsDirectory;
        private const string COLLECTIONS_KEY = "library.collections.v1";
        private static readonly LibraryDraw _sessionDraw = new();
        private readonly LibraryDraw _rotation;
        private readonly Func<int, int> _draw;
        internal LibraryCollections Collections => _model.Collections;

        internal CustomMusicScorePlayHistorySummary HistoryFor(SongPackageItem item) => LibraryModel.SummaryOf(item, _history);

        internal void SaveCollections()
        {
            if (_persistBrowsePreferences)
            {
                TrainingArchive.SavePreference(COLLECTIONS_KEY, Collections.Serialize());
            }
            Render();
        }
        private bool _isStartingPlayback;
        private bool _drawing;
        private bool _disposed;

        /// <param name="view">The page to draw on.</param>
        /// <param name="packages">The package store the library lists.</param>
        /// <param name="startPlay">Starts a live session for a package.</param>
        /// <param name="loadHistory">Play history per score key, as cached; defaults to the history store.</param>
        /// <param name="reloadHistory">Rebuilds the cached history from the history file; defaults to the history store.</param>
        /// <param name="loudness">Measures songs left without a loudness after each reload; none when null.</param>
        /// <param name="persistBrowsePreferences">Whether to read and write this device's library preferences.</param>
        /// <param name="searchPause">Waits out a pause in typing; <see cref="SEARCH_PAUSE_MS"/> of real time by default.</param>
        /// <param name="draw">Which of this many songs 随机 plays, from 0; random by default.</param>
        /// <param name="cardDrawn">Waits until a card just shown is on the display; <see cref="FileTaskPanel.DrawnAsync"/> by default.</param>
        /// <param name="randomPosition">
        /// Where the list shows 随机; this device's setting with <paramref name="persistBrowsePreferences"/>, else at the bottom.
        /// </param>
        internal LibraryPresenter(
            ILibraryView view,
            SongPackageManager packages,
            Func<PlayRequest, CancellationToken, Action<string>, UniTask<PlayStartResult>> startPlay,
            Func<IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary>> loadHistory = null,
            Action reloadHistory = null,
            LibraryLoudnessScanner loudness = null,
            bool persistBrowsePreferences = false,
            Func<CancellationToken, UniTask> searchPause = null,
            Func<int, int> draw = null,
            Func<CancellationToken, UniTask> cardDrawn = null,
            Func<ApplicationLocalSettings.RandomEntryPosition> randomPosition = null)
        {
            _view = view;
            _packages = packages;
            _startPlay = startPlay;
            _loadHistory = loadHistory ?? CustomMusicScorePlayHistoryStorage.LoadSummaries;
            _reloadHistory = reloadHistory ?? (() => CustomMusicScorePlayHistoryStorage.ReloadSummaries());
            _loudness = loudness;
            _persistBrowsePreferences = persistBrowsePreferences;
            _rotation = persistBrowsePreferences ? _sessionDraw : new LibraryDraw();
            _draw = draw ?? new System.Random().Next;
            _searchPause = searchPause ??
                (token => UniTask.Delay(SEARCH_PAUSE_MS, DelayType.Realtime, PlayerLoopTiming.Update, token));
            _cardDrawn = cardDrawn ?? (token => FileTaskPanel.DrawnAsync(token));
            _randomPosition = randomPosition ?? (persistBrowsePreferences
                ? () => ApplicationLocalSettings.LoadFromStorage().LibraryRandomPosition
                : (Func<ApplicationLocalSettings.RandomEntryPosition>)(() => ApplicationLocalSettings.RandomEntryPosition.Bottom));
            if (_loudness != null) _loudness.ProgressChanged += OnLoudnessProgress;
            if (_persistBrowsePreferences)
            {
                _collectionsDirectory = PlayerProfileStore.Local.TrainingDirectory;
                try { _model.Collections = new LibraryCollections(TrainingArchive.Preference(COLLECTIONS_KEY)); }
                catch (Newtonsoft.Json.JsonException error) { Debug.LogWarning(error.Message); }
                ReadSortPreferences(SORT_PREFERENCE, _model);
                _model.SetGroupKey(ReadPreference(GROUP_PREFERENCE, _model.GroupKey));
                string selectedGroup = PlayerPrefs.GetString(SELECTED_GROUP_PREFERENCE, string.Empty);
                _model.SelectedGroup = selectedGroup.Length > 0 ? selectedGroup : null;
                _viewMode = ReadPreference(VIEW_PREFERENCE, _viewMode);
            }
            CustomMusicScorePlayHistoryStorage.Recorded += OnScoreRecorded;
            ChartRankCache.Changed += OnRankChanged;
            SameChart.Changed += OnSameChartsChanged;
        }

        private void OnRankChanged(string key)
        {
            foreach (var item in _items)
            {
                if (item.RankKey != key) continue;
                // Regrouping redraws every cell already; the RANKED tags still need it otherwise.
                if (_model.GroupKey == LibraryGroupKey.RankStatus) Render();
                _view.RefreshRank(key);
                return;
            }
        }

        /// <summary>
        /// The game learned or was corrected which chart a score key is, so summaries moved to other keys: reads them again
        /// from memory and redraws the scores. Like a recorded run, this leaves the order to the next refresh.
        /// </summary>
        private void OnSameChartsChanged()
        {
            // A refresh reads the history after this, and the read itself can teach the game charts.
            if (!_historyRead) return;
            ReadHistory();
            _view.RefreshScores();
        }

        private bool _historyRead;

        /// <summary>Fills the history in place: the state the view was last given holds it.</summary>
        private void ReadHistory()
        {
            _historyRead = false;
            try
            {
                IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> loaded = _loadHistory();
                if (loaded == null) return;
                _history.Clear();
                foreach (KeyValuePair<string, CustomMusicScorePlayHistorySummary> pair in loaded)
                {
                    _history[pair.Key] = pair.Value;
                }
            }
            finally
            {
                _historyRead = true;
            }
        }

        /// <summary>
        /// A run was just written: take that package's updated summary (best only replaced when the
        /// run beat it, last-played and play count moved on) and redraw only where it shows. The
        /// list is not reloaded or re-sorted; the next refresh puts it in order.
        /// </summary>
        internal void OnScoreRecorded(string scoreKey, CustomMusicScorePlayHistorySummary summary)
        {
            if (string.IsNullOrEmpty(scoreKey) || summary == null)
            {
                return;
            }

            _history[scoreKey] = summary;
            _view.RefreshScore(scoreKey);
        }

        internal void SetSort(LibrarySortKey key)
        {
            _model.SortKey = key;
            SavePreference(SORT_PREFERENCE, key);
            Render();
        }

        internal void SetSortDirection(LibrarySortDirection direction)
        {
            _model.SortDirection = direction;
            if (_persistBrowsePreferences) WriteSortDirection(SORT_PREFERENCE, _model);
            Render();
        }

        internal void SetGroupMode(LibraryGroupKey key)
        {
            _model.SetGroupKey(key);
            SavePreference(GROUP_PREFERENCE, key);
            SaveSelectedGroupPreference(null);
            Render();
        }

        /// <summary>Narrows the list to one group; null shows every group again.</summary>
        internal void SelectGroup(string group)
        {
            _model.SelectedGroup = group;
            SaveSelectedGroupPreference(group);
            Render();
        }

        /// <summary>
        /// Filters by <paramref name="text"/> once typing pauses, so a word typed quickly redraws the
        /// list once instead of once a letter. Clearing the box shows everything again at once.
        /// </summary>
        internal void SetSearch(string text)
        {
            _model.SearchText = text ?? string.Empty;
            CancelPendingSearch();
            if (_model.SearchText.Length == 0)
            {
                Render();
                return;
            }

            _searchCts = new CancellationTokenSource();
            RenderAfterPause(_searchCts.Token).Forget();
        }

        private async UniTaskVoid RenderAfterPause(CancellationToken token)
        {
            bool cancelled = await _searchPause(token).SuppressCancellationThrow();
            if (cancelled || token.IsCancellationRequested || _disposed) return;
            Render();
        }

        private void CancelPendingSearch()
        {
            _searchCts?.Cancel();
            _searchCts?.Dispose();
            _searchCts = null;
        }

        internal void SetViewMode(LibraryViewMode mode)
        {
            if (_viewMode == mode)
            {
                return;
            }

            _viewMode = mode;
            SavePreference(VIEW_PREFERENCE, mode);
            Render();
            UiSound.Play(UiCue.Select);
        }

        void ILibraryBrowseHost.SetGroupMode(LibraryGroupKey key) => SetGroupMode(key);
        void ILibraryBrowseHost.SetSort(LibrarySortKey key) => SetSort(key);
        void ILibraryBrowseHost.SetSortDirection(LibrarySortDirection direction) => SetSortDirection(direction);
        void ILibraryBrowseHost.SetViewMode(LibraryViewMode mode) => SetViewMode(mode);
        void ILibraryBrowseHost.SelectGroup(string group) => SelectGroup(group);
        void ILibraryBrowseHost.Select(SongPackageItem item) => Select(item);

        /// <summary>A browse choice saved on this device; <paramref name="fallback"/> when there is none or it is unknown.</summary>
        internal static T ReadPreference<T>(string key, T fallback) where T : struct, Enum
        {
            string saved = PlayerPrefs.GetString(key, string.Empty);
            return Enum.TryParse(saved, out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;
        }

        internal static void WritePreference<T>(string key, T value) where T : struct, Enum
        {
            PlayerPrefs.SetString(key, value.ToString());
            PlayerPrefs.Save();
        }

        /// <summary>The sort key saved under <paramref name="preference"/>, and the direction each key was left in.</summary>
        internal static void ReadSortPreferences(string preference, LibraryModel model)
        {
            model.SortKey = ReadPreference(preference, model.SortKey);
            foreach (LibrarySortKey key in LibraryModel.SortKeys)
            {
                model.SetDirection(key, ReadPreference(DirectionPreference(preference, key), model.DirectionOf(key)));
            }
        }

        /// <summary>Saves the direction of the model's current sort key.</summary>
        internal static void WriteSortDirection(string preference, LibraryModel model) =>
            WritePreference(DirectionPreference(preference, model.SortKey), model.SortDirection);

        /// <summary>Where a key's direction is saved, e.g. library.sort.Level.</summary>
        internal static string DirectionPreference(string preference, LibrarySortKey key) => preference + "." + key;

        private void SavePreference<T>(string key, T value) where T : struct, Enum
        {
            if (_persistBrowsePreferences) WritePreference(key, value);
        }

        private void SaveSelectedGroupPreference(string group)
        {
            if (!_persistBrowsePreferences) return;
            if (string.IsNullOrEmpty(group)) PlayerPrefs.DeleteKey(SELECTED_GROUP_PREFERENCE);
            else PlayerPrefs.SetString(SELECTED_GROUP_PREFERENCE, group);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// Selects a package from a click. Every click switches at once; a preview still fading
        /// keeps fading out under the new one.
        /// </summary>
        internal void Select(SongPackageItem item)
        {
            if (item == null || ReferenceEquals(item, _selected))
            {
                return;
            }

            _selected = item;
            _view.SetSelection(item);
            UiSound.Play(UiCue.Select);
        }

        internal void OpenActionsForSelected()
        {
            OpenActions(_selected);
        }

        public void Dispose()
        {
            _disposed = true;
            _importCts?.Cancel();
            _resyncCts?.Cancel();
            if (_loudness != null) _loudness.ProgressChanged -= OnLoudnessProgress;
            CancelPendingSearch();
            CustomMusicScorePlayHistoryStorage.Recorded -= OnScoreRecorded;
            ChartRankCache.Changed -= OnRankChanged;
            SameChart.Changed -= OnSameChartsChanged;
            _loudness?.Dispose();
            _playbackCts?.Cancel();
            _playbackCts?.Dispose();
            _playbackCts = null;
        }

        internal void ShowResult(PlayResult result)
        {
            if (result == null)
            {
                return;
            }

            SelectPlayed(result.PackageDirectory);
            _view.SetStatus(result.Title + "  ·  " + result.KindText);
            _view.ShowResult(result);
        }

        /// <summary>
        /// The page is rebuilt on the way back from a live and starts on its first row; put the
        /// selection and the list back on the package that was played, ready for when the result closes.
        /// </summary>
        private void SelectPlayed(string packageDirectory)
        {
            if (string.IsNullOrEmpty(packageDirectory) || _listing == null)
            {
                return;
            }

            IReadOnlyList<SongPackageItem> items = _listing.Items;
            for (int i = 0; i < items.Count; i++)
            {
                string directory = items[i].Entry?.RootDirectory;
                if (!string.IsNullOrEmpty(directory) && _packages.PathsEqual(directory, packageDirectory))
                {
                    if (!ReferenceEquals(items[i], _selected))
                    {
                        _selected = items[i];
                        _view.SetSelection(items[i], reveal: true);
                    }

                    return;
                }
            }
        }

        internal void OpenActions(SongPackageItem item)
        {
            if (item?.Entry == null)
            {
                return;
            }

            _view.ShowActions(item, () => ExportPackage(item), () => DeletePackage(item));
        }

        /// <summary>True from 刷新 until its progress card has gone.</summary>
        internal bool IsResyncing => _resyncCts != null;

        /// <summary>
        /// 刷新, once its card is confirmed: walks every package folder and rebuilds the score summaries
        /// from the history file, the one way back in sync with files changed outside the app. A
        /// progress card covers the page until every song left without a loudness is measured; 取消
        /// stops there, and the rest are measured behind the page the next time the library reloads.
        /// </summary>
        /// <param name="remeasureLoudness">Throw every measured loudness away, so every song is measured again.</param>
        internal void Resync(bool remeasureLoudness = false)
        {
            if (!_view.HasList || _resyncCts != null)
            {
                return;
            }

            ResyncAsync(remeasureLoudness).Forget();
        }

        private async UniTaskVoid ResyncAsync(bool remeasureLoudness)
        {
            var cancellation = _resyncCts = new CancellationTokenSource();
            // A pass behind the page would measure what the rescan is about to replace.
            _loudness?.Stop();
            try
            {
                _view.ShowRefresh(L.T("正在读取曲包文件夹…"), null, null);
                // The rescan holds the main thread; the card goes up first so the page does not seem to hang.
                await _cardDrawn(cancellation.Token);
                try
                {
                    _packages.RescanItems(keepLoudness: !remeasureLoudness);
                    _reloadHistory();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    _view.SetStatus(L.T("刷新失败：{0}", exception.Message));
                    UiSound.Play(UiCue.Error);
                    return;
                }

                Refresh();
                if (_items.Count > 0)
                {
                    _view.SetStatus(L.N("已重新读取曲库：{0} 首", "已重新读取曲库：{0} 首", _items.Count));
                }

                if (_loudness != null && _loudness.IsRunning)
                {
                    await _loudness.Completion.AttachExternalCancellation(cancellation.Token);
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                // 取消 under the card, or the page closed.
            }
            finally
            {
                if (ReferenceEquals(_resyncCts, cancellation)) _resyncCts = null;
                cancellation.Dispose();
                if (!_disposed) _view.HideRefresh();
            }
        }

        /// <summary>Moves the refresh's card on as the songs are measured; a pass behind the page shows only in the status line.</summary>
        private void OnLoudnessProgress(int done, int total)
        {
            if (_resyncCts == null || _disposed)
            {
                return;
            }

            _view.ShowRefresh(L.T("正在分析响度 {0}/{1}", done + 1, total), (float)done / Math.Max(1, total), StopRefreshMeasuring);
        }

        private void StopRefreshMeasuring()
        {
            if (_resyncCts == null)
            {
                return;
            }

            _loudness?.Stop();
            _resyncCts.Cancel();
            _view.SetStatus(L.T("已停止分析响度，剩下的曲目之后会在后台补上。"));
        }

        /// <summary>Redraws the page from the caches; nothing is read from disk once they are loaded.</summary>
        internal void Refresh()
        {
            if (_persistBrowsePreferences && _collectionsDirectory != PlayerProfileStore.Local.TrainingDirectory)
            {
                _collectionsDirectory = PlayerProfileStore.Local.TrainingDirectory;
                _model.Collections = new LibraryCollections(TrainingArchive.Preference(COLLECTIONS_KEY));
            }
            if (!_view.HasList)
            {
                return;
            }

            try
            {
                _historyRead = false;
                _items = _packages.LoadItems();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                _items = Array.Empty<SongPackageItem>();
                Render();
                _view.SetStatus(L.T("读取曲库失败：{0}", exception.Message));
                return;
            }

            ReadHistory();
            Render();
            _view.SetStatus(_items.Count == 0
                ? L.T("还没有曲包。点「导入」添加，或把曲包文件夹放到 CustomMusicScores 目录后点「刷新」。")
                : string.Empty);
            if (!_isStartingPlayback)
            {
                _loudness?.Start();
            }
        }

        private void Render()
        {
            // Whatever redraws now already filters by the latest text.
            CancelPendingSearch();
            // The song being drawn may have just left the list.
            if (_drawing) OnCancelPlayback();
            _listing = _model.Build(_items, _history);
            _shownRandomPosition = _randomPosition();
            bool offersRandom = _shownRandomPosition != ApplicationLocalSettings.RandomEntryPosition.Hidden
                && PlayableItems().Count > 0;
            if (!offersRandom || !LibraryModel.IsRandom(_selected)) _selected = KeepSelection(_listing.Items, _selected, _history);
            _view.Render(new LibraryViewState(
                _listing, _model.GroupKey, _model.SortKey, _model.SortDirection, _viewMode, _selected, _history, offersRandom,
                _shownRandomPosition == ApplicationLocalSettings.RandomEntryPosition.Bottom));
        }

        /// <summary>
        /// Keeps the selected package across a reload (items are new objects each time, so it is
        /// matched by folder) and falls back to the first row when it left the list. The page's first
        /// listing, with nothing selected yet, starts on the song played last, as the home page shows it.
        /// </summary>
        private static SongPackageItem KeepSelection(IReadOnlyList<SongPackageItem> items, SongPackageItem selected,
            IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> history)
        {
            if (selected == null)
            {
                SongPackageItem recent = LibraryModel.MostRecentlyPlayed(items, history);
                if (recent != null) return recent;
            }

            string directory = selected?.Entry?.RootDirectory;
            if (directory != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (string.Equals(items[i].Entry?.RootDirectory, directory, StringComparison.Ordinal))
                    {
                        return items[i];
                    }
                }
            }

            return items.Count > 0 ? items[0] : null;
        }

        internal void OnResultRetry(PlayResult result)
        {
            if (result == null || string.IsNullOrEmpty(result.PackageDirectory))
            {
                _view.SetStatus(L.T("找不到曲包文件夹，无法重试。"));
                return;
            }

            StartPlayback(result.PackageDirectory, result.Title, result.IsAuto, result.Settlement, ghost: result.GhostOpponent);
        }

        internal void OnResultPractice(PlayResult result, PracticePlan practice)
        {
            if (_isStartingPlayback || string.IsNullOrEmpty(result.PackageDirectory)) return;
            StartPlayback(result.PackageDirectory, result.Title, false, practice: practice);
        }

        private void ExportPackage(SongPackageItem item)
        {
            if (item?.Entry == null)
            {
                return;
            }

            // Keep the extension out of the suggested name: the platform save dialog appends the
            // filter extension itself, and passing "Test.oskp" produced "Test.oskp.oskp".
            string baseName = SafeFileName(LibraryModel.BuildTitle(item));
            string destination = LibraryImport.PickExportDestination(baseName);
            try
            {
                if (string.IsNullOrEmpty(destination))
                {
                    destination = _packages.GetDefaultExportPath(baseName + PACKAGE_EXTENSION);
                    _view.SetStatus(L.T("正在导出到 {0} …", destination));
                }
                else if (!destination.EndsWith(PACKAGE_EXTENSION, StringComparison.OrdinalIgnoreCase))
                {
                    // Some dialogs do not append the filter extension when the user typed one.
                    destination += PACKAGE_EXTENSION;
                }

                string written = _packages.ExportZip(item.Entry, destination);
                _view.SetStatus(L.T("已导出：{0}", written));
                UiSound.Play(UiCue.Success);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                _view.SetStatus(L.T("导出失败：{0}", exception.Message));
                UiSound.Play(UiCue.Error);
            }
        }

        private void DeletePackage(SongPackageItem item)
        {
            if (item?.Entry == null)
            {
                return;
            }

            string title = LibraryModel.BuildTitle(item);
            try
            {
                _packages.DeleteEntry(item.Entry);
                _view.SetStatus(L.T("已删除曲包：{0}", title));
                Refresh();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                _view.SetStatus(L.T("曲包删除失败：{0}", exception.Message));
                UiSound.Play(UiCue.Error);
            }
        }

        private static string SafeFileName(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "package";
            }

            char[] buffer = value.ToCharArray();
            for (int i = 0; i < buffer.Length; i++)
            {
                if (SongPackageStorage.IsInvalidFileNameChar(buffer[i]))
                {
                    buffer[i] = '_';
                }
            }

            return new string(buffer).Trim();
        }

        internal void OpenSettings()
        {
            _view.ShowSettings();
        }

        internal void OnSettingsChanged()
        {
            // 随机的位置 lives in the settings too; moving it redraws the list behind the card.
            if (_view.HasList && _listing != null && _randomPosition() != _shownRandomPosition) Render();
            _view.SetStatus(L.T("设置已保存。"));
        }

        /// <summary>Picks a package and imports it; a second call while one is under way does nothing.</summary>
        internal void ImportZip()
        {
            if (_importCts != null) return;
            PickAndImportAsync().Forget();
        }

        /// <summary>
        /// One card covers the whole import, on screen before the picker is asked for: the game stops drawing
        /// while the picker comes up, and that can take seconds.
        /// </summary>
        private async UniTaskVoid PickAndImportAsync()
        {
            var cancellation = new CancellationTokenSource();
            _importCts = cancellation;
            Action cancel = () => cancellation.Cancel();
            string path = null;
            try
            {
                _view.SetStatus(L.T("请选择曲包文件（.zip / .oskp）…"));
                _view.ShowImport(FileTaskPanel.Describe(DocumentPickStage.Opening, L.T("曲包")), cancel);
                await FileTaskPanel.DrawnAsync(cancellation.Token);
                path = await LibraryImport.PickZipAsync(stage =>
                {
                    if (!_disposed) _view.ShowImport(FileTaskPanel.Describe(stage, L.T("曲包")), cancel);
                }, cancellation.Token);
                if (_disposed) return;
                if (path == null) _view.SetStatus(L.T("已取消导入。"));
                else await ImportZipAsync(path, cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                if (!_disposed) _view.SetStatus(L.T("已取消导入。"));
            }
            catch (Exception exception)
            {
                if (_disposed) return;
                Debug.LogWarning("[LibraryImport] " + exception);
                _view.SetStatus(exception is DocumentPickerUnavailableException
                    ? exception.Message + "。"
                    : L.T("无法打开或读取曲包文件：{0}", exception.Message));
                UiSound.Play(UiCue.Error);
            }
            finally
            {
                LibraryImport.DiscardPicked(path);
                _importCts = null;
                cancellation.Dispose();
                if (!_disposed) _view.HideImport();
            }
        }

        /// <summary>Imports a package file with its progress on the import card, unpacking it off the main thread.</summary>
        internal async UniTask ImportZipAsync(string path, CancellationToken token)
        {
            _view.SetStatus(L.T("正在导入曲包…"));
            _view.ShowImport(L.T("正在解压曲包…"), () => _importCts?.Cancel());
            SongPackage package;
            try
            {
                package = await _packages.ImportZipAsync(path, async () =>
                {
                    // What is left runs on the main thread and stops the card: it says so first.
                    if (_disposed) return;
                    _view.ShowImport(L.T("正在写入曲库…"), null);
                    await FileTaskPanel.DrawnAsync(token);
                }, token);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                if (!_disposed) ReportImportFailure(exception);
                return;
            }

            if (!_disposed) ReportImported(package);
        }

        internal void ImportFolder()
        {
            _view.SetStatus(L.T("请选择曲包文件夹…"));
            LibraryImport.PickFolder(path =>
            {
                if (string.IsNullOrEmpty(path))
                {
                    _view.SetStatus(L.T("已取消导入。"));
                    return;
                }

                StartImport(path, true);
            });
        }

        internal void StartImport(string path, bool isFolder)
        {
            _view.SetStatus(L.T("正在导入曲包…"));
            try
            {
                ReportImported(isFolder ? _packages.ImportFolder(path) : _packages.ImportZip(path));
            }
            catch (Exception exception)
            {
                ReportImportFailure(exception);
            }
        }

        private void ReportImported(SongPackage package)
        {
            if (package == null)
            {
                _view.SetStatus(L.T("无法导入曲包，请检查文件是否完整，以及是否包含有效的 manifest.json。"));
                UiSound.Play(UiCue.Error);
                return;
            }

            string name = package.Manifest != null && !string.IsNullOrWhiteSpace(package.Manifest.title)
                ? package.Manifest.title
                : L.T("未命名曲包");
            _view.SetStatus(L.T("已导入曲包：{0}", name));
            Refresh();
            SelectPlayed(package.RootDirectory);
            UiSound.Play(UiCue.Success);
        }

        private void ReportImportFailure(Exception exception)
        {
            _view.SetStatus(LibraryImport.DescribeFailure(exception));
            UiSound.Play(UiCue.Error);
        }

        internal void StartPlayback(SongPackageItem item, bool isAuto)
        {
            if (!_isStartingPlayback && LibraryModel.IsRandom(item))
            {
                DrawAndPlayAsync(isAuto).Forget();
                return;
            }

            if (_isStartingPlayback || item?.Entry == null)
            {
                return;
            }

            StartPlayback(item.Entry.RootDirectory, LibraryModel.BuildTitle(item), isAuto);
        }

        /// <summary>The songs 随机 draws from: what the list shows now, so a search or a group narrows them.</summary>
        private List<SongPackageItem> PlayableItems()
        {
            var playable = new List<SongPackageItem>();
            foreach (SongPackageItem item in _listing.Items)
            {
                if (LibraryModel.IsPlayable(item)) playable.Add(item);
            }

            return playable;
        }

        /// <summary>Draws a song, lets the list spin to it, and plays it.</summary>
        private async UniTaskVoid DrawAndPlayAsync(bool isAuto)
        {
            List<SongPackageItem> playable = PlayableItems();
            if (playable.Count == 0)
            {
                return;
            }

            SongPackageItem pick = _rotation.Pick(playable, _draw);
            _playbackCts?.Dispose();
            _playbackCts = new CancellationTokenSource();
            _isStartingPlayback = _drawing = true;
            // Decoding a song to measure it would make the list stutter.
            _loudness?.Stop();
            try
            {
                _view.SetStatus(L.T("正在随机抽取…"));
                await _view.SpinToAsync(pick, _playbackCts.Token);
                _drawing = false;
            }
            catch (Exception exception)
            {
                _isStartingPlayback = _drawing = false;
                if (_disposed) return;
                bool cancelled = exception is OperationCanceledException;
                if (!cancelled) Debug.LogException(exception);
                _view.SetStatus(cancelled ? L.T("已取消随机选曲。") : L.T("随机选曲失败，请检查运行日志。"));
                _loudness?.Start();
                return;
            }

            if (_disposed) return;
            _rotation.Accept(pick);
            _selected = pick;
            StartPlayback(pick.Entry.RootDirectory, LibraryModel.BuildTitle(pick), isAuto);
        }

        /// <summary>Starts a session for a package directory; used by rows and by 重试.</summary>
        private void StartPlayback(string packageDirectory, string title, bool isAuto, RankingSettlement retryFrom = null,
            PracticePlan practice = null, GhostReplay ghost = null)
        {
            _playbackCts?.Cancel();
            _playbackCts?.Dispose();
            _playbackCts = new CancellationTokenSource();
            PlayAsync(packageDirectory, title, isAuto, _playbackCts.Token, retryFrom, practice, ghost).Forget();
        }

        internal void OnCancelPlayback()
        {
            _playbackCts?.Cancel();
        }

        private async UniTaskVoid PlayAsync(
            string packageDirectory, string title, bool isAuto, CancellationToken cancellationToken, RankingSettlement retryFrom,
            PracticePlan practice, GhostReplay ghost)
        {
            _isStartingPlayback = true;
            // Decoding a song to measure it would compete with the live's own loading.
            _loudness?.Stop();
            bool started = false;
            try
            {
                _view.SetStatus(L.T("{0}：{1} — 准备中…", isAuto ? LibraryModes.AutoTitle : LibraryModes.ManualTitle, title));
                _view.ShowLoading(title, packageDirectory);
                PlayStartResult result = await _startPlay(
                    new PlayRequest(packageDirectory, isAuto, SceneManager.Scene.Library) {
                        RetryFrom = retryFrom,
                        ConstantScroll = ghost == null && (practice?.Review?.Original.ConstantScroll ?? LibraryModes.Enabled(LibraryMode.ConstantScroll)),
                        Death = ghost == null && practice == null && LibraryModes.Enabled(LibraryMode.Death),
                        Perfect = ghost == null && practice == null && LibraryModes.Enabled(LibraryMode.Perfect),
                        Practice = practice ?? (ghost == null && LibraryModes.Enabled(LibraryMode.Practice)
                            ? LibraryModes.FullSong() : null),
                        Ghost = ghost
                    },
                    cancellationToken,
                    message =>
                    {
                        _view.SetStatus(message);
                        _view.SetLoadingMessage(message);
                    });

                if (!result.Started)
                {
                    _view.HideLoading();
                    _view.SetStatus(result.Message);
                    if (result.Status == PlayStartStatus.Failed)
                    {
                        if (practice?.Review is { } review && (review.QueueIndex.HasValue || review.GhostSectionIndex.HasValue))
                            _view.ShowPracticeError(review.Original, result.Message);
                        else
                            _view.ShowResult(PlayResult.FromLoadError(title, isAuto, packageDirectory, result.Message));
                    }
                }
                else
                {
                    // The live scene unloads this page; keep the overlay until then so the
                    // transition does not flash an empty library behind the loading screen.
                    started = true;
                    _view.SetLoadingMessage(L.T("正在进入…"));
                }
            }
            catch (OperationCanceledException)
            {
                _view.HideLoading();
                _view.SetStatus(L.T("已取消开局。"));
            }
            catch (Exception exception)
            {
                _view.HideLoading();
                Debug.LogException(exception);
                _view.SetStatus(L.T("开局失败，请检查运行日志。"));
                UiSound.Play(UiCue.Error);
            }
            finally
            {
                _isStartingPlayback = false;
                if (!started)
                {
                    _loudness?.Start();
                }
            }
        }
    }
}
