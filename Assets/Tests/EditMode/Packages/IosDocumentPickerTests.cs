using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using OpenSekai.App.Library;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenSekai.Tests.EditMode.Packages
{
    /// <summary>
    /// The iOS picker's two safeguards that need no device: an answer that never comes ends as a cancel
    /// and frees the plugin, and only the copy the picker made is ever deleted.
    /// </summary>
    public sealed class IosDocumentPickerTests
    {
        private float _now;
        private bool _pluginBusy;
        private int _resets;

        [SetUp]
        public void SetUp()
        {
            _now = 100f;
            _pluginBusy = true;
            _resets = 0;
        }

        [Test]
        public void APickerStillShownIsWaitedFor()
        {
            IosPickWatch<string> watch = Watch();
            for (int i = 0; i < 300; i++)
            {
                _now += 1f;
                watch.Tick();
            }

            Assert.That(watch.Result.IsCompleted, Is.False, "a slow player is not cut off");
            watch.Complete("/tmp/picked.zip");
            Assert.That(watch.Result.Result, Is.EqualTo("/tmp/picked.zip"));
            Assert.That(_resets, Is.Zero);
        }

        [Test]
        public void AnIdlePluginWithoutAnAnswerEndsAsACancelAfterTheGrace()
        {
            IosPickWatch<bool> watch = new IosPickWatch<bool>(false) { Clock = () => _now, PluginBusy = () => _pluginBusy, ResetPlugin = () => _resets++ };
            watch.Tick();
            _pluginBusy = false;
            _now += 1f;
            watch.Tick();
            _now += IosPickWatch<bool>.RESULT_GRACE_SECONDS - 2f;
            watch.Tick();
            Assert.That(watch.Result.IsCompleted, Is.False, "its answer may still be on the way");

            LogAssert.Expect(LogType.Warning, new Regex("went idle without an answer"));
            _now += 2f;
            watch.Tick();
            Assert.That(watch.Result.IsCompleted, Is.True);
            Assert.That(watch.Result.Result, Is.False, "an export nobody answered counts as not saved");
            Assert.That(_resets, Is.EqualTo(1));

            watch.Complete(true);
            Assert.That(watch.Result.Result, Is.False, "a late answer does not change it");
        }

        [Test]
        public void APickPastItsDeadlineEndsAndFreesThePlugin()
        {
            IosPickWatch<string> watch = Watch();
            watch.Tick();
            LogAssert.Expect(LogType.Warning, new Regex("before its deadline"));
            _now += IosPickWatch<string>.DEADLINE_SECONDS;
            watch.Tick();
            Assert.That(watch.Result.IsCompleted, Is.True);
            Assert.That(watch.Result.Result, Is.Null);
            Assert.That(_resets, Is.EqualTo(1), "so the next pick is not refused as busy");
        }

        [Test]
        public void OnlyTheCopyThePickerMadeIsTheCallersToDelete()
        {
            string temp = Path.Combine(Path.GetTempPath(), "OpenSekai-IosPicker");
            string[] roots = { temp };
            Assert.That(IosDocumentPicker.IsPickedCopy(Path.Combine(temp, "app-Inbox", "pack.zip"), roots), Is.True);
            Assert.That(IosDocumentPicker.IsPickedCopy(Path.Combine(temp, "pack.zip"), roots), Is.True);
            Assert.That(IosDocumentPicker.IsPickedCopy(temp, roots), Is.False, "not the folder itself");
            Assert.That(IosDocumentPicker.IsPickedCopy(temp + "-other" + Path.DirectorySeparatorChar + "pack.zip", roots), Is.False,
                "a folder whose name only starts the same");
            Assert.That(IosDocumentPicker.IsPickedCopy(Path.Combine(temp, "..", "Documents", "pack.zip"), roots), Is.False,
                "a path that climbs out");
            Assert.That(IosDocumentPicker.IsPickedCopy(Path.Combine(Application.dataPath, "pack.zip"), roots), Is.False);
            Assert.That(IosDocumentPicker.IsPickedCopy(null, roots), Is.False);
            Assert.That(IosDocumentPicker.IsPickedCopy(string.Empty, roots), Is.False);
        }

        private IosPickWatch<string> Watch() =>
            new IosPickWatch<string>(null) { Clock = () => _now, PluginBusy = () => _pluginBusy, ResetPlugin = () => _resets++ };
    }
}
