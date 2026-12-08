using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Playback;
using UnityEngine;

namespace OpenSekai.Tests.EditMode
{
    public sealed class LibraryPresenterTests
    {
        private string _root;
        private SongPackageManager _packages;
        private View _view;
        private LibraryPresenter _presenter;
        private PlayRequest _request;
        private PlayStartStatus _status;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "OpenSekai-LibraryPresenter-" + Guid.NewGuid().ToString("N"));
            _packages = new SongPackageManager(Path.Combine(_root, "library"), Path.Combine(_root, "imports"));
            _view = new View();
            _status = PlayStartStatus.Started;
            _presenter = new LibraryPresenter(_view, _packages, StartPlayback);
        }

        [TearDown]
        public void TearDown()
        {
            _presenter.Dispose();
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Test]
        public void BrowsePreferencesDefaultAndSurviveReopening()
        {
            string[] keys = { "library.group", "library.sort", "library.view" };
            var saved = keys.Where(PlayerPrefs.HasKey).ToDictionary(key => key, key => PlayerPrefs.GetString(key));
            try
            {
                foreach (string key in keys) PlayerPrefs.DeleteKey(key);
                using (var first = new LibraryPresenter(_view, _packages, StartPlayback, persistBrowsePreferences: true))
                {
                    first.Refresh();
                    Assert.That(_view.State.GroupKey, Is.EqualTo(LibraryGroupKey.None));
                    Assert.That(_view.State.SortKey, Is.EqualTo(LibrarySortKey.Title));
                    Assert.That(_view.State.ViewMode, Is.EqualTo(LibraryViewMode.List));
                    first.SetGroupMode(LibraryGroupKey.Difficulty);
                    first.SetSort(LibrarySortKey.Level);
                    first.SetViewMode(LibraryViewMode.Grid);
                }

                using var reopened = new LibraryPresenter(_view, _packages, StartPlayback, persistBrowsePreferences: true);
                reopened.Refresh();
                Assert.That(_view.State.GroupKey, Is.EqualTo(LibraryGroupKey.Difficulty));
                Assert.That(_view.State.SortKey, Is.EqualTo(LibrarySortKey.Level));
                Assert.That(_view.State.ViewMode, Is.EqualTo(LibraryViewMode.Grid));
            }
            finally
            {
                foreach (string key in keys)
                {
                    if (saved.TryGetValue(key, out string value)) PlayerPrefs.SetString(key, value);
                    else PlayerPrefs.DeleteKey(key);
                }

                PlayerPrefs.Save();
            }
        }

        [Test]
        public void ASearchTypedQuicklyFiltersOnceTypingPauses()
        {
            AddPackage("alpha", "Alpha", 1);
            AddPackage("zeta", "Zeta", 9);
            var pauses = new List<UniTaskCompletionSource>();
            using var presenter = new LibraryPresenter(_view, _packages, StartPlayback, searchPause: token =>
            {
                var pause = new UniTaskCompletionSource();
                token.Register(() => pause.TrySetCanceled(token));
                pauses.Add(pause);
                return pause.Task;
            });
            presenter.Refresh();
            int before = _view.Renders;

            foreach (string text in new[] { "z", "ze", "zet" }) presenter.SetSearch(text);
            Assert.That(_view.Renders, Is.EqualTo(before), "nothing redraws while letters keep coming");
            foreach (var pause in pauses) pause.TrySetResult();
            Assert.That(_view.Renders, Is.EqualTo(before + 1), "only the last pause redraws");
            Assert.That(_view.Items.Select(item => item.Entry.Manifest.id), Is.EqualTo(new[] { "zeta" }));

            presenter.SetSearch("");
            Assert.That(_view.Renders, Is.EqualTo(before + 2), "clearing the box shows everything at once");
            Assert.That(_view.Items, Has.Count.EqualTo(2));
        }

        [Test]
        public void RefreshSortsByTitleAndCanSortByLevel()
        {
            AddPackage("alpha", "Alpha", 1);
            AddPackage("zeta", "Zeta", 9);
            _presenter.Refresh();
            Assert.That(_view.Items.Select(item => item.Entry.Manifest.id), Is.EqualTo(new[] { "alpha", "zeta" }));

            _presenter.SetSort(LibrarySortKey.Level);
            Assert.That(_view.State.SortKey, Is.EqualTo(LibrarySortKey.Level));
            Assert.That(_view.Items.Select(item => item.Entry.Manifest.id), Is.EqualTo(new[] { "zeta", "alpha" }));
        }

        [Test]
        public void RankGroupsFollowThePublisherVerdictForEachInstalledCopy()
        {
            string key = "UnCh-" + Guid.NewGuid().ToString("N");
            string source = JsonConvert.SerializeObject(new { server = "https://untitledcharts.com", name = key });
            foreach (string id in new[] { "original", "edited", "other-level", "local" })
            {
                string folder = AddPackage(id, id, id == "other-level" ? 20 : 30);
                File.WriteAllText(Path.Combine(folder, "score.json"), id == "edited" ? "edited" : "original");
                if (id != "local") File.WriteAllText(Path.Combine(folder, "sonolus-source.json"), source);
            }

            _presenter.Refresh();
            _presenter.SetGroupMode(LibraryGroupKey.RankStatus);
            _presenter.SelectGroup("待确认");
            Assert.That(_view.Items, Has.Count.EqualTo(3));
            var original = _view.Items.Single(item => item.Entry.Manifest.id == "original");
            try
            {
                ChartRankCache.Save(key, ChartRankCache.FromWeb("quality", 30, original.ScoreKey));
                var listing = _view.State.Listing;
                Assert.That(listing.SelectedGroup, Is.Null);
                Assert.That(listing.Groups.Select(group => group.Name), Is.EqualTo(new[] { "Ranked", "Unranked" }));
                Assert.That(listing.Groups.Select(group => group.Count), Is.EqualTo(new[] { 1, 3 }));
                _presenter.SelectGroup("Ranked");
                Assert.That(_view.Items.Single(), Is.SameAs(original));

                ChartRankCache.Save(key, ChartRankCache.FromWeb("abstract", 30, original.ScoreKey));
                Assert.That(_view.State.Listing.Groups.Single().Name, Is.EqualTo("Unranked"));
                Assert.That(_view.Items, Has.Count.EqualTo(4));

                // Without rank groups the list stays put; the RANKED tags and the 详情 button still redraw.
                _presenter.SetGroupMode(LibraryGroupKey.None);
                _view.RefreshedRanks.Clear();
                ChartRankCache.Save(key, ChartRankCache.FromWeb("quality", 30, original.ScoreKey));
                Assert.That(_view.RefreshedRanks, Is.EqualTo(new[] { key }));
                Assert.That(LibraryModel.IsRanked(original), Is.True);
                Assert.That(LibraryModel.IsRanked(_view.Items.Single(item => item.Entry.Manifest.id == "edited")), Is.False);
                Assert.That(LibraryModel.IsRanked(_view.Items.Single(item => item.Entry.Manifest.id == "other-level")), Is.False);
            }
            finally
            {
                File.Delete(Path.Combine(Application.persistentDataPath, "ChartRanks", key + ".json"));
            }
        }

        [Test]
        public void ImportedSortUsesTheRecordedTimeEvenAfterAnEarlierPackageIsEdited()
        {
            AddPackage("alpha", "Alpha", 1, DateTimeOffset.UnixEpoch.AddDays(1));
            string newer = AddPackage("zeta", "Zeta", 9, DateTimeOffset.UnixEpoch.AddDays(2));
            File.SetLastWriteTimeUtc(Path.Combine(newer, "manifest.json"), DateTime.UnixEpoch);
            Directory.SetLastWriteTimeUtc(newer, DateTime.UnixEpoch);

            _presenter.Refresh();
            _presenter.SetSort(LibrarySortKey.Imported);

            Assert.That(_view.Items.Select(item => item.Entry.Manifest.id), Is.EqualTo(new[] { "zeta", "alpha" }));
        }

        [Test]
        public void SelectSwitchesOnEveryClickWithoutACooldown()
        {
            AddPackage("alpha", "Alpha", 1);
            AddPackage("beta", "Beta", 2);
            AddPackage("gamma", "Gamma", 3);
            var presenter = new LibraryPresenter(_view, _packages, StartPlayback);
            try
            {
                presenter.Refresh();
                SongPackageItem[] items = _view.Items.ToArray();

                presenter.Select(items[1]);
                presenter.Select(items[2]);
                Assert.That(_view.Selected, Is.SameAs(items[2]), "a quick second click still switches");
            }
            finally
            {
                presenter.Dispose();
            }
        }

        [TestCase(0f, 120f, 52.5f)]
        [TestCase(0f, 15f, 0f)]
        [TestCase(0f, 8f, 0f)]
        [TestCase(30f, 120f, 30f)]
        [TestCase(200f, 120f, 52.5f)]
        public void PreviewStartsAtTheManifestPointOrTheMiddleFifteenSeconds(float manifestStart, float length, float expected)
        {
            Assert.That(LibraryPreview.PreviewStart(manifestStart, length), Is.EqualTo(expected).Within(1e-4f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RowPlaybackUsesThePackageAndRequestedMode(bool isAuto)
        {
            string folder = AddPackage("track", "Track", 1);
            _presenter.Refresh();
            _presenter.StartPlayback(_view.Selected, isAuto);

            Assert.That(_request.PackageDirectory, Is.EqualTo(folder));
            Assert.That(_request.IsAuto, Is.EqualTo(isAuto));
            Assert.That(_request.ReturnScene, Is.EqualTo(Sekai.SceneManager.Scene.Library));
            Assert.That(_view.LoadingMessage, Is.EqualTo("正在进入…"));
        }

        [Test]
        public void FailedStartShowsAResultThatCanRetryTheSameRequest()
        {
            string folder = AddPackage("track", "Track", 1);
            _presenter.Refresh();
            _status = PlayStartStatus.Failed;
            _presenter.StartPlayback(_view.Selected, true);

            Assert.That(_view.Result.Kind, Is.EqualTo(PlayResultKind.LoadError));
            Assert.That(_view.Loading, Is.False);
            Assert.That(_view.Status, Is.EqualTo("test result"));
            _status = PlayStartStatus.Started;
            _presenter.OnResultRetry(_view.Result);

            Assert.That(_request.PackageDirectory, Is.EqualTo(folder));
            Assert.That(_request.IsAuto, Is.True);
            Assert.That(_view.Loading, Is.True);
        }

        [Test]
        public void FolderImportRefreshesTheLibraryFromTheExistingPackageStore()
        {
            _presenter.StartImport(Path.GetFullPath("Tools/fixtures/baseline_tap"), true);

            Assert.That(_view.Items.Single().Entry.Manifest.id, Is.EqualTo("codexbaseline20261101tap"));
            Assert.That(_view.Items.Single().HasScore, Is.True);
            Assert.That(_view.Items.Single().HasAudio, Is.True);
        }

        [Test]
        public void ImportSelectsTheImportedPackage()
        {
            AddPackage("alpha", "Alpha", 1);
            AddPackage("zeta", "Zeta", 9);
            _presenter.Refresh();
            Assert.That(_view.Selected.Entry.Manifest.id, Is.Not.EqualTo("codexbaseline20261101tap"));

            _presenter.StartImport(Path.GetFullPath("Tools/fixtures/baseline_tap"), true);

            Assert.That(_view.Selected.Entry.Manifest.id, Is.EqualTo("codexbaseline20261101tap"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ImportWithoutAManifestReportsFailureAndKeepsTheLibrary(bool isFolder)
        {
            AddPackage("track", "Track", 1);
            _presenter.Refresh();
            string folder = Path.Combine(_root, "no-manifest");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "readme.txt"), "No chart package here.");
            string path = folder;
            if (!isFolder)
            {
                path = Path.Combine(_root, "no-manifest.zip");
                ZipFile.CreateFromDirectory(folder, path);
            }

            _presenter.StartImport(path, isFolder);

            Assert.That(_view.Status, Does.StartWith("无法导入曲包").And.Contain("manifest.json"));
            Assert.That(_view.Items.Single().Entry.Manifest.id, Is.EqualTo("track"));
            Assert.That(_packages.LoadItems().Count, Is.EqualTo(1));
        }

        [Test]
        public void ARecordedRunUpdatesOnlyThatPackageWithoutReloadingHistory()
        {
            // Different charts, so the two packages get different score keys.
            File.WriteAllText(Path.Combine(AddPackage("alpha", "Alpha", 1), "score.json"), "{\"chart\":\"alpha\"}");
            File.WriteAllText(Path.Combine(AddPackage("zeta", "Zeta", 9), "score.json"), "{\"chart\":\"zeta\"}");
            int loads = 0;
            var presenter = new LibraryPresenter(_view, _packages, StartPlayback, () =>
            {
                loads++;
                return new Dictionary<string, CustomMusicScorePlayHistorySummary>();
            });
            try
            {
                presenter.Refresh();
                SongPackageItem alpha = _view.Items.Single(item => item.Entry.Manifest.id == "alpha");
                SongPackageItem zeta = _view.Items.Single(item => item.Entry.Manifest.id == "zeta");
                var summaries = new Dictionary<string, CustomMusicScorePlayHistorySummary>(StringComparer.Ordinal);
                CustomMusicScorePlayHistorySummary summary = CustomMusicScorePlayHistoryStorage.Fold(summaries,
                    new CustomMusicScorePlayHistoryRecord { ScoreKey = zeta.ScoreKey, TotalScore = 500, PlayedAtUtc = "2026-11-16T00:00:00Z" });

                presenter.OnScoreRecorded(zeta.ScoreKey, summary);

                Assert.That(loads, Is.EqualTo(1), "the history is not loaded again");
                Assert.That(_view.RefreshedScores, Is.EqualTo(new[] { zeta.ScoreKey }));
                Assert.That(LibraryModel.SummaryOf(zeta, _view.State.History).Best.TotalScore, Is.EqualTo(500));
                Assert.That(LibraryModel.SummaryOf(alpha, _view.State.History), Is.Null);
            }
            finally
            {
                presenter.Dispose();
            }
        }

        [Test]
        public void TheRefreshButtonRescansFoldersAndReloadsHistoryWhileOpeningReadsTheCache()
        {
            AddPackage("alpha", "Alpha", 1);
            int reloads = 0;
            var presenter = new LibraryPresenter(_view, _packages, StartPlayback,
                () => new Dictionary<string, CustomMusicScorePlayHistorySummary>(), () => reloads++);
            try
            {
                presenter.Refresh();
                AddPackage("zeta", "Zeta", 9);

                presenter.Refresh();
                Assert.That(_view.Items, Has.Count.EqualTo(1), "a plain refresh reads the cache");
                Assert.That(reloads, Is.Zero);

                presenter.Resync();
                Assert.That(_view.Items, Has.Count.EqualTo(2));
                Assert.That(reloads, Is.EqualTo(1));
            }
            finally
            {
                presenter.Dispose();
            }
        }

        [Test]
        public void AResultSelectsAndRevealsThePackageThatWasPlayed()
        {
            AddPackage("alpha", "Alpha", 1);
            string zeta = AddPackage("zeta", "Zeta", 9);
            _presenter.Refresh();
            Assert.That(_view.Selected.Entry.Manifest.id, Is.EqualTo("alpha"), "a rebuilt page starts on the first row");

            _presenter.ShowResult(PlayResult.FromLoadError("Zeta", false, zeta, "test"));

            Assert.That(_view.Selected.Entry.Manifest.id, Is.EqualTo("zeta"));
            Assert.That(_view.Revealed, Is.SameAs(_view.Selected));
            Assert.That(_view.Result, Is.Not.Null);
        }

        private string AddPackage(string id, string title, int level, DateTimeOffset? importedAt = null)
        {
            string folder = Path.Combine(_packages.RootDirectory, id);
            Directory.CreateDirectory(folder);
            var manifest = new SongPackageManifest { id = id, title = title, playLevel = level, importedAtUtc = importedAt };
            File.WriteAllText(Path.Combine(folder, "manifest.json"), JsonConvert.SerializeObject(manifest));
            return folder;
        }

        private UniTask<PlayStartResult> StartPlayback(PlayRequest request, CancellationToken token, Action<string> progress)
        {
            _request = request;
            progress("test progress");
            return UniTask.FromResult(new PlayStartResult(_status, "test result"));
        }

        private sealed class View : ILibraryView
        {
            public bool HasList => true;
            internal LibraryViewState State { get; private set; }
            internal IReadOnlyList<SongPackageItem> Items => State.Listing.Items;
            internal SongPackageItem Selected { get; private set; }
            internal string Status { get; private set; }
            internal PlayResult Result { get; private set; }
            internal string LoadingMessage { get; private set; }
            internal bool Loading { get; private set; }

            internal SongPackageItem Revealed { get; private set; }

            public void SetSelection(SongPackageItem selected, bool reveal = false)
            {
                Selected = selected;
                if (reveal) Revealed = selected;
            }

            public void SetStatus(string message) => Status = message;
            public void ShowSettings() { }
            public void ShowResult(PlayResult result) => Result = result;
            public void ShowPracticeError(PlayResult result, string message) => SetStatus(message);
            public void ShowLoading(string title, string packageDirectory) => Loading = true;
            public void HideLoading() => Loading = false;
            public void SetLoadingMessage(string message) => LoadingMessage = message;
            public void ShowActions(SongPackageItem item, Action export, Action delete) { }
            internal List<string> RefreshedScores { get; } = new List<string>();
            public void RefreshScore(string scoreKey) => RefreshedScores.Add(scoreKey);
            internal List<string> RefreshedRanks { get; } = new List<string>();
            public void RefreshRank(string rankKey) => RefreshedRanks.Add(rankKey);

            internal int Renders { get; private set; }

            public void Render(LibraryViewState state)
            {
                Renders++;
                State = state;
                Selected = state.Selected;
            }
        }
    }
}
