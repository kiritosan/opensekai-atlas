using System.IO;
using System.Threading;
using CriWare;
using NUnit.Framework;
using OpenSekai.Shared.Audio;
using Sekai;
using UnityEngine;

namespace OpenSekai.Tests.EditMode.Live
{
    public sealed class EditModeAudioTests
    {
        [Test]
        public void ThreeThousandHitsPerSecondRetainTheirOnsetsAndStereoPeakLimit()
        {
            const int RATE = 48000;
            const int PERIOD = 16;
            var pcm = new float[2 * (PERIOD + 1)];
            pcm[0] = pcm[2 * PERIOD] = 1f;
            pcm[1] = pcm[2 * PERIOD + 1] = -.5f;
            var mixer = new NoteSampleMixer();
            var output = new float[250 * 2]; // deliberately crosses pulse and clip boundaries
            int hits = 0;
            for (int block = 0; block < RATE; block += 250)
            {
                while (hits * PERIOD < block + 250)
                {
                    mixer.Submit(new NoteSampleMixer.Voice { Playback = new NoteSampleMixer.Playback { Remaining = 1 },
                        Stereo = pcm, StartFrame = hits++ * PERIOD, Gain = 1 });
                }
                mixer.Render(output, 2, RATE, block);
                for (int i = 0; i < 250; i++)
                {
                    float left = output[2 * i];
                    if ((block + i) % PERIOD == 0) Assert.That(left, Is.InRange(.39f, .80001f));
                    else Assert.That(left, Is.Zero);
                    Assert.That(output[2 * i + 1], Is.EqualTo(-left / 2).Within(.00001f));
                }
            }
            Assert.That(hits, Is.EqualTo(3000));
        }

