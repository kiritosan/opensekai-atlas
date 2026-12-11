using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenSekai.Tests.PlayMode
{
    /// <summary>
    /// Spike for downloading Sonolus previews in slices: how Unity decodes and plays the first
    /// <see cref="PREFIX_BYTES"/> of a preview file, and whether the clip can be swapped for the whole file mid-play
    /// without a gap. Writes its findings to TestResults/preview-slice-spike.txt (and the recorded output around each
    /// swap as WAV files beside it); asserts nothing.
    /// </summary>
    public sealed class PreviewSliceSpikeTests
    {
        private const int PREFIX_BYTES = 64 * 1024;
        private const float TAIL_LEAD = 1f;
        private const float TAIL_WATCH = 4f;
        private const float SILENT = 1e-4f;
        private const string SAMPLES_VARIABLE = "OPENSEKAI_PREVIEW_SPIKE_DIR";

        private readonly List<string> _logs = new List<string>();
        private readonly StringBuilder _report = new StringBuilder();
        private string _work;
        private string _results;
        private GameObject _host;
        private GameObject _sources;
        private PreviewSliceOutputTap _tap;

        [SetUp]
        public void SetUp()
        {
            _work = Path.Combine(Path.GetTempPath(), "preview-slice-spike-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_work);
            _results = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "TestResults");
            Directory.CreateDirectory(_results);
            _host = new GameObject("PreviewSliceSpike");
            _sources = new GameObject("PreviewSliceSpikeSources");
            if (Object.FindAnyObjectByType<AudioListener>() == null)
            {
                _host.AddComponent<AudioListener>();
                _tap = _host.AddComponent<PreviewSliceOutputTap>();
            }
            else
            {
                _tap = Object.FindAnyObjectByType<AudioListener>().gameObject.AddComponent<PreviewSliceOutputTap>();
            }

            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceivedThreaded += OnLog;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceivedThreaded -= OnLog;
            LogAssert.ignoreFailingMessages = false;
            if (_tap != null) Object.Destroy(_tap);
            if (_host != null) Object.Destroy(_host);
            if (_sources != null) Object.Destroy(_sources);
            try
            {
                Directory.Delete(_work, true);
            }
            catch (IOException)
            {
            }
        }

        [UnityTest]
        [Explicit("Spike: measures how Unity plays truncated preview files; writes TestResults/preview-slice-spike.txt.")]
        [Category("Spike")]
        [Timeout(900000)]
        public IEnumerator MeasuresTruncatedPreviewAudio()
        {
            // Decoder errors on cut files are findings, not failures.
            LogAssert.ignoreFailingMessages = true;
            _report.AppendLine("Preview slice spike  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                + "  Unity " + Application.unityVersion + "  output " + AudioSettings.outputSampleRate + " Hz"
                + "  prefix " + PREFIX_BYTES + " B");
            foreach ((string name, string path, AudioType type) in Samples())
            {
                yield return Measure(name, path, type);
            }

            string text = _report.ToString();
            File.WriteAllText(Path.Combine(_results, "preview-slice-spike.txt"), text);
            Debug.Log(text);
        }

        [UnityTest]
        [Explicit("Spike: plays real previews through the player and a Range server; writes TestResults/preview-slice-player.txt.")]
        [Category("Spike")]
        [Timeout(900000)]
        public IEnumerator PlaysPreviewsThroughThePlayerInTwoParts()
        {
            LogAssert.ignoreFailingMessages = true;
            _report.AppendLine("Preview slice through the player  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            foreach ((string name, string path, AudioType type) in Samples())
            {
                if (type == AudioType.WAV) continue;
                yield return PlayThroughPlayer(name, File.ReadAllBytes(path), type);
            }

            string text = _report.ToString();
            File.WriteAllText(Path.Combine(_results, "preview-slice-player.txt"), text);
            Debug.Log(text);
        }

        private IEnumerator PlayThroughPlayer(string name, byte[] bytes, AudioType type)
        {
            Func<string, string> previous = OpenSekai.Infrastructure.Sonolus.SonolusClient.CaptureResponder;
            var server = new SonolusPreviewSliceTests.RangeServer(bytes);
            OpenSekai.Infrastructure.Sonolus.SonolusClient.CaptureResponder = _ => server.Url;
            var screen = OpenSekai.App.UI.ServerScreen.Create();
            var line = new StringBuilder("  " + name.PadRight(9));
            try
            {
                screen.SetPresented(true, false);
                screen.Preview.Cache = new OpenSekai.App.UI.SonolusPreviewCache(Path.Combine(_work, "cache-" + name));
                var address = OpenSekai.Infrastructure.Sonolus.SonolusServerAddress.Parse("slice.test");
                var preview = OpenSekai.Infrastructure.Sonolus.SonolusSrl.From(new Newtonsoft.Json.Linq.JObject { ["url"] = "/p/" + name });
                byte[] head = bytes.Take(OpenSekai.App.UI.SonolusPreviewSlice.CHUNK_BYTES).ToArray();
                if (type == AudioType.MPEG)
                {
                    string headPath = Path.Combine(_work, name + "-head.mp3");
                    File.WriteAllBytes(headPath, head);
                    var decoded = new Loaded();
                    yield return Load(headPath, type, false, decoded);
                    line.Append("frames " + F(OpenSekai.App.UI.SonolusPreviewSlice.Mp3Seconds(head)) + "s, decoder " + F(decoded.Seconds) + "s; ");
                    Object.Destroy(decoded.Clip);
                }

                _tap.Begin();
                float start = Time.realtimeSinceStartup;
                screen.Preview.Play(address, preview, 0f, 0f);
                float partAt = -1f;
                float swapAt = -1f;
                int swapSample = -1;
                bool dropped = false;
                while (Time.realtimeSinceStartup - start < 15f)
                {
                    float now = Time.realtimeSinceStartup - start;
                    if (partAt < 0f && screen.Preview.IsPlayingPart) partAt = now;
                    if (partAt >= 0f && swapAt < 0f && !screen.Preview.IsPlayingPart)
                    {
                        swapAt = now;
                        swapSample = _tap.Count;
                    }

                    if (partAt >= 0f) dropped |= !screen.Preview.IsPlaying;
                    if (swapAt >= 0f && now - swapAt > 1.5f) break;
                    yield return null;
                }

                float[] recorded = _tap.End();
                screen.Preview.Stop(false);
                int channels = Math.Max(1, _tap.Channels);
                int rate = AudioSettings.outputSampleRate;
                // From the end of the fade-in to the end of the recording.
                int from = (int)((partAt + 0.6f) * rate);
                float silence = partAt < 0f ? -1f : LongestSilence(recorded, channels, Math.Min(from, recorded.Length / channels), recorded.Length / channels);
                string wav = Path.Combine(_results, "preview-slice-player-" + name + ".wav");
                WriteWav(wav, recorded, channels, rate);
                line.Append("part at " + F(partAt) + "s, whole at " + F(swapAt) + "s (sample " + (swapSample / channels) + "), requests "
                    + string.Join(" ", server.Ranges) + ", stopped mid-way " + dropped + ", longest silence after fade-in " + Ms(silence)
                    + (Peak(recorded) <= 0f ? " (OUTPUT SILENT)" : "") + ", " + Path.GetFileName(wav)
                    + (screen.Preview.LastFailure != null ? ", failure " + screen.Preview.LastFailure : ""));
            }
            finally
            {
                OpenSekai.Infrastructure.Sonolus.SonolusClient.CaptureResponder = previous;
                Object.Destroy(screen.gameObject);
                server.Dispose();
            }

            _report.AppendLine(line.ToString());
        }

        private IEnumerator Measure(string name, string source, AudioType type)
        {
            byte[] all = File.ReadAllBytes(source);
            string extension = type == AudioType.MPEG ? ".mp3" : type == AudioType.OGGVORBIS ? ".ogg" : ".wav";
            _report.AppendLine();
            _report.AppendLine("== " + name + "  " + Path.GetFileName(source) + "  " + all.Length + " B");

            string fullPath = Path.Combine(_work, name + "-full" + extension);
            File.WriteAllBytes(fullPath, all);
            var fullDecoded = new Loaded();
            yield return Load(fullPath, type, false, fullDecoded);
            var fullStreamed = new Loaded();
            yield return Load(fullPath, type, true, fullStreamed);
            _report.AppendLine("  full    stream: " + fullStreamed + " | decoded: " + fullDecoded);

            byte[] prefix = all.Take(Math.Min(PREFIX_BYTES, all.Length)).ToArray();
            byte[] fixedPrefix = Fix(prefix, type);
            var variants = new List<(string Label, byte[] Bytes)> { ("prefix", prefix) };
            if (fixedPrefix != null) variants.Add(("fixed", fixedPrefix));

            AudioClip swapClip = null;
            foreach ((string label, byte[] bytes) in variants)
            {
                string path = Path.Combine(_work, name + "-" + label + extension);
                File.WriteAllBytes(path, bytes);
                int mark = LogMark();
                var decoded = new Loaded();
                yield return Load(path, type, false, decoded);
                var streamed = new Loaded();
                yield return Load(path, type, true, streamed);
                var line = new StringBuilder("  " + label.PadRight(7) + " (" + bytes.Length + " B) stream: " + streamed + " | decoded: " + decoded);
                if (streamed.Clip != null)
                {
                    float available = decoded.Clip != null ? decoded.Seconds : streamed.Seconds;
                    yield return Tail(streamed.Clip, available, line);
                }

                line.Append(LogsSince(mark));
                _report.AppendLine(line.ToString());
                if (streamed.Clip != null && swapClip == null)
                {
                    swapClip = streamed.Clip;
                }
                else
                {
                    Object.Destroy(streamed.Clip);
                }

                Object.Destroy(decoded.Clip);
            }

            if (swapClip != null && fullStreamed.Clip != null)
            {
                foreach (bool scheduled in new[] { false, true })
                {
                    // A fresh streamed clip each time: the tail run above left it at its end.
                    string path = Path.Combine(_work, name + "-swap" + extension);
                    File.WriteAllBytes(path, variants[variants.Count - 1].Bytes);
                    var part = new Loaded();
                    yield return Load(path, type, true, part);
                    var whole = new Loaded();
                    yield return Load(fullPath, type, true, whole);
                    if (part.Clip == null || whole.Clip == null) continue;
                    int mark = LogMark();
                    var line = new StringBuilder("  swap " + (scheduled ? "scheduled" : "in place ") + ": ");
                    yield return Swap(part.Clip, whole.Clip, scheduled, name, line);
                    line.Append(LogsSince(mark));
                    _report.AppendLine(line.ToString());
                    Object.Destroy(part.Clip);
                    Object.Destroy(whole.Clip);
                }
            }

            Object.Destroy(swapClip);
            Object.Destroy(fullStreamed.Clip);
            Object.Destroy(fullDecoded.Clip);
        }

        /// <summary>Plays the last <see cref="TAIL_LEAD"/> seconds of what was decoded and watches what happens past it.</summary>
        private IEnumerator Tail(AudioClip clip, float available, StringBuilder line)
        {
            AudioSource source = NewSource();
            source.clip = clip;
            float from = Mathf.Max(0f, available - TAIL_LEAD);
            source.time = Mathf.Min(from, Mathf.Max(0f, clip.length - 0.05f));
            _tap.Begin();
            source.Play();
            float start = Time.realtimeSinceStartup;
            float stoppedAfter = -1f;
            float maxTime = 0f;
            while (Time.realtimeSinceStartup - start < TAIL_WATCH)
            {
                if (!source.isPlaying)
                {
                    stoppedAfter = Time.realtimeSinceStartup - start;
                    break;
                }

                maxTime = Mathf.Max(maxTime, source.time);
                yield return null;
            }

            float[] recorded = _tap.End();
            source.Stop();
            Object.Destroy(source);
            line.Append(" | tail from " + F(from) + "s: " + (stoppedAfter >= 0f ? "stopped after " + F(stoppedAfter) + "s" : "still playing after " + F(TAIL_WATCH) + "s")
                + ", time reached " + F(maxTime) + "s, last sound " + F(LastSound(recorded)) + "s after play"
                + (Peak(recorded) <= 0f ? " (OUTPUT SILENT: editor audio muted?)" : ""));
        }

        /// <summary>
        /// Plays <paramref name="part"/> from its start, then moves to the same point of <paramref name="whole"/>: in
        /// place (stop, change clip, seek, play) or scheduled on a second source at a DSP time.
        /// </summary>
        private IEnumerator Swap(AudioClip part, AudioClip whole, bool scheduled, string name, StringBuilder line)
        {
            AudioSource first = NewSource();
            AudioSource second = NewSource();
            first.clip = part;
            second.clip = whole;
            int rate = part.frequency;
            double startDsp = AudioSettings.dspTime + 0.2;
            first.PlayScheduled(startDsp);
            float playFor = Mathf.Min(1.2f, part.length * 0.5f);
            yield return WaitReal(playFor);
            _tap.Begin();
            yield return WaitReal(0.5f);
            int beforeSamples = _tap.Count;
            double swapDsp;
            AudioSource after;
            if (scheduled)
            {
                swapDsp = AudioSettings.dspTime + 0.2;
                second.timeSamples = (int)((swapDsp - startDsp) * rate);
                second.PlayScheduled(swapDsp);
                first.SetScheduledEndTime(swapDsp);
                after = second;
            }
            else
            {
                swapDsp = AudioSettings.dspTime;
                int position = first.timeSamples;
                first.Stop();
                first.clip = whole;
                first.timeSamples = position;
                first.Play();
                after = first;
            }

            yield return WaitReal(1f);
            double expected = (AudioSettings.dspTime - startDsp) * rate;
            int actual = after.timeSamples;
            float[] recorded = _tap.End();
            int channels = Math.Max(1, _tap.Channels);
            int splitFrame = beforeSamples / channels;
            float baseline = LongestSilence(recorded, channels, 0, splitFrame);
            float across = LongestSilence(recorded, channels, splitFrame, recorded.Length / channels);
            string wav = Path.Combine(_results, "preview-slice-spike-" + name + (scheduled ? "-scheduled" : "-inplace") + ".wav");
            WriteWav(wav, recorded, channels, AudioSettings.outputSampleRate);
            line.Append("longest silence before " + Ms(baseline) + " / across swap " + Ms(across)
                + ", position after 1 s off by " + Ms((float)((actual - expected) / rate)) + " (as reported by timeSamples)"
                + ", playing " + after.isPlaying + ", recorded " + Path.GetFileName(wav));
            first.Stop();
            second.Stop();
            Object.Destroy(first);
            Object.Destroy(second);
        }

        private IEnumerator Load(string path, AudioType type, bool stream, Loaded into)
        {
            float start = Time.realtimeSinceStartup;
            using (UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, type))
            {
                var handler = (DownloadHandlerAudioClip)request.downloadHandler;
                handler.streamAudio = stream;
                handler.compressed = false;
                yield return request.SendWebRequest();
                into.Ms = (Time.realtimeSinceStartup - start) * 1000f;
                into.Stream = stream;
                if (request.result != UnityWebRequest.Result.Success)
                {
                    into.Error = request.result + " " + request.error;
                    yield break;
                }

                try
                {
                    into.Clip = DownloadHandlerAudioClip.GetContent(request);
                }
                catch (Exception exception)
                {
                    into.Error = exception.GetType().Name + " " + exception.Message;
                }
            }

            if (into.Clip == null)
            {
                into.Error ??= "no clip";
                yield break;
            }

            float wait = Time.realtimeSinceStartup;
            while (into.Clip.loadState == AudioDataLoadState.Loading && Time.realtimeSinceStartup - wait < 3f)
            {
                yield return null;
            }

            into.State = into.Clip.loadState;
            if (!stream && into.Clip.loadState == AudioDataLoadState.Loaded)
            {
                // RMS of the last quarter second: garbage or silence there would show a decoder that gave up.
                int frames = Math.Min(into.Clip.samples, into.Clip.frequency / 4);
                if (frames > 0)
                {
                    var data = new float[frames * into.Clip.channels];
                    if (into.Clip.GetData(data, into.Clip.samples - frames))
                    {
                        into.TailRms = Mathf.Sqrt(data.Sum(x => x * x) / data.Length);
                    }
                }
            }
        }

        private sealed class Loaded
        {
            internal AudioClip Clip;
            internal string Error;
            internal float Ms;
            internal bool Stream;
            internal AudioDataLoadState State;
            internal float TailRms = -1f;

            internal float Seconds => Clip == null || Clip.frequency == 0 ? 0f : (float)Clip.samples / Clip.frequency;

            public override string ToString()
            {
                if (Clip == null) return "FAILED (" + Error + ") " + F(Ms) + "ms";
                return "ok " + F(Seconds) + "s (" + Clip.frequency + " Hz x" + Clip.channels + ", " + State + ") " + F(Ms) + "ms"
                    + (!Stream && TailRms >= 0f ? ", tail rms " + TailRms.ToString("0.0000", CultureInfo.InvariantCulture) : "");
            }
        }

        private IEnumerable<(string Name, string Path, AudioType Type)> Samples()
        {
            string directory = Environment.GetEnvironmentVariable(SAMPLES_VARIABLE);
            if (string.IsNullOrEmpty(directory)) directory = Path.Combine(Application.temporaryCachePath, "SonolusPreview");
            var seen = new HashSet<string>();
            if (Directory.Exists(directory))
            {
                foreach (string file in Directory.GetFiles(directory, "*.mp3").OrderBy(file => file, StringComparer.Ordinal))
                {
                    byte[] bytes = File.ReadAllBytes(file);
                    int at = Mp3TagAt(bytes);
                    string tag = at < 0 ? "none" : Encoding.ASCII.GetString(bytes, at, 4);
                    if (seen.Add(tag)) yield return ("mp3-" + tag, file, AudioType.MPEG);
                }
            }
            else
            {
                _report.AppendLine("(no MP3 samples: " + directory + " does not exist; set " + SAMPLES_VARIABLE + ")");
            }

            string ogg = Path.Combine(Application.dataPath, "Game", "Resources", "Music", "starry_night_sky.ogg");
            if (File.Exists(ogg)) yield return ("ogg", ogg, AudioType.OGGVORBIS);

            string wav = Path.Combine(_work, "tone-source.wav");
            File.WriteAllBytes(wav, Tone(44100, 2, 30));
            yield return ("wav", wav, AudioType.WAV);
        }

        /// <summary>
        /// A prefix repaired the cheap way for its format: an MP3's Xing/Info/VBRI tag (which declares the whole file's
        /// frames) blanked, a WAV's header sizes set to what is there, an OGG cut back to its last whole page.
        /// Null when there is nothing to repair.
        /// </summary>
        private static byte[] Fix(byte[] prefix, AudioType type)
        {
            byte[] copy = (byte[])prefix.Clone();
            switch (type)
            {
                case AudioType.MPEG:
                {
                    int at = Mp3TagAt(copy);
                    if (at < 0) return null;
                    for (int i = 0; i < 4; i++) copy[at + i] = 0;
                    return copy;
                }
                case AudioType.WAV:
                {
                    int data = IndexOf(copy, "data", 12);
                    int fmt = IndexOf(copy, "fmt ", 12);
                    if (data < 0 || fmt < 0) return null;
                    int block = BitConverter.ToInt16(copy, fmt + 8 + 12);
                    int size = (copy.Length - (data + 8)) / block * block;
                    Array.Resize(ref copy, data + 8 + size);
                    BitConverter.GetBytes(copy.Length - 8).CopyTo(copy, 4);
                    BitConverter.GetBytes(size).CopyTo(copy, data + 4);
                    return copy;
                }
                case AudioType.OGGVORBIS:
                {
                    int last = LastIndexOf(copy, "OggS");
                    return last > 0 ? copy.Take(last).ToArray() : null;
                }
                default:
                    return null;
            }
        }

        private static int Mp3TagAt(byte[] bytes)
        {
            int start = 0;
            if (bytes.Length > 10 && bytes[0] == 'I' && bytes[1] == 'D' && bytes[2] == '3')
            {
                start = 10 + ((bytes[6] & 0x7f) << 21 | (bytes[7] & 0x7f) << 14 | (bytes[8] & 0x7f) << 7 | (bytes[9] & 0x7f));
            }

            while (start < bytes.Length - 1 && !(bytes[start] == 0xFF && (bytes[start + 1] & 0xE0) == 0xE0)) start++;
            int end = Math.Min(bytes.Length - 4, start + 200);
            foreach (string tag in new[] { "Xing", "Info", "VBRI" })
            {
                int at = IndexOf(bytes, tag, start, end);
                if (at >= 0) return at;
            }

            return -1;
        }

        private static int IndexOf(byte[] bytes, string text, int from, int to = -1)
        {
            if (to < 0) to = bytes.Length - text.Length;
            for (int i = from; i <= to; i++)
            {
                int j = 0;
                while (j < text.Length && bytes[i + j] == text[j]) j++;
                if (j == text.Length) return i;
            }

            return -1;
        }

        private static int LastIndexOf(byte[] bytes, string text)
        {
            for (int i = bytes.Length - text.Length; i >= 0; i--)
            {
                int j = 0;
                while (j < text.Length && bytes[i + j] == text[j]) j++;
                if (j == text.Length) return i;
            }

            return -1;
        }

        private static byte[] Tone(int rate, int channels, int seconds)
        {
            int frames = rate * seconds;
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            WriteWavHeader(writer, rate, channels, frames * channels * 2);
            for (int i = 0; i < frames; i++)
            {
                // A slow sweep, never silent, so a gap in the output is the player's.
                float t = (float)i / rate;
                short value = (short)(0.3f * Mathf.Sin(2f * Mathf.PI * (220f + 20f * t) * t) * short.MaxValue);
                for (int c = 0; c < channels; c++) writer.Write(value);
            }

            return stream.ToArray();
        }

        private static void WriteWav(string path, float[] samples, int channels, int rate)
        {
            using var writer = new BinaryWriter(File.Create(path));
            WriteWavHeader(writer, rate, channels, samples.Length * 2);
            foreach (float sample in samples) writer.Write((short)(Mathf.Clamp(sample, -1f, 1f) * short.MaxValue));
        }

        private static void WriteWavHeader(BinaryWriter writer, int rate, int channels, int dataBytes)
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + dataBytes);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)channels);
            writer.Write(rate);
            writer.Write(rate * channels * 2);
            writer.Write((short)(channels * 2));
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(dataBytes);
        }

        private float LastSound(float[] recorded)
        {
            int channels = Math.Max(1, _tap.Channels);
            for (int i = recorded.Length - 1; i >= 0; i--)
            {
                if (Mathf.Abs(recorded[i]) > SILENT) return (float)(i / channels) / AudioSettings.outputSampleRate;
            }

            return 0f;
        }

        private static float Peak(float[] recorded) => recorded.Length == 0 ? 0f : recorded.Max(Mathf.Abs);

        /// <summary>The longest run of silent frames between two frame indices, in seconds.</summary>
        private static float LongestSilence(float[] recorded, int channels, int fromFrame, int toFrame)
        {
            int longest = 0;
            int run = 0;
            for (int frame = fromFrame; frame < toFrame; frame++)
            {
                bool silent = true;
                for (int c = 0; c < channels && silent; c++) silent = Mathf.Abs(recorded[frame * channels + c]) <= SILENT;
                run = silent ? run + 1 : 0;
                longest = Math.Max(longest, run);
            }

            return (float)longest / AudioSettings.outputSampleRate;
        }

        private AudioSource NewSource()
        {
            AudioSource source = _sources.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0f;
            source.volume = 1f;
            return source;
        }

        private static IEnumerator WaitReal(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end) yield return null;
        }

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Log) return;
            lock (_logs) _logs.Add(type + ": " + condition.Split('\n')[0]);
        }

        private int LogMark()
        {
            lock (_logs) return _logs.Count;
        }

        private string LogsSince(int mark)
        {
            lock (_logs)
            {
                return _logs.Count > mark ? " | logs: " + string.Join(" / ", _logs.Skip(mark).Distinct()) : "";
            }
        }

        private static string F(float value) => value.ToString("0.00", CultureInfo.InvariantCulture);

        private static string Ms(float seconds) => (seconds * 1000f).ToString("0", CultureInfo.InvariantCulture) + " ms";
    }

    /// <summary>Records the mixed output while asked to, for <see cref="PreviewSliceSpikeTests"/>.</summary>
    internal sealed class PreviewSliceOutputTap : MonoBehaviour
    {
        private readonly float[] _buffer = new float[48000 * 2 * 8];
        private volatile int _count;
        private volatile bool _recording;

        internal int Channels { get; private set; }

        internal int Count => _count;

        internal void Begin()
        {
            _count = 0;
            _recording = true;
        }

        internal float[] End()
        {
            _recording = false;
            var copy = new float[_count];
            Array.Copy(_buffer, copy, copy.Length);
            return copy;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            Channels = channels;
            if (!_recording) return;
            int count = _count;
            int n = Math.Min(data.Length, _buffer.Length - count);
            Array.Copy(data, 0, _buffer, count, n);
            _count = count + n;
        }
    }
}
