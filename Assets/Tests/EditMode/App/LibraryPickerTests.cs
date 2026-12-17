using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenSekai.App.Library;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Packages;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.Tests.EditMode
{
    /// <summary>
    /// The chart picker of 剪辑 and 段位: the library's browsing half on a card, its rows narrower than
    /// the library's list column and its grid three jackets wide, the search box on top beside the close button.
    /// </summary>
    public sealed class LibraryPickerTests
    {
        private static readonly string[] _preferences = new[] { "picker.sort", "picker.group", "picker.view" }
            .Concat(LibraryModel.SortKeys.Select(key => LibraryPresenter.DirectionPreference("picker.sort", key))).ToArray();

        private readonly List<SongPackageItem> _picked = new List<SongPackageItem>();
        private readonly Dictionary<string, string> _savedPreferences = new Dictionary<string, string>();
        private string _root;
        private GameObject _canvas;
        private float _previousVolume;
        private DanLibraryPicker _picker;
        private SongPackageItem[] _items;

        [SetUp]
        public void SetUp()
        {
            _previousVolume = UiSound.Volume;
            UiSound.Volume = 0f;
            foreach (string key in _preferences)
            {
                if (PlayerPrefs.HasKey(key)) _savedPreferences[key] = PlayerPrefs.GetString(key);
                PlayerPrefs.DeleteKey(key);
            }

            _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "OpenSekai-LibraryPicker-" + Guid.NewGuid().ToString("N"))).FullName;
            _canvas = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            ((RectTransform)_canvas.transform).sizeDelta = new Vector2(1920f, 1080f);
            _picked.Clear();
            string[] titles = { "Alpha", "Beta", "Gamma", "Delta", "Epsilon", "Zeta", "Eta" };
            _items = titles.Select((title, i) => Song(title, i, playable: true))
                .Append(Song("Silent", 99, playable: false)).ToArray();
            _picker = new DanLibraryPicker((RectTransform)_canvas.transform, _picked.Add, LibraryModel.IsPlayable,
                () => new Dictionary<string, CustomMusicScorePlayHistorySummary>());
        }

        [TearDown]
        public void TearDown()
        {
            _picker.Dispose();
            UnityEngine.Object.DestroyImmediate(_canvas);
            UiSound.Volume = _previousVolume;
            foreach (string key in _preferences)
            {
                if (_savedPreferences.TryGetValue(key, out string value)) PlayerPrefs.SetString(key, value);
                else PlayerPrefs.DeleteKey(key);
            }

            _savedPreferences.Clear();
            PlayerPrefs.Save();
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public void TheSearchBoxHeadsTheCardBesideTheCloseButtonAndNoBackButton()
        {
            _picker.Show(() => _items);
            Assert.That(_picker.IsOpen, Is.True);
            var card = (RectTransform)_canvas.transform.Find("DanLibraryPicker/Frame/Card");
            var search = (RectTransform)card.Find("Search");
            var close = (RectTransform)card.Find("Close");
            Assert.That(Center(card, search).x, Is.LessThan(Center(card, close).x), "the close button is right of the search box");
            Assert.That(Center(card, search).y, Is.EqualTo(Center(card, close).y).Within(1f), "on one line");
            Assert.That(card.Find("Title").gameObject.activeSelf, Is.False, "the search box takes the title's place");

            var bar = (RectTransform)card.Find("Body/TopBar");
            Assert.That(Center(card, bar).y, Is.LessThan(Center(card, search).y), "the library's controls come under it");
            Assert.That(bar.Find("Title"), Is.Null, "no page title, only the count");
            Assert.That(Text(bar, "Count"), Is.EqualTo("7 首"), "only the charts that can be picked");
            Assert.That(bar.Find("Back"), Is.Null, "the library's back button is left out");

            card.Find("Close").GetComponent<Button>().onClick.Invoke();
            Assert.That(_picker.IsOpen, Is.False);
        }

        [Test]
        public void RowsAreNarrowerThanTheLibrarysAndTheGridHoldsThreeJackets()
        {
            _picker.Show(() => _items);
            Assert.That(Cells("Rows").Count, Is.EqualTo(1), "opening binds the cells one a frame");
            Settle();
            List<RectTransform> rows = Cells("Rows");
            Assert.That(rows.Count, Is.EqualTo(7));
            // The library's list column is 48% of the page inside its margins.
            float libraryColumn = (1920f - 2f * LibraryTheme.Spacing.PAGE_MARGIN) * 0.48f;
            Assert.That(rows[0].sizeDelta.x, Is.LessThan(libraryColumn * 0.85f));
            Color card = _canvas.transform.Find("DanLibraryPicker/Frame/Card/Surface").GetComponent<Image>().color;
            foreach (RectTransform row in rows)
            {
                Assert.That(row.Find("Body/Background").GetComponent<Image>().color, Is.Not.EqualTo(card), "a row stands out from the card");
            }

            Button grid = _canvas.transform.Find("DanLibraryPicker/Frame/Card/Body/TopBar/Controls/ViewMode/Grid").GetComponent<Button>();
            grid.onClick.Invoke();
            Settle();
            List<RectTransform> tiles = Cells("Tiles");
            Assert.That(tiles.Count, Is.EqualTo(7));
            Assert.That(tiles.Select(tile => tile.anchoredPosition.x).Distinct().Count(), Is.EqualTo(DanLibraryPicker.GRID_COLUMNS));
            Assert.That(tiles.GroupBy(tile => Mathf.Round(tile.anchoredPosition.y)).Max(row => row.Count()), Is.EqualTo(3),
                "three jackets a row");
            Assert.That(Cells("Rows"), Is.Empty, "the rows gave their cells back");
            Assert.That(PlayerPrefs.GetString("picker.view"), Is.EqualTo(nameof(LibraryViewMode.Grid)), "the picker keeps its own layout");
        }

        [Test]
        public void TheSortListSwitchesDirectionAndStaysOpen()
        {
            _picker.Show(() => _items);
            Settle();
            Transform sort = _canvas.transform.Find("DanLibraryPicker/Frame/Card/Body/TopBar/Controls/Dropdown-排序");
            Assert.That(sort.Find("Chevron").gameObject.activeSelf, Is.False, "the arrow takes the chevron's place");
            Vector3 ascending = sort.Find("Direction").right;

            sort.GetComponent<Button>().onClick.Invoke();
            Transform panel = _canvas.transform.Find("DanLibraryPicker/Overlay/DropdownPopup/Panel");
            var track = (RectTransform)panel.Find("Direction");
            var option = (RectTransform)panel.Find("Option0");
            Assert.That(option.offsetMax.y, Is.LessThan(track.offsetMin.y), "the options start below the switch");
            track.Find(nameof(LibrarySortDirection.Descending)).GetComponent<Button>().onClick.Invoke();
            Settle();

            Assert.That(_picker.Browser.SortDropdown.IsOpen, Is.True);
            Assert.That(sort.Find("Direction").right.y, Is.EqualTo(-ascending.y).Within(1e-4f), "the arrow turned over");
            Assert.That(ascending.y, Is.GreaterThan(0.9f), "titles start ascending, the arrow up");
            Assert.That(_picker.Browser.RowList.CellAt(0).GetComponentsInChildren<TextMeshProUGUI>().Select(text => text.text),
                Does.Contain("Zeta"));
            Assert.That(PlayerPrefs.GetString("picker.sort.Title"), Is.EqualTo(nameof(LibrarySortDirection.Descending)));

            panel.Find("Option1").GetComponent<Button>().onClick.Invoke();
            Assert.That(_picker.Browser.SortDropdown.IsOpen, Is.False, "picking a key still closes the list");
        }

        [Test]
        public void TheCaptionsGiveTheirRoomToAChoiceThatWouldNotFit()
        {
            _picker.Show(() => _items);
            var controls = (RectTransform)_canvas.transform.Find("DanLibraryPicker/Frame/Card/Body/TopBar/Controls");
            ILibraryBrowseHost host = _picker;
            float start = controls.offsetMin.x;

            // As wide as the controls are on a 4:3 screen with a library in the hundreds.
            void Narrow() => controls.offsetMax = new Vector2(start + 479f - ((RectTransform)controls.parent).rect.width, controls.offsetMax.y);
            bool[] Captions() => new[] { "分组", "排序" }
                .Select(name => controls.Find("Dropdown-" + name + "/Caption").GetComponent<TextMeshProUGUI>().color.a > 0f).ToArray();

            LayoutRebuilder.ForceRebuildLayoutImmediate(controls);
            host.SetGroupMode(LibraryGroupKey.None);
            Assert.That(Captions(), Is.All.True, "不分组 and 标题 fit beside their captions");

            Narrow();
            LayoutRebuilder.ForceRebuildLayoutImmediate(controls);
            Assert.That(controls.rect.width, Is.EqualTo(479f).Within(0.5f));
            foreach (LibrarySortKey key in LibraryModel.SortKeys)
            {
                host.SetSort(key);
                Assert.That(Captions(), Is.All.False);
                foreach (string name in new[] { "分组", "排序" })
                {
                    var value = controls.Find("Dropdown-" + name + "/Value").GetComponent<TextMeshProUGUI>();
                    Assert.That(value.GetPreferredValues(value.text).x, Is.LessThanOrEqualTo(value.rectTransform.rect.width), value.text);
                }
            }
        }

        [Test]
        public void TheSearchNarrowsTheListAndATapPicksTheChart()
        {
            _picker.Show(() => _items);
            Settle();
            _picker.Search.text = "gam";
            Settle();
            List<RectTransform> rows = Cells("Rows");
            Assert.That(rows.Count, Is.EqualTo(1));
            rows[0].GetComponent<Button>().onClick.Invoke();
            Assert.That(_picked.Single().Entry.Manifest.title, Is.EqualTo("Gamma"));

            _picker.Close();
            Assert.That(_picker.Browser.RowList.ActiveCellCount, Is.Zero, "a closed card gives its cells back");
            _picker.Show(() => _items, _items[5]);
            Assert.That(_picker.Search.text, Is.Empty, "it opens on the whole library again");
            Settle();
            Assert.That(Cells("Rows").Count, Is.EqualTo(7));
        }

        [Test]
        public void ALibraryWithoutCandidatesIsNotCalledEmpty()
        {
            _picker.Show(() => _items.Where(item => !LibraryModel.IsPlayable(item)).ToArray());
            var empty = _canvas.transform.Find("DanLibraryPicker/Frame/Card/Body/ListColumn/ListArea/Empty").GetComponent<TextMeshProUGUI>();
            Assert.That(empty.gameObject.activeSelf, Is.True);
            Assert.That(empty.text, Is.EqualTo(DanLibraryPicker.NoDanCandidates), "the library has packages, none this card can take");

            Assert.That(_picker.Back(), Is.EqualTo(UiCue.Close), "the back key closes the card and says so");
            Assert.That(_picker.IsOpen, Is.False);

            _picker.Show(Array.Empty<SongPackageItem>);
            Assert.That(empty.text, Is.EqualTo(LibraryBrowser.NoPackages));
            _picker.Close();
        }

        /// <summary>What the frames after opening do: bind the list's cells to the end.</summary>
        private void Settle()
        {
            while (!_picker.Browser.ActiveList.BindNextVisibleCell()) { }
        }

        private SongPackageItem Song(string title, int level, bool playable)
        {
            var manifest = new SongPackageManifest { title = title, userName = "Charter", musicDifficultyType = "master", playLevel = 20 + level };
            return new SongPackageItem(new SongPackage(Path.Combine(_root, title), manifest), default, true, true, playable, false, default,
                "key-" + title);
        }

        private List<RectTransform> Cells(string list) =>
            _canvas.transform.Find("DanLibraryPicker/Frame/Card/Body/ListColumn/ListArea/" + list + "/Viewport/Content")
                .Cast<RectTransform>().Where(cell => cell.gameObject.activeSelf).ToList();

        private static Vector2 Center(RectTransform card, RectTransform rect) =>
            card.InverseTransformPoint(rect.TransformPoint(rect.rect.center));

        private static string Text(Transform parent, string name) => parent.Find(name).GetComponent<TextMeshProUGUI>().text;
    }
}
