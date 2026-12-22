using System;
using System.IO;
using System.Collections.Generic;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;

namespace OpenSekai.App.UI
{
    // Prepared on the chart worker. Never read a file or synthesize a clip on a hit.
    internal sealed class DjSamples
    {
        internal readonly struct Sound
        {
            internal float[] Pcm { get; }
            internal int Channels { get; }
            internal int Rate { get; }

            internal Sound(float[] pcm, int channels, int rate)
            {
                Pcm = pcm;
                Channels = channels;
                Rate = rate;
            }
        }

        internal Sound Tap { get; }
        internal Sound Forward { get; }
        internal Sound Reverse { get; }

        internal DjSamples(IEnumerable<MaterialAudioBinding> bindings)
        {
            var clips = new Dictionary<string, Sound>();
            foreach (var binding in bindings)
            {
                if (binding.Source == null) continue;
                try
                {
                    byte[] data = MaterialPackArchive.ReadVerified(binding.Path, binding.Media.Hash);
                    var wave = MaterialPackWave.Read(data);
                    if (wave.Frames <= wave.Rate)
                        clips[binding.Slot] = new Sound(wave.Decode(data, 0, wave.Frames), wave.Channels, wave.Rate);
                }
                catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    UnityEngine.Debug.LogWarning($"DJ {binding.Slot}: {e.Message}");
                }
            }
            Tap = clips.TryGetValue(MaterialPackAudio.DJ_TAP, out var tap) ? tap : Synthesize(0);
            Forward = clips.TryGetValue(MaterialPackAudio.DJ_FORWARD, out var forward) ? forward : Synthesize(1);
            Reverse = clips.TryGetValue(MaterialPackAudio.DJ_REVERSE, out var reverse) ? reverse : Synthesize(-1);
        }

        internal DjSamples(string directory)
        {
            Tap = Read(directory, "hit.wav", 0);
            Forward = Read(directory, "scratch_forward.wav", 1);
            Reverse = Read(directory, "scratch_backward.wav", -1);
        }

        private static Sound Read(string directory, string file, int direction)
        {
            try
            {
                string path = Path.Combine(directory, file);
                if (File.Exists(path))
                {
                    using var reader = new BinaryReader(File.OpenRead(path));
                    if (reader.BaseStream.Length <= 256 * 1024)
                    {
                        byte[] data = reader.ReadBytes((int)reader.BaseStream.Length);
                        var wave = MaterialPackWave.Read(data);
                        if (wave.Frames <= wave.Rate)
                            return new Sound(wave.Decode(data, 0, wave.Frames), wave.Channels, wave.Rate);
                    }
                }
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // A partial or unreadable personal pack should not block the song.
            }
            return Synthesize(direction);
        }

        private static Sound Synthesize(int direction)
        {
            const int RATE = 48000;
            var samples = new float[direction == 0 ? 2400 : direction > 0 ? 8208 : 9600];
            var noise = new Random(731 + direction);
            double phase = 0, low = 0, high = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                double t = (double)i / (samples.Length - 1);
                double grain = noise.NextDouble() * 2 - 1;
                double value;
                if (direction == 0)
                {
                    phase += 2 * Math.PI * (650 + 1450 * Math.Exp(-t * 30)) / RATE;
                    value = (.57 * Math.Sin(phase) + .32 * grain) * Math.Exp(-t * 8);
                }
                else
                {
                    // Sweep a narrow, noisy resonance like a stylus accelerating across grooves.
                    double sweep = direction > 0 ? t : 1 - t;
                    double speed = .12 + .88 * Math.Sin(Math.PI * .85 * sweep);
                    phase += 2 * Math.PI * (160 + 610 * speed * speed) / RATE;
                    low += (.04 + .37 * speed) * (grain - low);
                    high += (.015 + .09 * speed) * (low - high);
                    double tone = Math.Sin(phase + .85 * Math.Sin(phase * 2.03));
                    value = (.25 * tone + 1.15 * (low - high)) * Math.Sin(Math.PI * t);
                }
                samples[i] = (float)(Math.Tanh(value * 1.5) * Math.Min(1, i / 44d) *
                    Math.Min(1, (samples.Length - 1 - i) / 120d));
            }
            return new Sound(samples, 1, RATE);
        }
    }
}
