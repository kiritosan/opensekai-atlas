using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using OpenSekai.Shared.Diagnostics;
using UnityEngine;
using UnityEngine.TestTools;

namespace EditMode.Diagnostics
{
    /// <summary>
    /// The trace is resident, so its own behaviour has to be pinned down: silent while off
    /// (otherwise it costs a frame budget for nothing), gated per category, and able to hand back
    /// the newest lines in order.
    /// </summary>
    public sealed class LiveTraceTests
    {
        private bool _previousJudgeLog;
        private bool _previousAudioLog;

        [SetUp]
        public void SetUp()
        {
            _previousJudgeLog = LiveTrace.JudgeLogEnabled;
            _previousAudioLog = LiveTrace.AudioLogEnabled;
            LiveTrace.Shutdown();
            LiveTrace.Enabled = false;
            LiveTrace.JudgeLogEnabled = false;
            LiveTrace.AudioLogEnabled = false;
            LiveTrace.Categories = LiveTraceCategory.Hold | LiveTraceCategory.Tail;
            LiveTrace.BeginRound();
        }

        [TearDown]
        public void TearDown()
        {
            LiveTrace.Shutdown();
            LiveTrace.Enabled = false;
            LiveTrace.JudgeLogEnabled = _previousJudgeLog;
            LiveTrace.AudioLogEnabled = _previousAudioLog;
            LiveTrace.Categories = LiveTraceCategory.Hold | LiveTraceCategory.Tail;
            LiveTrace.ClearBuffer();
        }

        [Test]
        public void ARoundsFileNamesItsSongOnOneLine()
        {
            LiveTrace.Shutdown();
            LiveTrace.Enabled = true;
            LiveTrace.BeginRound("Night\nSignal ");
            string file = LiveTrace.LogFilePath;
            LiveTrace.Shutdown();
            try
            {
                Assert.That(System.IO.File.ReadAllLines(file)[1], Is.EqualTo("# song=Night Signal"));
            }
            finally
            {
                System.IO.File.Delete(file);
            }
        }

        [Test]
        public void OnlyPlayingStartsARoundAndResumingKeepsTheSameFile()
        {
            LiveTrace.Shutdown();
            LiveTrace.Enabled = true;
            Assert.That(LiveTrace.LogFilePath, Is.Null);
            LiveTrace.BeginRound();
            string file = LiveTrace.LogFilePath;
            LiveTrace.Write(LiveTraceCategory.Hold, "before pause");
            LiveTrace.Flush();
            LiveTrace.Enabled = false;
            LiveTrace.Enabled = true;
            Assert.That(LiveTrace.LogFilePath, Is.EqualTo(file));
            LiveTrace.Write(LiveTraceCategory.Hold, "after resume");
            LiveTrace.Shutdown();
            Assert.That(ReadAll(file), Does.Contain("before pause").And.Contain("after resume"));
        }

        [Test]
        public void NothingIsKeptWhileTracingIsOff()
        {
            LiveTrace.Write(LiveTraceCategory.Hold, "ignored");

            Assert.That(LiveTrace.IsOn(LiveTraceCategory.Hold), Is.False);
            Assert.That(LiveTrace.Recent(10), Is.Empty);
        }

        [Test]
        public void TurningTracingOnKeepsTheSliceItWasGiven()
        {
            LiveTrace.Enabled = true;

            LiveTrace.Write(LiveTraceCategory.Hold, "a");
            LiveTrace.Write(LiveTraceCategory.Tail, "b");

            string recent = LiveTrace.Recent(10);
            StringAssert.Contains("a", recent);
            StringAssert.Contains("b", recent);
        }

        [Test]
        public void ACategoryThatIsNotSelectedIsDropped()
        {
            LiveTrace.Enabled = true;
            LiveTrace.Categories = LiveTraceCategory.Hold;

            LiveTrace.Write(LiveTraceCategory.Tail, "not-here");

            Assert.That(LiveTrace.IsOn(LiveTraceCategory.Tail), Is.False);
            Assert.That(LiveTrace.IsOn(LiveTraceCategory.Hold), Is.True);
            Assert.That(LiveTrace.Recent(10), Is.Empty);
        }

        [Test]
        public void EmptySelectionDoesNotEnableAllCategories()
        {
            LiveTrace.Categories = LiveTraceCategory.None;
            LiveTrace.Enabled = true;
            LiveTrace.Write(LiveTraceCategory.Judge, "not-here");
            Assert.That(LiveTrace.IsOn(LiveTraceCategory.Judge), Is.False);
            Assert.That(LiveTrace.IsOn(LiveTraceCategory.RawTouch), Is.False);
            Assert.That(LiveTrace.Recent(10), Is.Empty);
        }

        [Test]
        public void InputChannelsCanBeSelectedIndependently()
        {
            LiveTrace.Categories = LiveTraceCategory.Press | LiveTraceCategory.Release;
            LiveTrace.Enabled = true;
            Assert.That(LiveTrace.IsOn(LiveTraceCategory.Press), Is.True);
            Assert.That(LiveTrace.IsOn(LiveTraceCategory.Release), Is.True);
            Assert.That(LiveTrace.IsOn(LiveTraceCategory.RawTouch), Is.False);
            Assert.That(LiveTrace.IsOn(LiveTraceCategory.Resident), Is.False);
            Assert.That(LiveTrace.IsOn(LiveTraceCategory.Judge), Is.False);
        }

