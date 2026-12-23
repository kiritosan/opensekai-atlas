using System;
using System.Collections;
using NUnit.Framework;
using OpenSekai.App.UI;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenSekai.Tests.PlayMode
{
    public sealed class MenuMusicTests
    {
        private const int SAMPLE_RATE = 8000;

        private GameObject _scene;
        private AudioClip _clip;
        private bool _starting;

        [SetUp]
        public void SetUp()
        {
            MenuMusic.Shutdown();
            _scene = new GameObject("MenuMusicTestScene");
            // Ten seconds of a quiet tone: long enough that no wait below wraps the loop.
            _clip = AudioClip.Create("menu-music-test", 10 * SAMPLE_RATE, 1, SAMPLE_RATE, false);
            var samples = new float[10 * SAMPLE_RATE];
            for (int i = 0; i < samples.Length; i++) samples[i] = 0.05f * Mathf.Sin(i * 0.1f);
            _clip.SetData(samples, 0);
            _starting = false;
        }

        [TearDown]
        public void TearDown()
        {
            MenuMusic.Shutdown();
            if (_scene != null) Object.Destroy(_scene);
            Object.Destroy(_clip);
        }

        [UnityTest]
        public IEnumerator DjSessionSilencesMenuUntilExit()
        {
            MenuMusic music = MenuMusic.Attach(_scene, () => _starting, _clip);
            MenuMusic.PlayNow();
            Assert.That(music.Source.isPlaying, Is.True);
            var host = new GameObject("TestDJ");
            host.transform.SetParent(_scene.transform);
            var dj = host.AddComponent<DjSession>();
            yield return WaitFor(() => !music.Source.isPlaying, MenuMusic.FADE_OUT + 1f, "DJ takeover");
            Assert.That(MenuMusic.IsHeldBy(dj), Is.True);
            dj.Close();
            Assert.That(MenuMusic.IsHeldBy(dj), Is.False);
            yield return WaitFor(() => music.Source.isPlaying, MenuMusic.RETURN_DELAY + 1f, "DJ exit");
        }

        [UnityTest]
        public IEnumerator FadesOutUnderAHoldAndResumesWhereItPausedAfterTheDelay()
        {
            MenuMusic music = MenuMusic.Attach(_scene, () => _starting, _clip);
            yield return WaitFor(() => music.Gain >= 1f && music.Source.isPlaying, MenuMusic.FADE_IN + 2f, "fading in");

            var holder = new GameObject("Preview");
            MenuMusic.Hold(holder, true);
            yield return WaitFor(() => music.Gain <= 0f && !music.Source.isPlaying, MenuMusic.FADE_OUT + 1f, "fading out under the hold");
            float pausedAt = music.Source.time;

            MenuMusic.Hold(holder, false);
            yield return Wait(MenuMusic.RETURN_DELAY * 0.5f);
            Assert.That(music.Gain, Is.Zero, "a short gap between previews keeps the music down");
            yield return WaitFor(() => music.Gain > 0f && music.Source.isPlaying, MenuMusic.RETURN_DELAY + 1f, "coming back");
            Assert.That(music.Source.time, Is.GreaterThanOrEqualTo(pausedAt), "resumes, does not restart");

            // A holder destroyed without letting go must not keep the music down for good.
            MenuMusic.Hold(holder, true);
            yield return WaitFor(() => music.Gain <= 0f, MenuMusic.FADE_OUT + 1f, "holding again");
            Object.Destroy(holder);
            yield return WaitFor(() => music.Gain > 0f, MenuMusic.RETURN_DELAY + 1f, "letting go with the destroyed holder");
        }

        [UnityTest]
        public IEnumerator StartingALiveOrLeavingTheSceneSilencesIt()
        {
            MenuMusic music = MenuMusic.Attach(_scene, () => _starting, _clip);
            yield return WaitFor(() => music.Gain > 0.5f, MenuMusic.FADE_IN + 2f, "fading in");

            _starting = true;
            yield return WaitFor(() => music.Gain <= 0f && !music.Source.isPlaying, MenuMusic.FADE_OUT + 1f, "fading out for the live");
            _starting = false;
            yield return WaitFor(() => music.Gain > 0f, MenuMusic.RETURN_DELAY + 1f, "coming back after a failed start");

            Object.Destroy(_scene);
            yield return WaitFor(() => music.Gain <= 0f && !music.Source.isPlaying, MenuMusic.FADE_OUT + 1f, "fading out with the scene");

            _scene = new GameObject("MenuMusicTestScene");
            Assert.That(MenuMusic.Attach(_scene, () => _starting, _clip), Is.SameAs(music), "one player across scenes");
            yield return WaitFor(() => music.Gain > 0f && music.Source.isPlaying, MenuMusic.RETURN_DELAY + 1f, "back in the next library scene");
        }

        [UnityTest]
        public IEnumerator PlayNowStartsTheLoopAtOnceWhenTheSplashLetsGo()
        {
            var splash = new GameObject("Splash");
            MenuMusic music = MenuMusic.Attach(_scene, () => _starting, _clip);
            MenuMusic.Hold(splash, true);
            yield return Wait(MenuMusic.RETURN_DELAY + 0.2f);
            Assert.That(music.Source.isPlaying, Is.False, "the splash keeps the music back until its hit");

            var preview = new GameObject("Preview");
            MenuMusic.Hold(preview, true);
            MenuMusic.Hold(splash, false);
            MenuMusic.PlayNow();
            Assert.That(music.Source.isPlaying, Is.False, "another holder still keeps it down");
            MenuMusic.Hold(preview, false);
            Object.Destroy(preview);

            MenuMusic.PlayNow();
            Assert.That(music.Source.isPlaying, Is.True, "starts on the hit, without the return delay");
            Assert.That(music.Gain, Is.EqualTo(1f), "at full level, without the fade");
            Assert.That(music.Source.time, Is.LessThan(0.05f), "from the start of the loop");
            yield return null;
            Assert.That(music.Gain, Is.EqualTo(1f), "the next update keeps it up");
            Object.Destroy(splash);
        }

        private static IEnumerator Wait(float seconds)
        {
            float until = Time.unscaledTime + seconds;
            while (Time.unscaledTime < until) yield return null;
        }

        private static IEnumerator WaitFor(Func<bool> condition, float timeout, string stage)
        {
            float until = Time.unscaledTime + timeout;
            while (!condition())
            {
                if (Time.unscaledTime > until) Assert.Fail("Timed out " + stage + ".");
                yield return null;
            }
        }
    }
}
