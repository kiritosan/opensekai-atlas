using System.Collections;
using NUnit.Framework;
using Sekai;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenSekai.Tests.PlayMode
{
    /// <summary>The 双击暂停 setting on the live's pause button (<see cref="LifeView.PressPause"/>).</summary>
    public sealed class PauseDoubleTapTests
    {
        private GameObject _front;
        private LifeView _life;
        private int _pauses;

        [SetUp]
        public void SetUp()
        {
            _front = Object.Instantiate(Resources.Load<GameObject>("live/view/FrontUIView"));
            _life = _front.GetComponentInChildren<LifeView>(true);
            Assert.That(_life, Is.Not.Null);
            _pauses = 0;
        }

        [TearDown]
        public void TearDown()
        {
            Object.Destroy(_front);
        }

        [Test]
        public void OffPausesOnTheFirstTap()
        {
            _life.Setup(() => _pauses++, doubleTapToPause: false);
            _life.PressPause();
            Assert.That(_pauses, Is.EqualTo(1));
        }

        [Test]
        public void OnPausesOnlyOnTheSecondTap()
        {
            _life.Setup(() => _pauses++, doubleTapToPause: true);
            _life.PressPause();
            Assert.That(_pauses, Is.Zero);
            Assert.That(_life.IsPauseArmed, Is.True);

            _life.PressPause();
            Assert.That(_pauses, Is.EqualTo(1));
            // The pause used up the double tap: the next tap starts a new one.
            Assert.That(_life.IsPauseArmed, Is.False);
            _life.PressPause();
            Assert.That(_pauses, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator ATapAfterTheWindowStartsOver()
        {
            _life.Setup(() => _pauses++, doubleTapToPause: true);
            SpriteRenderer button = PauseButton();
            float alpha = button.color.a;
            _life.PressPause();

            yield return new WaitForSecondsRealtime(LifeView.DOUBLE_TAP_WINDOW_SECONDS + 0.2f);
            Assert.That(_life.IsPauseArmed, Is.False);
            // The blink comes back to where it started.
            Assert.That(button.color.a, Is.EqualTo(alpha).Within(0.01f));

            _life.PressPause();
            Assert.That(_pauses, Is.Zero);
            _life.PressPause();
            Assert.That(_pauses, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator PausingMidBlinkPutsTheButtonBack()
        {
            _life.Setup(() => _pauses++, doubleTapToPause: true);
            SpriteRenderer button = PauseButton();
            float alpha = button.color.a;
            _life.PressPause();
            yield return new WaitForSecondsRealtime(LifeView.DOUBLE_TAP_WINDOW_SECONDS * 0.4f);
            Assert.That(button.color.a, Is.LessThan(alpha));

            _life.PressPause();
            Assert.That(_pauses, Is.EqualTo(1));
            Assert.That(button.color.a, Is.EqualTo(alpha));
        }

        private SpriteRenderer PauseButton()
        {
            // The material pack's hud.life.pause slot: LifeView/root/PauseButton.
            foreach (SpriteRenderer candidate in _life.GetComponentsInChildren<SpriteRenderer>(true))
            {
                if (candidate.name == "PauseButton") return candidate;
            }
            Assert.Fail("No PauseButton under the LifeView.");
            return null;
        }
    }
}
