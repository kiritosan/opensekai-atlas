using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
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
        private CancellationTokenSource _searchCts;
        private readonly LibraryModel _model = new LibraryModel();
        private IReadOnlyList<SongPackageItem> _items = Array.Empty<SongPackageItem>();
        internal IReadOnlyList<SongPackageItem> AtlasItems => _items;
        // The page's own copy, so a recorded run can update one package without touching the loader's.
        private Dictionary<string, CustomMusicScorePlayHistorySummary> _history =
            new Dictionary<string, CustomMusicScorePlayHistorySummary>(StringComparer.Ordinal);
        private LibraryListing _listing;
        private SongPackageItem _selected;
        private LibraryViewMode _viewMode = LibraryViewMode.List;
        private CancellationTokenSource _playbackCts;
        private bool _isStartingPlayback;
        private bool _disposed;

        /// <param name="view">The page to draw on.</param>
        /// <param name="packages">The package store the library lists.</param>
        /// <param name="startPlay">Starts a live session for a package.</param>
        /// <param name="loadHistory">Play history per score key, as cached; defaults to the history store.</param>
        /// <param name="reloadHistory">Rebuilds the cached history from the history file; defaults to the history store.</param>
        /// <param name="loudness">Measures songs left without a loudness after each reload; none when null.</param>
        /// <param name="persistBrowsePreferences">Whether to read and write this device's library preferences.</param>
        /// <param name="searchPause">Waits out a pause in typing; <see cref="SEARCH_PAUSE_MS"/> of real time by default.</param>
        internal LibraryPresenter(
            ILibraryView view,
            SongPackageManager packages,
            Func<PlayRequest, CancellationToken, Action<string>, UniTask<PlayStartResult>> startPlay,
            Func<IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary>> loadHistory = null,
            Action reloadHistory = null,
            LibraryLoudnessScanner loudness = null,
            bool persistBrowsePreferences = false,
            Func<CancellationToken, UniTask> searchPause = null)
        {
            _view = view;
            _packages = packages;
            _startPlay = startPlay;
            _loadHistory = loadHistory ?? CustomMusicScorePlayHistoryStorage.LoadSummaries;
            _reloadHistory = reloadHistory ?? (() => CustomMusicScorePlayHistoryStorage.ReloadSummaries());
            _loudness = loudness;
            _persistBrowsePreferences = persistBrowsePreferences;
            _searchPause = searchPause ??
                (token => UniTask.Delay(SEARCH_PAUSE_MS, DelayType.Realtime, PlayerLoopTiming.Update, token));
            if (_persistBrowsePreferences)
            {
                _model.SortKey = ReadPreference(SORT_PREFERENCE, _model.SortKey);
                _model.SetGroupKey(ReadPreference(GROUP_PREFERENCE, _model.GroupKey));
                _viewMode = ReadPreference(VIEW_PREFERENCE, _viewMode);
            }
            CustomMusicScorePlayHistoryStorage.Recorded += OnScoreRecorded;
            ChartRankCache.Changed += OnRankChanged;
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

        internal void SetGroupMode(LibraryGroupKey key)
        {
            _model.SetGroupKey(key);
            SavePreference(GROUP_PREFERENCE, key);
            Render();
        }

        /// <summary>Narrows the list to one group; null shows every group again.</summary>
        internal void SelectGroup(string group)
        {
            _model.SelectedGroup = group;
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

        private void SavePreference<T>(string key, T value) where T : struct, Enum
        {
            if (_persistBrowsePreferences) WritePreference(key, value);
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
            CancelPendingSearch();
            CustomMusicScorePlayHistoryStorage.Recorded -= OnScoreRecorded;
            ChartRankCache.Changed -= OnRankChanged;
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

        /// <summary>
        /// The refresh button: walks every package folder and rebuilds the score summaries from the
        /// history file, the one way back in sync with files changed outside the app.
        /// </summary>
        internal void Resync()
        {
            if (!_view.HasList)
            {
                return;
            }

            try
            {
                _packages.RescanItems();
                _reloadHistory();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                _view.SetStatus("刷新失败：" + exception.Message);
                UiSound.Play(UiCue.Error);
                return;
            }

            Refresh();
            if (_items.Count > 0)
            {
                _view.SetStatus("已重新读取曲库：" + _items.Count + " 首");
            }
        }

        /// <summary>Redraws the page from the caches; nothing is read from disk once they are loaded.</summary>
        internal void Refresh()
        {
            if (!_view.HasList)
            {
                return;
            }

            try
            {
                _items = _packages.LoadItems();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                _items = Array.Empty<SongPackageItem>();
                Render();
                _view.SetStatus("读取曲库失败：" + exception.Message);
                return;
            }

            IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> loaded = _loadHistory();
            if (loaded != null)
            {
                _history = new Dictionary<string, CustomMusicScorePlayHistorySummary>(StringComparer.Ordinal);
                foreach (KeyValuePair<string, CustomMusicScorePlayHistorySummary> pair in loaded)
                {
                    _history[pair.Key] = pair.Value;
                }
            }
            Render();
            _view.SetStatus(_items.Count == 0
                ? "还没有曲包。点「导入」添加，或把曲包文件夹放到 CustomMusicScores 目录后点「刷新」。"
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
            _listing = _model.Build(_items, _history);
            _selected = KeepSelection(_listing.Items, _selected);
            _view.Render(new LibraryViewState(_listing, _model.GroupKey, _model.SortKey, _viewMode, _selected, _history));
        }

        /// <summary>
        /// Keeps the selected package across a reload (items are new objects each time, so it is
        /// matched by folder) and falls back to the first row when it left the list.
        /// </summary>
        private static SongPackageItem KeepSelection(IReadOnlyList<SongPackageItem> items, SongPackageItem selected)
        {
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
                _view.SetStatus("找不到曲包文件夹，无法重试。");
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
                    _view.SetStatus("正在导出到 " + destination + " …");
                }
                else if (!destination.EndsWith(PACKAGE_EXTENSION, StringComparison.OrdinalIgnoreCase))
                {
                    // Some dialogs do not append the filter extension when the user typed one.
                    destination += PACKAGE_EXTENSION;
                }

                string written = _packages.ExportZip(item.Entry, destination);
                _view.SetStatus("已导出：" + written);
                UiSound.Play(UiCue.Success);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                _view.SetStatus("导出失败：" + exception.Message);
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
                _view.SetStatus("已删除曲包：" + title);
                Refresh();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                _view.SetStatus("曲包删除失败：" + exception.Message);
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
            _view.SetStatus("设置已保存。");
        }

        internal void ImportZip()
        {
            _view.SetStatus("请选择曲包文件（.zip / .oskp）…");
            LibraryImport.PickZip(path =>
            {
                if (_disposed) return;
                if (string.IsNullOrEmpty(path))
                {
                    _view.SetStatus("已取消导入。");
                    return;
                }

                StartImport(path, false);
            }, exception =>
            {
                if (_disposed) return;
                Debug.LogWarning("[LibraryImport] " + exception);
                _view.SetStatus("无法打开或读取曲包文件：" + exception.Message);
                UiSound.Play(UiCue.Error);
            });
        }

        internal void ImportFolder()
        {
            _view.SetStatus("请选择曲包文件夹…");
            LibraryImport.PickFolder(path =>
            {
                if (string.IsNullOrEmpty(path))
                {
                    _view.SetStatus("已取消导入。");
                    return;
                }

                StartImport(path, true);
            });
        }

        internal void StartImport(string path, bool isFolder)
        {
            _view.SetStatus("正在导入曲包…");
            try
            {
                SongPackage package = isFolder
                    ? _packages.ImportFolder(path)
                    : _packages.ImportZip(path);
                if (package == null)
                {
                    _view.SetStatus("无法导入曲包，请检查文件是否完整，以及是否包含有效的 manifest.json。");
                    UiSound.Play(UiCue.Error);
                    return;
                }

                string name = package.Manifest != null && !string.IsNullOrWhiteSpace(package.Manifest.title)
                    ? package.Manifest.title
                    : "未命名曲包";
                _view.SetStatus("已导入曲包：" + name);
                Refresh();
                SelectPlayed(package.RootDirectory);
                UiSound.Play(UiCue.Success);
            }
            catch (Exception exception)
            {
                _view.SetStatus(LibraryImport.DescribeFailure(exception));
                UiSound.Play(UiCue.Error);
            }
        }

        internal void StartPlayback(SongPackageItem item, bool isAuto)
        {
            if (_isStartingPlayback || item?.Entry == null)
            {
                return;
            }

            StartPlayback(item.Entry.RootDirectory, LibraryModel.BuildTitle(item), isAuto);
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
                _view.SetStatus((isAuto ? LibraryModes.AUTO_TITLE : LibraryModes.MANUAL_TITLE) + "：" + title + " — 准备中…");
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
                    _view.SetLoadingMessage("正在进入…");
                }
            }
            catch (OperationCanceledException)
            {
                _view.HideLoading();
                _view.SetStatus("已取消开局。");
            }
            catch (Exception exception)
            {
                _view.HideLoading();
                Debug.LogException(exception);
                _view.SetStatus("开局失败，请检查运行日志。");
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
