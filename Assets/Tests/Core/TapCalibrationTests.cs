using NUnit.Framework;
using OpenSekai.Shared.Live.Simulation;

namespace OpenSekai.Tests.Core
{
    public sealed class TapCalibrationTests
    {
        private const double BEAT = 0.5d;

        [TestCase(2.0055d, 4L, 5.5d)]
        [TestCase(1.9945d, 4L, -5.5d)]
        [TestCase(0.124d, 0L, 124d)]
        [TestCase(1.376d, 3L, -124d)]
        public void TapMatchesTheNearestNoteInsideTheBadWindow(double logicTime, long note, double errorMs)
        {
            Assert.That(TapCalibration.TryMatch(logicTime, BEAT, out long index, out double error), Is.True);
            Assert.That(index, Is.EqualTo(note));
            Assert.That(error * 1000d, Is.EqualTo(errorMs).Within(1e-6d));
        }

        [TestCase(0.15d)]
        [TestCase(0.4d)]
        [TestCase(0.5d)]
        [TestCase(0.85d)]
        [TestCase(-0.65d)]
        public void SpacedCalibrationClicksKeepTheErrorAndItsSign(double delay)
        {
            Assert.That(TapCalibration.TryMatch(4d + delay, 2d, out long index, out double error, 0.9d), Is.True);
            Assert.That(index, Is.EqualTo(2));
            Assert.That(error, Is.EqualTo(delay).Within(1e-9d));
        }

        [TestCase(0.25d)]
        [TestCase(1.13d)]
        [TestCase(-0.2d)]
        public void TapBetweenNotesOrBeforeTheFirstMatchesNothing(double logicTime)
        {
            Assert.That(TapCalibration.TryMatch(logicTime, BEAT, out _, out _), Is.False);
        }

        [TestCase(-0.0055d, 0)]
        [TestCase(0.0416d, 0)]
        [TestCase(-0.05d, 1)]
        [TestCase(0.1d, 2)]
        [TestCase(-0.12d, 3)]
        public void GradesFollowTheTapNoteWindows(double errorSeconds, int grade)
        {
            Assert.That(TapCalibration.GradeOf(errorSeconds), Is.EqualTo(grade));
        }

        [Test]
        public void JudgeOffsetTapsShiftTheErrorTheWayTheLiveJudges()
        {
            // A tap 30 ms late with a +30 ms judge offset is judged on time.
            var compensation = new TimingCompensation(0f, 0f, 30f);
            float logic = compensation.LogicTime(2.03f);
            Assert.That(TapCalibration.TryMatch(logic, BEAT, out _, out double error), Is.True);
            Assert.That(error * 1000d, Is.EqualTo(0d).Within(1e-3d));
        }

        [Test]
        public void SuggestionCentresTheAverageAndNeedsEnoughTaps()
        {
            var calibration = new TapCalibration();
            calibration.Add(10d);
            calibration.Add(14d);
            calibration.Add(12d);
            Assert.That(calibration.CanSuggest, Is.False);
            calibration.Add(12d);
            Assert.That(calibration.CanSuggest, Is.True);
            Assert.That(calibration.MeanMs, Is.EqualTo(12d).Within(1e-9d));
            Assert.That(calibration.SpreadMs, Is.EqualTo(1.633d).Within(1e-3d));
            Assert.That(calibration.SuggestAudioLatency(-5f), Is.EqualTo(7f));
            Assert.That(calibration.SuggestAudioLatency(495f), Is.EqualTo(TimingCompensation.MAX_AUDIO_LATENCY_MS));
        }

        [Test]
        public void OnlyTheLatestErrorsAreAveraged()
        {
            var calibration = new TapCalibration();
            for (int i = 0; i < TapCalibration.CAPACITY; i++) calibration.Add(100d);
            for (int i = 0; i < TapCalibration.CAPACITY; i++) calibration.Add(-4d);
            Assert.That(calibration.Count, Is.EqualTo(TapCalibration.CAPACITY));
            Assert.That(calibration.MeanMs, Is.EqualTo(-4d).Within(1e-9d));
            calibration.Clear();
            Assert.That(calibration.Count, Is.Zero);
            Assert.That(calibration.MeanMs, Is.Zero);
        }
    }
}
