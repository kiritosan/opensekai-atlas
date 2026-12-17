using System.Linq;
using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Settings;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.Tests.EditMode
{
    /// <summary>
    /// The settings card's 语言 page: every language is a line of its own, so none can run off the screen as the
    /// items of a long dropdown did, and the one in force carries the check.
    /// </summary>
    public sealed class SettingsLanguagePageTests
    {
        private GameObject _canvas;
        private float _previousVolume;

        [SetUp]
        public void SetUp()
        {
            _previousVolume = UiSound.Volume;
            UiSound.Volume = 0f;
            _canvas = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            ((RectTransform)_canvas.transform).sizeDelta = new Vector2(1920f, 1080f);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_canvas);
            UiSound.Volume = _previousVolume;
        }

        [Test]
        public void EveryLanguageIsALineAndOneIsChecked()
        {
            var panel = LibrarySettingsPanel.Create(_canvas.transform, null);
            panel.Show();
            panel.SelectTab(LibrarySettingsPanel.SettingsTab.Language);

            GameObject page = Find(panel.gameObject, "Page-Language");
            var names = Languages.Offered(LocalizationStartup.Development).Select(language => "Row-" + language.NativeName).ToList();
            names.Insert(0, "Row-跟随系统");
            var rows = page.GetComponentsInChildren<RectTransform>(true).Where(rect => rect.name.StartsWith("Row-")).ToList();
            Assert.That(names, Is.SubsetOf(rows.Select(row => row.name).ToList()), "follow the system, then each language");
            Assert.That(rows.Count(row => names.Contains(row.name) && row.Find("CheckIcon").GetComponent<Image>().enabled), Is.EqualTo(1),
                "the language in force, and only it, is checked");
            Assert.That(rows.Where(row => names.Contains(row.name)).All(row => row.GetComponent<Button>() != null), Is.True,
                "the whole line picks the language");

            panel.SelectTab(LibrarySettingsPanel.SettingsTab.Display);
            Assert.That(Find(panel.gameObject, "Page-Display").GetComponentsInChildren<RectTransform>(true).Any(rect => rect.name == "Row-语言"),
                Is.False, "the display page no longer has a language dropdown");
            panel.Hide();
        }

        [Test]
        public void PickingAnotherLanguageAsksBeforeRestartingAndClosingKeepsTheOldOne()
        {
            var panel = LibrarySettingsPanel.Create(_canvas.transform, null);
            panel.Show();
            panel.SelectTab(LibrarySettingsPanel.SettingsTab.Language);
            string before = LiveSettingsStore.Shared.Load().LanguageId;
            LanguageInfo other = Languages.Find(L.Language.Code == "en" ? "ja" : "en");

            Find(panel.gameObject, "Row-" + other.NativeName).GetComponent<Button>().onClick.Invoke();
            GameObject dialog = Find(panel.gameObject, "LanguageSwitch");
            Assert.That(dialog.activeInHierarchy, Is.True, "a new language waits for the player to confirm the restart");
            L.Translation chosen = LocalizationStartup.Translation(other);
            Assert.That(chosen.T("重启并切换"), Is.Not.EqualTo(L.T("重启并切换")));
            Assert.That(dialog.GetComponentsInChildren<TextMeshProUGUI>(true).Select(text => text.text),
                Has.Member(chosen.T("切换到{0}", other.NativeName)).And.Member(chosen.T("重启并切换")),
                "it says what happens, in the language picked");
            Assert.That(LiveSettingsStore.Shared.Load().LanguageId, Is.EqualTo(before), "nothing is saved before the player confirms");

            panel.Hide();
            Assert.That(LiveSettingsStore.Shared.Load().LanguageId, Is.EqualTo(before), "closing keeps the language as it was");
            Assert.That(Find(panel.gameObject, "Row-" + other.NativeName).transform.Find("CheckIcon").GetComponent<Image>().enabled, Is.False);
        }

        private static GameObject Find(GameObject root, string name) =>
            root.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == name).gameObject;
    }
}
