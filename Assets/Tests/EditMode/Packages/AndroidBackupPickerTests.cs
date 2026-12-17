using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using OpenSekai.App.Library;
using UnityEngine;

namespace OpenSekai.Tests.EditMode.Packages
{
    public sealed class AndroidBackupPickerTests
    {
        private GameObject _host;
        private AndroidDocumentPicker _picker;
        private float _now;
        private readonly Queue<string> _states = new Queue<string>();
        private int _polls;
        private int _abandoned;
        private readonly List<DocumentPickStage> _stages = new List<DocumentPickStage>();

        [SetUp]
        public void SetUp()
        {
            _host = new GameObject("PickerTest");
            _picker = _host.AddComponent<AndroidDocumentPicker>();
            _now = 100f;
            _states.Clear();
            _polls = 0;
            _abandoned = 0;
            _picker.Clock = () => _now;
            _picker.PollPlugin = () =>
            {
                _polls++;
                return _states.Count > 0 ? _states.Dequeue() : null;
            };
            _picker.AbandonPlugin = () => _abandoned++;
            _stages.Clear();
            _picker.OnStage = _stages.Add;
            _picker.MarkLaunched();
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(_host);

        [Test]
        public void PickerPassesTheCompleteV5ArchiveBudgetToAndroid()
        {
            const long MEBIBYTE = 1024L * 1024;
            // A v5 backup can hold 64 MiB each of history, challenges, achievements, purchases and same-chart pairs,
            // plus ZIP overhead.
            var arguments = AndroidDocumentPicker.PlayerBackupArguments("backup-test");
            Assert.That(arguments, Is.EqualTo(new object[] { "backup-test", "OnDocument", 321 * MEBIBYTE }));
        }

        [Test]
        public void AnAnswerWhoseMessagesWereLostIsAskedFor()
        {
            // Neither "received" nor the answer arrived as a message: the poll finds the copy, then its file (X-G1).
            _picker.SetFocus(false);
            _picker.SetFocus(true);
            _states.Enqueue("received");
            _picker.Tick();
            Assert.That(_picker.Result.IsCompleted, Is.False);
            Advance(10f);
            Assert.That(_picker.Result.IsCompleted, Is.False, "a copy under way is not taken for a cancelled pick");
            _states.Enqueue("success:/cache/opensekai-import-1.zip");
            Advance(1f);
            Assert.That(_picker.Result.Result, Is.EqualTo("/cache/opensekai-import-1.zip"));
            Assert.That(_abandoned, Is.Zero);
        }

        [Test]
        public void APickerClosedWithoutAnAnswerIsCancelledAfterOneLastAsk()
        {
            _picker.SetFocus(false);
            _picker.SetFocus(true);
            Advance(AndroidDocumentPicker.RESULT_GRACE_SECONDS - 0.5f);
            Assert.That(_picker.Result.IsCompleted, Is.False);
            int before = _polls;
            Advance(1f);
            Assert.That(_polls, Is.GreaterThan(before), "asked once more before giving up");
            Assert.That(_picker.Result.Result, Is.Null, "cancelled");
            Assert.That(_abandoned, Is.EqualTo(1), "the plugin drops the pick and anything it copies later");
        }

        [Test]
        public void APickerThatNeverOpensFailsInsteadOfWaitingForGood()
        {
            // A new object is told of the focus the game has all along; that is no return from a picker.
            _picker.SetFocus(true);
            Advance(AndroidDocumentPicker.LAUNCH_DEADLINE_SECONDS - 1f);
            Assert.That(_picker.Result.IsCompleted, Is.False, "a cold start of the system's picker takes seconds");
            Advance(2f);
            Assert.That(_picker.Result.Exception.InnerException, Is.TypeOf<DocumentPickerUnavailableException>());
            Assert.That(_abandoned, Is.EqualTo(1));
            Assert.That(_stages, Is.Empty);
        }

        [Test]
        public void APickerLeftOpenIsNotHurried()
        {
            _picker.SetFocus(false);
            Advance(AndroidDocumentPicker.LAUNCH_DEADLINE_SECONDS * 10f);
            Assert.That(_picker.Result.IsCompleted, Is.False);
        }

        [Test]
        public void AMissingPickerIsReportedInWordsForThePlayer()
        {
            _picker.OnDocument("unavailable");
            Assert.That(_picker.Result.Exception.InnerException, Is.TypeOf<DocumentPickerUnavailableException>());
        }

        [Test]
        public void ThePageIsToldEachStageOnce()
        {
            _picker.SetFocus(false);
            _picker.OnDocument("received");
            _picker.SetFocus(true);
            _states.Enqueue("received");
            Advance(1f);
            Assert.That(_stages, Is.EqualTo(new[] { DocumentPickStage.Choosing, DocumentPickStage.Reading }));
        }

        [Test]
        public void CancellingGivesThePickUpOnce()
        {
            _picker.OnDocument("received");
            _picker.Cancel();
            _picker.Cancel();
            Assert.That(_picker.Result.Exception.InnerException, Is.InstanceOf<OperationCanceledException>());
            Assert.That(_abandoned, Is.EqualTo(1), "the plugin stops the copy and deletes its file");
        }

        [Test]
        public void ACopyPastItsDeadlineFailsTheImport()
        {
            _picker.OnDocument("received");
            Advance(AndroidDocumentPicker.COPY_DEADLINE_SECONDS - 1f);
            Assert.That(_picker.Result.IsCompleted, Is.False);
            Advance(2f);
            Assert.That(_picker.Result.IsFaulted, Is.True);
            Assert.That(_picker.Result.Exception.InnerException, Is.TypeOf<IOException>());
            Assert.That(_abandoned, Is.EqualTo(1));
        }

        [Test]
        public void TheMessageAndThePollGiveOneAnswer()
        {
            _picker.OnDocument("received");
            _picker.OnDocument("cancelled");
            _states.Enqueue("cancelled");
            Advance(1f);
            Assert.That(_picker.Result.Result, Is.Null);
            Assert.That(_polls, Is.Zero, "a finished pick asks nothing more");
        }

        /// <summary>Moves the clock in steps of a frame or a poll, ticking the picker as Update would.</summary>
        private void Advance(float seconds)
        {
            float end = _now + seconds;
            while (_now < end)
            {
                _now = Mathf.Min(end, _now + 0.5f);
                _picker.Tick();
            }
        }
    }
}
