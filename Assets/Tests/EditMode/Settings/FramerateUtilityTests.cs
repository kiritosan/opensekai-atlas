using CP;
using NUnit.Framework;
using OpenSekai.App.Bootstrap;
using UnityEngine;

namespace OpenSekai.Tests.EditMode.Settings
{
    /// <summary>
    /// The settings dropdown lists FramerateUtility.SupportedLimits verbatim, so the list itself is
    /// the contract: which caps exist, their order on screen, and that a saved cap survives loading.
    /// </summary>
    public class FramerateUtilityTests
    {
        private int _savedTargetFrameRate;
        private int _savedActiveTargetFrameRate;

        [SetUp]
        public void SetUp()
        {
            _savedTargetFrameRate = Application.targetFrameRate;
            _savedActiveTargetFrameRate = FramerateUtility.ActiveTargetFrameRate;
        }

        [TearDown]
        public void TearDown()
        {
            FramerateUtility.SetFrameRate(_savedActiveTargetFrameRate);
            Application.targetFrameRate = _savedTargetFrameRate;
        }

        [TestCase(90)]
        [TestCase(120)]
        [TestCase(240)]
        public void SupportedCapIsKeptAndLabelledInFps(int limit)
        {
            Assert.That(FramerateUtility.SanitizeLimit(limit), Is.EqualTo(limit));
            Assert.That(FramerateUtility.GetLimitLabel(limit), Is.EqualTo(limit + " FPS"));
        }

        [Test]
        public void UnsupportedCapFallsBackToFollowingTheDisplay()
        {
            Assert.That(FramerateUtility.SanitizeLimit(75), Is.EqualTo(FramerateUtility.FOLLOW_DISPLAY));
        }

        [Test]
        public void DropdownStartsWithFollowDisplayThenListsCapsInAscendingOrder()
        {
            int[] limits = FramerateUtility.SupportedLimits;
            Assert.That(limits[0], Is.EqualTo(FramerateUtility.FOLLOW_DISPLAY));
            for (int i = 2; i < limits.Length; i++)
            {
                Assert.That(limits[i], Is.GreaterThan(limits[i - 1]), $"cap at index {i}");
            }
        }

        [Test]
        public void TransientTargetFrameRateDoesNotOverwriteActiveTarget()
        {
            FramerateUtility.SetFrameRate(120);
            Assert.That(FramerateUtility.ActiveTargetFrameRate, Is.EqualTo(120));

            FramerateUtility.SetTransientTargetFrameRate(60);
            Assert.That(Application.targetFrameRate, Is.EqualTo(60));
            Assert.That(FramerateUtility.ActiveTargetFrameRate, Is.EqualTo(120));
        }

        [Test]
        public void MenuIdleFramerateThrottlesAfterDelayAndWakesOnInputOrSuspend()
        {
            GameObject host = new GameObject("MenuIdleFramerateTest");
            try
            {
                FramerateUtility.SetFrameRate(120);
                MenuIdleFramerate throttle = MenuIdleFramerate.Attach(host, () => false);

                Assert.That(throttle.Evaluate(1.5f, false, false, 120), Is.EqualTo(120));
                Assert.That(throttle.IsThrottled, Is.False);

                Assert.That(throttle.Evaluate(1.5f, false, false, 120), Is.EqualTo(MenuIdleFramerate.IDLE_FRAME_RATE));
                Assert.That(throttle.IsThrottled, Is.True);

                Assert.That(throttle.Evaluate(0.016f, true, false, 120), Is.EqualTo(120));
                Assert.That(throttle.IsThrottled, Is.False);

                Assert.That(throttle.Evaluate(3.5f, false, false, 120), Is.EqualTo(MenuIdleFramerate.IDLE_FRAME_RATE));
                Assert.That(throttle.Evaluate(0.016f, false, true, 120), Is.EqualTo(120));
                Assert.That(throttle.IsThrottled, Is.False);

                Assert.That(throttle.Evaluate(5f, false, false, 60), Is.EqualTo(60));
                Assert.That(throttle.IsThrottled, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