        [Test]
        public void DenseShippedPerfectSampleMixesAllTailsBelowTheCeiling()
        {
            string file = Directory.GetFiles(Path.Combine(Application.streamingAssetsPath, "sound"), "se_live_perfect.wav",
                SearchOption.AllDirectories)[0];
            byte[] bytes = File.ReadAllBytes(file);
            var wave = OpenSekai.MaterialPacks.MaterialPackWave.Read(bytes);
            float[] stereo = wave.Decode(bytes, 0, wave.Frames);
            Assert.That(wave.Channels, Is.EqualTo(2));
            const int BLOCK_FRAMES = 256;
            var mixer = new NoteSampleMixer();
            var block = new float[BLOCK_FRAMES * 2];
            var timings = new System.Collections.Generic.List<double>();
            int hit = 0;
            float peak = 0;
            int rate = wave.Rate;
            for (int frame = 0; frame < rate * 2 + wave.Frames; frame += BLOCK_FRAMES)
            {
                while (hit < 6000 && (long)hit * rate / 3000 < frame + BLOCK_FRAMES)
                {
                    mixer.Submit(new NoteSampleMixer.Voice { Playback = new NoteSampleMixer.Playback { Remaining = 1 },
                        Stereo = stereo, StartFrame = (long)hit++ * rate / 3000, Gain = 1 });
                }
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                mixer.Render(block, 2, rate, frame);
                if (frame >= wave.Frames && frame < rate * 2)
                    timings.Add((System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000d / System.Diagnostics.Stopwatch.Frequency);
                foreach (float sample in block) peak = System.Math.Max(peak, System.Math.Abs(sample));
            }
            Assert.That(mixer.Finished.Count, Is.EqualTo(6000));
            Assert.That(peak, Is.InRange(.1f, .80001f));
            timings.Sort();
            Debug.Log($"[NoteMixTest] 3000 hits/s, {wave.Frames} frames per hit, {BLOCK_FRAMES}-frame mix P95 {timings[(int)(timings.Count * .95)]:F3} ms, peak {peak:F4}");
        }

        [Test]
        public void MissingAudioHasAPlayerReadablePreparationFailure()
        {
            var failure = Assert.Throws<InvalidDataException>(() =>
                PracticeAudioBank.PrepareAsync(null, CancellationToken.None).GetAwaiter().GetResult());
            Assert.That(failure.Message, Does.Contain("音频"));
        }

        [Test]
        public void CancelledPreparationCreatesNoProxy()
        {
            Assert.Catch<System.OperationCanceledException>(() =>
                PracticeAudioBank.PrepareAsync(null, new CancellationToken(true)).GetAwaiter().GetResult());
        }

        [Test]
        public void ARegisteredHoldCueCannotStartAnAudioRuntimeOutsidePlayMode()
        {
            var sound = new SoundManager();
            var clip = AudioClip.Create("edit-mode-hold", 64, 1, 48000, false);
            try
            {
                sound.RegisterExternalAudioClip("test", clip.name, clip);
                Assert.That(sound.ExistsCueName(clip.name), Is.True);
                Assert.That(sound.PlayHoldLoop(clip.name), Is.Zero);
                Assert.That(CriAtomAudioRuntime.Play(clip, 1f, 0f).id, Is.Zero);
                Assert.That(CriAtomPlugin.IsLibraryInitialized(), Is.False);
                Assert.That(GameObject.Find("CriAtomAudioRuntime"), Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(clip);
            }
        }

        [Test]
        public void VolumeAboveFullGoesThroughTheFilterAndFadesStayOnTheSource()
        {
            var owner = new GameObject("VolumeBoost");
            try
            {
                AudioSource source = owner.AddComponent<AudioSource>();
                AudioSourceGain.Apply(source, .5f);
                Assert.That(source.volume, Is.EqualTo(.5f).Within(.0001f));
                Assert.That(owner.GetComponent<AudioSourceGain>(), Is.Null);

                AudioSourceGain.Apply(source, 1.6f, .25f);
                Assert.That(source.volume, Is.EqualTo(.25f).Within(.0001f));
                AudioSourceGain gain = owner.GetComponent<AudioSourceGain>();
                Assert.That(gain, Is.Not.Null);
                Assert.That(gain.enabled, Is.True);
                Assert.That(AudioSourceGain.SetBoost(owner, 3f), Is.EqualTo(AudioSourceGain.MAX_VOLUME));

                AudioSourceGain.Apply(source, .8f);
                Assert.That(source.volume, Is.EqualTo(.8f).Within(.0001f));
                Assert.That(AudioSourceGain.SetBoost(owner, .8f), Is.EqualTo(1f));
                Assert.That(gain.enabled, Is.True, "back at or under 100% the filter passes samples through; switching it off breaks the mix");
                Assert.That(gain.Boost, Is.EqualTo(1f));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void AnAttachedGainWaitsIdleAndAnotherAttachReusesIt()
        {
            var owner = new GameObject("IdleGain");
            try
            {
                owner.AddComponent<AudioSource>();
                AudioSourceGain gain = AudioSourceGain.Attach(owner);
                Assert.That(gain, Is.Not.Null);
                Assert.That(gain.enabled, Is.True, "idle, not switched off");
                Assert.That(gain.Boost, Is.EqualTo(1f));

                Assert.That(gain.Follow(1.5f), Is.EqualTo(1.5f).Within(.0001f));
                Assert.That(gain.enabled, Is.True);
                Assert.That(AudioSourceGain.Attach(owner), Is.SameAs(gain));
                Assert.That(gain.enabled, Is.True, "attaching again leaves it idle, still enabled");
                Assert.That(gain.Boost, Is.EqualTo(1f));
                Assert.That(owner.GetComponents<AudioSourceGain>(), Has.Length.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void UiVolumeKeepsItsMakeUpGainAndReachesTheFiltersCeilingAtTheTop()
        {
            // The default 60% plays as it did before the filter took the part above 1: 1.2 times the clip.
            Assert.That(OpenSekai.App.UI.UiSound.Amplitude(.6f), Is.EqualTo(1.2f).Within(.0001f));
            Assert.That(OpenSekai.App.UI.UiSound.Amplitude(1f), Is.EqualTo(2f).Within(.0001f));
            Assert.That(OpenSekai.App.UI.UiSound.Amplitude(AudioSourceGain.MAX_VOLUME), Is.EqualTo(AudioSourceGain.MAX_BOOST));
            Assert.That(OpenSekai.App.UI.UiSound.Amplitude(3f), Is.EqualTo(AudioSourceGain.MAX_BOOST));
            Assert.That(OpenSekai.App.UI.UiSound.Amplitude(-1f), Is.Zero);
        }

        [Test]
        public void AnAmplitudePastFullVolumeKeepsTheSourceAtOrUnderOne()
        {
            var owner = new GameObject("Amplitude");
            try
            {
                AudioSource source = owner.AddComponent<AudioSource>();
                AudioSourceGain.ApplyAmplitude(source, .5f);
                Assert.That(source.volume, Is.EqualTo(.5f).Within(.0001f));
                Assert.That(owner.GetComponent<AudioSourceGain>(), Is.Null, "nothing to add at or under 1");

                AudioSourceGain.ApplyAmplitude(source, 3f);
                AudioSourceGain gain = owner.GetComponent<AudioSourceGain>();
                Assert.That(source.volume, Is.EqualTo(1f).Within(.0001f));
                Assert.That(gain.Boost, Is.EqualTo(3f).Within(.0001f), "past the settings' 200%, up to the filter's ceiling");
                Assert.That(gain.enabled, Is.True);

                AudioSourceGain.ApplyAmplitude(source, 9f);
                Assert.That(gain.Boost, Is.EqualTo(AudioSourceGain.MAX_BOOST));
                Assert.That(source.volume, Is.EqualTo(1f).Within(.0001f));

                AudioSourceGain.ApplyAmplitude(source, .7f);
                Assert.That(source.volume, Is.EqualTo(.7f).Within(.0001f));
                Assert.That(gain.enabled, Is.True, "idle at 1, never switched off");
                Assert.That(gain.Boost, Is.EqualTo(1f));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }
    }
}