        [Test]
        public void RecentReturnsTheNewestLinesOldestFirst()
        {
            LiveTrace.Enabled = true;
            LiveTrace.Categories = LiveTraceCategory.All;

            LiveTrace.Write(LiveTraceCategory.Hold, "one");
            LiveTrace.Write(LiveTraceCategory.Hold, "two");
            LiveTrace.Write(LiveTraceCategory.Hold, "three");

            string[] lines = LiveTrace.Recent(2).TrimEnd().Split('\n');
            Assert.That(lines.Length, Is.EqualTo(2));
            StringAssert.Contains("two", lines[0]);
            StringAssert.Contains("three", lines[1]);
        }

        [Test]
        public void AnInvariantIsKeptEvenWhenItsCategoryIsOff()
        {
            LiveTrace.Enabled = true;
            LiveTrace.Categories = LiveTraceCategory.View;

            LiveTrace.Invariant(false, "time went backwards");

            StringAssert.Contains("INVARIANT", LiveTrace.Recent(10));
            StringAssert.Contains("time went backwards", LiveTrace.Recent(10));
        }

        [Test]
        public void FlushingPutsTheLineOnDiskBeforeTheProcessCanDie()
        {
            LiveTrace.Enabled = true;
            LiveTrace.Categories = LiveTraceCategory.Hold;

            LiveTrace.Write(LiveTraceCategory.Hold, "flush-marker");
            LiveTrace.Flush();

            Assert.That(LiveTrace.LogFilePath, Is.Not.Null.And.Not.Empty);

            // The writer still holds the file, so the reader has to permit it: FileShare.ReadWrite.
            using (var stream = new System.IO.FileStream(LiveTrace.LogFilePath, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
            using (var reader = new System.IO.StreamReader(stream))
            {
                StringAssert.Contains("flush-marker", reader.ReadToEnd());
            }
        }

        [Test]
        public void FlushAndShutdownAreFreeWhileTracingIsOff()
        {
            Assert.DoesNotThrow(LiveTrace.Flush);

            LiveTrace.Shutdown();

            Assert.DoesNotThrow(LiveTrace.Shutdown);
            Assert.DoesNotThrow(LiveTrace.Flush);
        }

        [Test]
        public void StorageFailureLeavesJudgementLogsInMemoryAndDisablesDiskForTheRound()
        {
            LiveTrace.JudgeLogEnabled = true;
            string path = LiveTrace.LogFilePath;
            string round = LiveTrace.RoundId;
            FieldInfo sinkField = typeof(LiveTrace).GetField("_sink", BindingFlags.Static | BindingFlags.NonPublic);
            using var stream = new FailingLogStream();
            var writer = new StreamWriter(stream) { AutoFlush = true };
            ((StreamWriter)sinkField.GetValue(null)).Dispose();
            sinkField.SetValue(null, writer);
            stream.Fail = true;
            try
            {
                LogAssert.Expect(LogType.Warning, new Regex("^LiveTrace stopped writing its log file for this round:"));
                Assert.DoesNotThrow(() => LiveTrace.Write(LiveTraceCategory.Judge, "failed write"));
                Assert.That(sinkField.GetValue(null), Is.Null);
                Assert.DoesNotThrow(() => LiveTrace.Write(LiveTraceCategory.Judge, "after failure"));
                Assert.DoesNotThrow(() => LiveTrace.WritePerformance("after failure"));
                Assert.DoesNotThrow(LiveTrace.Flush);
                Assert.That(LiveTrace.Recent(2), Does.Contain("failed write").And.Contain("after failure"));
                Assert.That(LiveTrace.RoundId, Is.EqualTo(round));
                Assert.That(sinkField.GetValue(null), Is.Null);

                LiveTrace.BeginRound();
                Assert.That(sinkField.GetValue(null), Is.Not.Null);
                Assert.That(LiveTrace.RoundId, Is.Not.EqualTo(round));
            }
            finally
            {
                string nextPath = LiveTrace.LogFilePath;
                LiveTrace.Shutdown();
                if (nextPath != null) File.Delete(nextPath);
                if (path != null && path != nextPath) File.Delete(path);
            }
        }

        [Test]
        public void AFailureThatIsNotTheDisksStillNeverReachesTheJudgement()
        {
            LiveTrace.JudgeLogEnabled = true;
            string path = LiveTrace.LogFilePath;
            FieldInfo sinkField = typeof(LiveTrace).GetField("_sink", BindingFlags.Static | BindingFlags.NonPublic);
            using var stream = new FailingLogStream { Error = new System.NotSupportedException("test encoder failure") };
            var writer = new StreamWriter(stream) { AutoFlush = true };
            ((StreamWriter)sinkField.GetValue(null)).Dispose();
            sinkField.SetValue(null, writer);
            stream.Fail = true;
            try
            {
                LogAssert.Expect(LogType.Warning, new Regex("^LiveTrace stopped writing its log file for this round:"));
                LogAssert.Expect(LogType.Exception, new Regex("NotSupportedException: test encoder failure"));
                Assert.DoesNotThrow(() => LiveTrace.Write(LiveTraceCategory.Judge, "failed write"));
                Assert.That(sinkField.GetValue(null), Is.Null, "the file stops for the round");
                Assert.DoesNotThrow(() => LiveTrace.Write(LiveTraceCategory.Judge, "after failure"));
                Assert.DoesNotThrow(LiveTrace.Flush);
                Assert.That(LiveTrace.Recent(2), Does.Contain("failed write").And.Contain("after failure"));
            }
            finally
            {
                LiveTrace.Shutdown();
                if (path != null) File.Delete(path);
            }
        }

        [Test]
        public void AnOldRoundThatCannotBeTrimmedLeavesTheNewRoundWriting()
        {
            const string ROUNDS_KEY = "diagnostics.play.rounds";
            bool hadLimit = PlayerPrefs.HasKey(ROUNDS_KEY);
            int previousLimit = PlayerPrefs.GetInt(ROUNDS_KEY, 10);
            LiveTrace.Shutdown();
            string directory = LocalLogs.DirectoryPath;
            Directory.CreateDirectory(directory);
            string old = Path.Combine(directory, "live-20000101-000000.log");
            File.WriteAllText(old, "# an old round\n");
            string path = null;
            // Held without delete sharing, so trimming it fails as a file still open elsewhere does.
            var hold = new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                PlayerPrefs.SetInt(ROUNDS_KEY, 1);
                LiveTrace.Enabled = true;
                LogAssert.Expect(LogType.Warning, new Regex("^LiveTrace could not trim old round logs:"));
                LiveTrace.BeginRound();
                path = LiveTrace.LogFilePath;
                LiveTrace.Write(LiveTraceCategory.Hold, "still-written");
                LiveTrace.Flush();

                Assert.That(path, Is.Not.Null);
                Assert.That(ReadAll(path), Does.Contain("still-written"), "a failed trim is not a failed write");
                Assert.That(File.Exists(old), Is.True);
            }
            finally
            {
                hold.Dispose();
                LiveTrace.Shutdown();
                if (hadLimit) PlayerPrefs.SetInt(ROUNDS_KEY, previousLimit);
                else PlayerPrefs.DeleteKey(ROUNDS_KEY);
                File.Delete(old);
                if (path != null) File.Delete(path);
            }
        }

        private sealed class FailingLogStream : MemoryStream
        {
            public bool Fail { get; set; }

            public System.Exception Error { get; set; } = new IOException("test disk failure");

            public override void Write(byte[] buffer, int offset, int count)
            {
                if (Fail) throw Error;
                base.Write(buffer, offset, count);
            }
        }

        [Test]
        public void ALineAfterAShutdownStartsANewFileInsteadOfTruncatingTheOldOne()
        {
            LiveTrace.Enabled = true;
            LiveTrace.Write(LiveTraceCategory.Hold, "before-quit");
            string first = LiveTrace.LogFilePath;

            LiveTrace.Shutdown();
            LiveTrace.BeginRound();
            LiveTrace.Write(LiveTraceCategory.Hold, "after-quit");

            Assert.That(LiveTrace.LogFilePath, Is.Not.EqualTo(first), "a resumed run gets its own file");
            Assert.That(System.IO.File.Exists(first), Is.True, "and the finished run is still on disk");
            StringAssert.Contains("before-quit", ReadAll(first));
        }

        private static string ReadAll(string path)
        {
            // The current sink still holds its own file, so the reader has to permit it.
            using (var stream = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
            using (var reader = new System.IO.StreamReader(stream))
            {
                return reader.ReadToEnd();
            }
        }

        [Test]
        public void DefaultLowOverheadLogsRunIndependentOfTestMode()
        {
            LiveTrace.Enabled = false;
            LiveTrace.Categories = LiveTraceCategory.None;
            LiveTrace.JudgeLogEnabled = true;
            LiveTrace.AudioLogEnabled = true;

            Assert.That(LiveTrace.IsOn(LiveTraceCategory.Judge), Is.True);
            Assert.That(LiveTrace.IsOn(LiveTraceCategory.Audio), Is.True);
            Assert.That(LiveTrace.IsOn(LiveTraceCategory.Hold), Is.False);

            LiveTrace.JudgeLogEnabled = false;
            Assert.That(LiveTrace.IsOn(LiveTraceCategory.Judge), Is.False);
            Assert.That(LiveTrace.IsOn(LiveTraceCategory.Audio), Is.True);
        }

        [Test]
        public void AViolationThatDoesNotHoldIsSilent()
        {
            LiveTrace.Enabled = true;
            LiveTrace.Categories = LiveTraceCategory.All;

            LiveTrace.Invariant(true, "never printed");

            Assert.That(LiveTrace.Recent(10), Is.Empty);
        }
    }
}
