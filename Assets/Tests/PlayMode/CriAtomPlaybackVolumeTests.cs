using System.Collections;
using System.Linq;
using CriWare;
using NUnit.Framework;
using Sekai;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenSekai.Tests.PlayMode
{
    /// <summary>
    /// The audio runtime's pooled playbacks: the filter that carries volume past 100% is on the object before any
    /// play asks for it, and a playback's volume keeps each layer's share of its cue.
    /// </summary>
    public sealed class CriAtomPlaybackVolumeTests
    {
        private const float TOLERANCE = .0001f;

        [Test]
        public void APooledPlaybackCarriesAnIdleGainBeforeAnyPlayGoesPastFullVolume()
        {
            AudioClip clip = AudioClip.Create("idle gain", 4410, 1, 44100, false);
            uint id = 0;
            try
            {
                id = CriAtomAudioRuntime.Play(new[] { new CriAtomExAcb.CueAudioClip(clip, 1f) }, .5f, 0f).id;
                Assert.That(id, Is.Not.Zero);
                AudioSource source = SourceOf(clip);
                Assert.That(source.TryGetComponent(out AudioSourceGain gain), Is.True,
                    "the filter comes with the pooled object, not with the first play above 100%");
                Assert.That(gain.enabled, Is.True, "at or under 100% the filter stays on and passes the samples through");
                Assert.That(gain.Boost, Is.EqualTo(1f));
                Assert.That(source.volume, Is.EqualTo(.5f).Within(TOLERANCE));
            }
            finally
            {
                if (id != 0) CriAtomAudioRuntime.Stop(id);
                Object.Destroy(clip);
            }
        }

        [Test]
        public void SetVolumeKeepsEachLayersShareAndBoostsLikePlay()
        {
            AudioClip loud = AudioClip.Create("layer loud", 4410, 1, 44100, false);
            AudioClip quiet = AudioClip.Create("layer quiet", 4410, 1, 44100, false);
            uint id = 0;
            try
            {
                var clips = new[] { new CriAtomExAcb.CueAudioClip(loud, 1f), new CriAtomExAcb.CueAudioClip(quiet, .5f) };
                id = CriAtomAudioRuntime.Play(clips, 1.6f, 0f).id;
                Assert.That(id, Is.Not.Zero);
                AudioSource first = SourceOf(loud);
                AudioSource second = SourceOf(quiet);
                AudioSourceGain gain = first.GetComponent<AudioSourceGain>();
                AudioSourceGain secondGain = second.GetComponent<AudioSourceGain>();
                // Unity runs a script filter for one source only, so each layer has its own object and filter.
                Assert.That(second.transform.parent, Is.SameAs(first.transform.parent), "one playback, one object");
                Assert.That(second.gameObject, Is.Not.SameAs(first.gameObject));
                Assert.That(first.GetComponents<AudioSource>(), Has.Length.EqualTo(1));
                Assert.That(gain.enabled && secondGain.enabled, Is.True);
                Assert.That(gain.Boost, Is.EqualTo(1.6f).Within(TOLERANCE));
                Assert.That(secondGain.Boost, Is.EqualTo(1.6f).Within(TOLERANCE));
                Assert.That(first.volume, Is.EqualTo(1f).Within(TOLERANCE));
                Assert.That(second.volume, Is.EqualTo(.5f).Within(TOLERANCE));

                CriAtomAudioRuntime.SetVolume(id, .8f);
                Assert.That(gain.enabled && secondGain.enabled, Is.True, "back under 100% the filters stay on, idle");
                Assert.That(gain.Boost, Is.EqualTo(1f));
                Assert.That(first.volume, Is.EqualTo(.8f).Within(TOLERANCE));
                Assert.That(second.volume, Is.EqualTo(.4f).Within(TOLERANCE), "the quiet layer keeps its half");

                CriAtomAudioRuntime.SetVolume(id, 2f);
                Assert.That(gain.enabled && secondGain.enabled, Is.True);
                Assert.That(gain.Boost, Is.EqualTo(2f).Within(TOLERANCE));
                Assert.That(first.volume, Is.EqualTo(1f).Within(TOLERANCE));
                Assert.That(second.volume, Is.EqualTo(.5f).Within(TOLERANCE));
            }
            finally
            {
                if (id != 0) CriAtomAudioRuntime.Stop(id);
                Object.Destroy(loud);
                Object.Destroy(quiet);
            }
        }

        // A filter switched off before the mixer had run it once broke the whole mix in 1.1.4: the output became a
        // steady 375 Hz buzz and the music under it was gone. A playback that grows new layers has to be heard.
        [UnityTest]
        public IEnumerator ANewLayersIdleFilterLetsTheMixThrough()
        {
            const int RATE = 48000;
            const float TONE = 440f;
            AudioClip clip = AudioClip.Create("mix tone", RATE * 2, 1, RATE, false);
            var wave = new float[clip.samples];
            for (int i = 0; i < wave.Length; i++) wave[i] = .25f * Mathf.Sin(2f * Mathf.PI * TONE * i / RATE);
            clip.SetData(wave, 0);
            var listenerHost = new GameObject("Mix listener");
            uint id = 0;
            try
            {
                if (Object.FindFirstObjectByType<AudioListener>() == null) listenerHost.AddComponent<AudioListener>();
                // More layers than any pooled playback has, so the runtime makes new ones (with their idle filters)
                // and parks them at once, as it warms its pool.
                var layers = Enumerable.Repeat(new CriAtomExAcb.CueAudioClip(clip, 1f), 8).ToArray();
                CriAtomAudioRuntime.Stop(CriAtomAudioRuntime.Play(layers, .1f, 0f).id);
                yield return null;

                // The music's way in (SoundManager.PrepareIngameBGM): played, held at once, let go later.
                id = CriAtomAudioRuntime.Play(new[] { new CriAtomExAcb.CueAudioClip(clip, 1f) }, .1f, 0f).id;
                Assert.That(id, Is.Not.Zero);
                CriAtomAudioRuntime.Pause(id);
                for (int frame = 0; frame < 10; frame++) yield return null;
                CriAtomAudioRuntime.Resume(id);
                for (int frame = 0; frame < 20; frame++) yield return null;

                var spectrum = new float[2048];
                AudioListener.GetSpectrumData(spectrum, 0, FFTWindow.BlackmanHarris);
                // Bin 0 is DC, which a silent output can still carry. Ignore it so a machine with no audio device
                // keeps this as a skipped environment assumption instead of a false product failure.
                int peak = 1;
                for (int i = 2; i < spectrum.Length; i++)
                {
                    if (spectrum[i] > spectrum[peak]) peak = i;
                }

                float binHz = AudioSettings.outputSampleRate / 2f / spectrum.Length;
                Assume.That(spectrum[peak], Is.GreaterThan(1e-6f), "no audio output to listen to");
                Assert.That(peak * binHz, Is.EqualTo(TONE).Within(3f * binHz), "the mix carries the playback, nothing else");
            }
            finally
            {
                if (id != 0) CriAtomAudioRuntime.Stop(id);
                Object.Destroy(listenerHost);
                Object.Destroy(clip);
            }
        }

        private static AudioSource SourceOf(AudioClip clip) =>
            Resources.FindObjectsOfTypeAll<AudioSource>().Single(source => source.clip == clip);
    }
}
