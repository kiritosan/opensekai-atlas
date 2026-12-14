using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Packages;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using ApplicationLocalSettings = Sekai.ApplicationLocalSettings;
using UnityEngine.UI;

namespace OpenSekai.Tests.PlayMode
{
    /// <summary>
    /// The 随机 entry at the top of the library: 开始演奏 spins the list to a drawn song. The tests go back before that
    /// song's loading screen, so none of them enters a live.
    /// </summary>
    public sealed class LibraryRandomTests
    {
        private const float TIMEOUT_SECONDS = 15f;
        private static readonly string[] _titles = { "A", "B", "C" };

        private string _root;
        private LibraryScreen _screen;
        private ILibraryPage _originalPage;
        private GameObject _replaced;
        private ApplicationLocalSettings.RandomEntryPosition _savedPosition;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "OpenSekai-LibraryRandom-" + Guid.NewGuid().ToString("N"));
            var packages = new SongPackageManager(_root);
            string fixture = Path.GetFullPath(Path.Combine(Application.dataPath, "../Tools/fixtures/baseline_tap"));
            foreach (string title in _titles)
            {
                var package = packages.ImportFolder(fixture);
                package.Manifest.title = title;
                packages.SaveManifest(package, package.Manifest);
            }

            // These cases find 随机 in the first row; the setting itself is LibraryPresenterTests'.
            ApplicationLocalSettings local = ApplicationLocalSettings.LoadFromStorage();
            _savedPosition = local.LibraryRandomPosition;
            local.LibraryRandomPosition = ApplicationLocalSettings.RandomEntryPosition.Top;

            _originalPage = LibraryPageRegistry.Current;
            if (_originalPage is LibraryScreen shown && shown.gameObject.activeSelf)
            {
                _replaced = shown.gameObject;
                _replaced.SetActive(false);
            }

            _screen = LibraryScreen.Create(new OpenSekai.App.AppContext(packages, OpenSekai.Shared.Settings.LiveSettingsStore.Shared));
            Button("TopBar/Controls/ViewMode/List").onClick.Invoke();
            Canvas.ForceUpdateCanvases();
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_screen.gameObject);
            if (_originalPage != null) LibraryPageRegistry.Register(_originalPage);
            if (_replaced != null) _replaced.SetActive(true);
            _replaced = null;
            Directory.Delete(_root, true);
            ApplicationLocalSettings.LoadFromStorage().LibraryRandomPosition = _savedPosition;
        }

        private Button Button(string path) => _screen.transform.Find(path).GetComponent<Button>();

        private string Detail(string path) => _screen.transform.Find("Main/DetailColumn/Detail/" + path).GetComponent<TMP_Text>().text;

        private VirtualListView List => _screen.GetComponentsInChildren<VirtualListView>().Single();

        private static string TitleOf(RectTransform cell) => cell.Find("Body/Title").GetComponent<TMP_Text>().text;

        private bool IsBlocked
        {
            get
            {
                Transform blocker = _screen.transform.Find("DrawBlocker");
                return blocker != null && blocker.gameObject.activeSelf;
            }
        }

        private void SelectRandom()
        {
            RectTransform cell = List.CellAt(0);
            Assert.That(TitleOf(cell), Is.EqualTo("随机"), "set to the top, it comes before every song");
            cell.GetComponent<Button>().onClick.Invoke();
        }

        private static IEnumerator WaitFor(Func<bool> condition, string stage)
        {
            float deadline = Time.realtimeSinceStartup + TIMEOUT_SECONDS;
            while (!condition() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(condition(), Is.True, "timed out " + stage);
        }

        [UnityTest]
        public IEnumerator ItsDetailsAreQuestionMarks()
        {
            yield return null;
            SelectRandom();
            Assert.That(Detail("Info/Title"), Is.EqualTo("随机"));
            Assert.That(Detail("Info/Level"), Is.EqualTo("LV ??"));
            Assert.That(Detail("Info/Length"), Is.EqualTo("?:??"));
            foreach (string path in new[] { "Info/Difficulty/Label", "Info/Credit0", "Info/Credit1", "Info/Credit2", "Record/NoRecord/Title" })
                Assert.That(Detail(path), Is.EqualTo("???"), path);
            Assert.That(Button("Main/DetailColumn/Detail/Actions/Start").interactable, Is.True);
            Assert.That(Button("Main/DetailColumn/Detail/Actions/More").interactable, Is.False);

            List.CellAt(1).GetComponent<Button>().onClick.Invoke();
            Assert.That(Detail("Info/Title"), Is.EqualTo("A"));
            Assert.That(Button("Main/DetailColumn/Detail/Actions/More").interactable, Is.True);
        }

        [UnityTest]
        public IEnumerator StartingItSpinsTheListUntilASongIsShown([Values("List", "Grid")] string layout)
        {
            Button("TopBar/Controls/ViewMode/" + layout).onClick.Invoke();
            yield return null;
            SelectRandom();
            Button("Main/DetailColumn/Detail/Actions/Start").onClick.Invoke();
            Assert.That(IsBlocked, Is.True, "nothing else can be tapped while it spins");
            yield return WaitFor(() => List.FirstActiveIndex > _titles.Length, "running past the end of a short list");

            yield return WaitFor(() => _titles.Contains(Detail("Info/Title")), "stopping on a song");
            string drawn = Detail("Info/Title");
            RectTransform middle = Enumerable.Range(List.FirstActiveIndex, List.EndActiveIndex - List.FirstActiveIndex)
                .Select(List.CellAt).Where(cell => TitleOf(cell) == drawn)
                .OrderBy(cell => Mathf.Abs(OffCenter(cell))).First();
            Assert.That(Mathf.Abs(OffCenter(middle)), Is.LessThan(1f), "the song it names stands in the middle of the list");

            Assert.That(_screen.TryHandleBack(), Is.True);
            yield return WaitFor(() => !IsBlocked, "going back before the song starts");
            Assert.That(Detail("Info/Title"), Is.EqualTo("随机"));
            Assert.That(TitleOf(List.CellAt(0)), Is.EqualTo("随机"), "the list is its own length again");
            Assert.That(List.EndActiveIndex, Is.EqualTo(_titles.Length + 1));
        }

        private float OffCenter(RectTransform cell)
        {
            var viewport = (RectTransform)List.transform.Find("Viewport");
            Vector3 middle = viewport.InverseTransformPoint(cell.TransformPoint(cell.rect.center));
            return middle.y - viewport.rect.center.y;
        }

        [UnityTest]
        public IEnumerator BackDuringTheSpinStopsIt()
        {
            yield return null;
            SelectRandom();
            Button start = Button("Main/DetailColumn/Detail/Actions/Start");
            start.onClick.Invoke();
            yield return WaitFor(() => List.FirstActiveIndex > _titles.Length, "spinning");
            Assert.That(_screen.TryHandleBack(), Is.True);
            yield return WaitFor(() => !IsBlocked, "stopping");
            Assert.That(Detail("Info/Title"), Is.EqualTo("随机"));
            Assert.That(List.EndActiveIndex, Is.EqualTo(_titles.Length + 1));

            start.onClick.Invoke();
            Assert.That(IsBlocked, Is.True, "it can be drawn again at once");
            _screen.TryHandleBack();
            yield return WaitFor(() => !IsBlocked, "stopping again");
        }
    }
}
