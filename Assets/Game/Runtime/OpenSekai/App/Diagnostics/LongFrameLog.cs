using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using OpenSekai.App.UI;
using OpenSekai.Shared.Diagnostics;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.Rendering;

namespace OpenSekai.Diagnostics
{
    /// <summary>
    /// Says where each long frame went, one line per frame, while frame timing logging is on
    /// (default on, independent of test mode). A release player has no profiler, so the engine's
    /// share comes from time stamps planted in the player loop, the game's own share from
    /// <see cref="FrameSpans"/>, and glyph additions from the growth of the page fonts.
    /// </summary>
    internal static class LongFrameLog
    {
        /// <summary>Three frames at 120 Hz; ceiling for the adaptive long-frame threshold.</summary>
        internal const double THRESHOLD_MS = 25d;

        private const string ENABLED_PREF_KEY = "diagnostics.default_trace.frame_timing";
        private const double MINIMUM_PART_MS = 1d;
        private const double MINIMUM_SPAN_MS = 0.2d;
        private const double MIN_LONG_FRAME_LOG_INTERVAL_SECONDS = 0.25d;
        private const int SPAN_BUFFER_CAPACITY = 64;
        private const int WINDOW_SPAN_CAPACITY = 32;

        // Each stamp opens the stretch named here; the next stamp, or the next frame, closes it.
        private static readonly string[] _phases =
        {
            "init", "early", "fixed", "preUpdate", "update", "preLate", "lateUpdate", "afterLateUpdate", "postLate",
            "canvases", "afterCanvases", "render", "afterRender",
        };

        /// <summary>How often the average of the ordinary frames is written.</summary>
        private const double WINDOW_SECONDS = 5d;

        private static readonly long[] _stamps = new long[_phases.Length];
        private static readonly double[] _sums = new double[_phases.Length];
        private static readonly string[] _frameSpanLabels = new string[SPAN_BUFFER_CAPACITY];
        private static readonly double[] _frameSpanMs = new double[SPAN_BUFFER_CAPACITY];
        private static readonly string[] _windowSpanLabels = new string[WINDOW_SPAN_CAPACITY];
        private static readonly double[] _windowSpanSums = new double[WINDOW_SPAN_CAPACITY];
        private static readonly double[] _windowSpanMax = new double[WINDOW_SPAN_CAPACITY];
        private static readonly int[] _windowSpanHits = new int[WINDOW_SPAN_CAPACITY];
        private static readonly FrameTiming[] _frameTimings = new FrameTiming[1];
        private static readonly StringBuilder _text = new StringBuilder(384);
        private static bool _installed;
        private static bool _frameOpen;
        private static int _glyphs;
        private static int _collections;
        private static int _frames;
        private static int _windowSpanCount;
        private static int _timingSamples;
        private static double _gpuSum;
        private static double _gpuMax;
        private static double _rtSum;
        private static double _rtMax;
        private static double _mainSum;
        private static double _waitSum;
        private static double _waitMax;
        private static long _windowStart;
        private static long _lastLongFrameLogStamp;
        private static int _suppressedLongFrames;
        private static FrameSpans.Scope _camera;
        private static ConditionalWeakTable<Camera, string> _cameraLabels = new ConditionalWeakTable<Camera, string>();

        internal static bool IsInstalled => _installed;

        internal static bool Enabled
        {
            get => PlayerPrefs.GetInt(ENABLED_PREF_KEY, 1) != 0;
            set
            {
                PlayerPrefs.SetInt(ENABLED_PREF_KEY, value ? 1 : 0);
                PlayerPrefs.Save();
                Refresh();
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap() => Refresh();

        internal static void Refresh()
        {
            if (Enabled) Install();
            else Remove();
        }

        internal static void Install()
        {
            if (_installed) return;
            _installed = true;
            _frameOpen = false;
            ResetWindowStats(Stopwatch.GetTimestamp());
            _lastLongFrameLogStamp = 0L;
            _suppressedLongFrames = 0;
            _glyphs = LibraryUi.LoadedGlyphCount;
            _collections = GC.CollectionCount(0);
            FrameSpans.Drain(null, 0d);
            FrameSpans.Active = true;

            PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
            PlayerLoopSystem[] systems = loop.subSystemList;
            for (int i = 0; i < systems.Length; i++)
            {
                Type type = systems[i].type;
                if (type == typeof(Initialization)) systems[i] = WithStampAtStart(systems[i], 0);
                else if (type == typeof(EarlyUpdate)) systems[i] = WithStampAtStart(systems[i], 1);
                else if (type == typeof(FixedUpdate)) systems[i] = WithStampAtStart(systems[i], 2);
                else if (type == typeof(PreUpdate)) systems[i] = WithStampAtStart(systems[i], 3);
                else if (type == typeof(Update)) systems[i] = WithStampAtStart(systems[i], 4);
                else if (type == typeof(PreLateUpdate))
                {
                    systems[i] = WithStampsAround(WithStampAtStart(systems[i], 5), typeof(PreLateUpdate.ScriptRunBehaviourLateUpdate), 6);
                }
                else if (type == typeof(PostLateUpdate))
                {
                    PlayerLoopSystem late = WithStampAtStart(systems[i], 8);
                    late = WithStampsAround(late, typeof(PostLateUpdate.PlayerUpdateCanvases), 9);
                    systems[i] = WithStampsAround(late, typeof(PostLateUpdate.FinishFrameRendering), 11);
                }
            }

            loop.subSystemList = systems;
            PlayerLoop.SetPlayerLoop(loop);
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
        }

        internal static void Remove()
        {
            if (!_installed) return;
            _installed = false;
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
            _camera.Dispose();
            _camera = default;
            _cameraLabels = new ConditionalWeakTable<Camera, string>();
            FrameSpans.Active = false;
            FrameSpans.Drain(null, 0d);

            PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
            PlayerLoopSystem[] systems = loop.subSystemList;
            for (int i = 0; i < systems.Length; i++)
            {
                if (systems[i].subSystemList == null) continue;
                var kept = new List<PlayerLoopSystem>(systems[i].subSystemList);
                kept.RemoveAll(system => system.type == typeof(LongFrameLog));
                systems[i].subSystemList = kept.ToArray();
            }

            loop.subSystemList = systems;
            PlayerLoop.SetPlayerLoop(loop);
        }

        /// <summary>
        /// The line for one frame: its length, each stretch and span of a millisecond or more, how
        /// many glyphs the fonts gained and how many collections ran. A stamp of zero is a stretch
        /// the player loop did not have.
        /// </summary>
        internal static string Describe(long[] stamps, long end, int glyphsAdded, int collections, StringBuilder text)
        {
            double perTick = 1000d / Stopwatch.Frequency;
            text.Clear();
            text.Append("[LongFrame] ms=").Append(((end - stamps[0]) * perTick).ToString("F1", CultureInfo.InvariantCulture));
            if (glyphsAdded > 0) text.Append(" glyphs=+").Append(glyphsAdded);
            if (collections > 0) text.Append(" gc=").Append(collections);
            text.Append(" |");
            for (int i = 0; i < stamps.Length; i++)
            {
                double ms = PartMs(stamps, i, end);
                if (ms >= MINIMUM_PART_MS) text.Append(' ').Append(_phases[i]).Append('=').Append(ms.ToString("F1", CultureInfo.InvariantCulture));
            }

            text.Append(" |");
            FrameSpans.Drain(text, MINIMUM_PART_MS);
            return text.ToString();
        }

        /// <summary>
        /// The line for a window of ordinary frames: how many there were and each stretch's mean, to a
        /// hundredth of a millisecond. It shows the steady cost a long frame does not, such as the
        /// scripts of pages that stay built while hidden.
        /// </summary>
        internal static string DescribeWindow(double[] sums, int frames, StringBuilder text)
        {
            text.Clear();
            text.Append("[FrameWork] frames=").Append(frames).Append(" |");
            for (int i = 0; i < sums.Length; i++)
            {
                double mean = sums[i] / frames;
                if (mean >= 0.01d) text.Append(' ').Append(_phases[i]).Append('=').Append(mean.ToString("F2", CultureInfo.InvariantCulture));
            }

            return text.ToString();
        }

        /// <summary>The length of stretch <paramref name="index"/> in milliseconds, or −1 when the loop did not have it.</summary>
        private static double PartMs(long[] stamps, int index, long end)
        {
            if (stamps[index] == 0L) return -1d;
            long next = end;
            for (int n = index + 1; n < stamps.Length; n++)
            {
                if (stamps[n] == 0L) continue;
                next = stamps[n];
                break;
            }

            return (next - stamps[index]) * 1000d / Stopwatch.Frequency;
        }

        private static void Stamp(int index)
        {
            long now = Stopwatch.GetTimestamp();
            if (index == 0)
            {
                CloseFrame(now);
                Array.Clear(_stamps, 0, _stamps.Length);
                _frameOpen = true;
            }

            _stamps[index] = now;
        }

        private static void CloseFrame(long now)
        {
            int glyphs = LibraryUi.LoadedGlyphCount;
            int collections = GC.CollectionCount(0);
            int spanCount = FrameSpans.CopyAndClear(_frameSpanLabels, _frameSpanMs);

            FrameTimingManager.CaptureFrameTimings();
            bool hasTiming = FrameTimingManager.GetLatestTimings(1u, _frameTimings) > 0u;
            FrameTiming timing = hasTiming ? _frameTimings[0] : default;

            if (_frameOpen)
            {
                double frameMs = (now - _stamps[0]) * 1000d / Stopwatch.Frequency;
                double thresholdMs = ResolveThresholdMs();
                if (frameMs >= thresholdMs)
                {
                    if (_lastLongFrameLogStamp == 0L
                        || (now - _lastLongFrameLogStamp) >= MIN_LONG_FRAME_LOG_INTERVAL_SECONDS * Stopwatch.Frequency)
                    {
                        LiveTrace.WritePerformance(DescribeDetailed(
                            _stamps, now, glyphs - _glyphs, collections - _collections,
                            _frameSpanLabels, _frameSpanMs, spanCount,
                            hasTiming, in timing, _suppressedLongFrames, _text));
                        _lastLongFrameLogStamp = now;
                        _suppressedLongFrames = 0;
                    }
                    else
                    {
                        _suppressedLongFrames++;
                    }
                }

                Accumulate(now, spanCount, hasTiming, in timing);
            }

            ClearFrameSpanLabels(spanCount);
            _glyphs = glyphs;
            _collections = collections;
            if ((now - _windowStart) < WINDOW_SECONDS * Stopwatch.Frequency) return;
            if (_frames > 0) LiveTrace.WritePerformance(DescribeWindowDetailed(_text));
            ResetWindowStats(now);
        }

        internal static double ResolveThresholdMs()
        {
            double refresh = Screen.currentResolution.refreshRateRatio.value;
            int target = Application.targetFrameRate;
            double hz = refresh > 0d ? refresh : 60d;
            if (target > 0) hz = Math.Min(hz, target);
            hz = Math.Clamp(hz, 30d, 240d);
            double budgetMs = 1000d / hz;
            return Math.Min(THRESHOLD_MS, Math.Max(10d, budgetMs * 1.35d));
        }

        private static string DescribeDetailed(
            long[] stamps,
            long end,
            int glyphsAdded,
            int collections,
            string[] spanLabels,
            double[] spanMs,
            int spanCount,
            bool hasTiming,
            in FrameTiming timing,
            int suppressed,
            StringBuilder text)
        {
            double perTick = 1000d / Stopwatch.Frequency;
            text.Clear();
            text.Append("[LongFrame] ms=").Append(((end - stamps[0]) * perTick).ToString("F1", CultureInfo.InvariantCulture));
            if (glyphsAdded > 0) text.Append(" glyphs=+").Append(glyphsAdded);
            if (collections > 0) text.Append(" gc=").Append(collections);
            if (suppressed > 0) text.Append(" suppressed=").Append(suppressed);
            if (hasTiming)
            {
                text.Append(" | gpu=").Append(timing.gpuFrameTime.ToString("F2", CultureInfo.InvariantCulture))
                    .Append(" cpu=").Append(timing.cpuFrameTime.ToString("F2", CultureInfo.InvariantCulture))
                    .Append(" main=").Append(timing.cpuMainThreadFrameTime.ToString("F2", CultureInfo.InvariantCulture))
                    .Append(" rt=").Append(timing.cpuRenderThreadFrameTime.ToString("F2", CultureInfo.InvariantCulture))
                    .Append(" wait=").Append(timing.cpuMainThreadPresentWaitTime.ToString("F2", CultureInfo.InvariantCulture));
            }

            text.Append(" |");
            for (int i = 0; i < stamps.Length; i++)
            {
                double ms = PartMs(stamps, i, end);
                if (ms >= MINIMUM_PART_MS) text.Append(' ').Append(_phases[i]).Append('=').Append(ms.ToString("F1", CultureInfo.InvariantCulture));
            }

            text.Append(" |");
            for (int i = 0; i < spanCount; i++)
            {
                if (spanMs[i] >= MINIMUM_SPAN_MS)
                {
                    text.Append(' ').Append(spanLabels[i]).Append('=').Append(spanMs[i].ToString("F2", CultureInfo.InvariantCulture));
                }
            }

            return text.ToString();
        }

        private static string DescribeWindowDetailed(StringBuilder text)
        {
            DescribeWindow(_sums, _frames, text);
            if (_timingSamples > 0)
            {
                double inv = 1d / _timingSamples;
                text.Append(" | gpu=").Append((_gpuSum * inv).ToString("F2", CultureInfo.InvariantCulture))
                    .Append('/').Append(_gpuMax.ToString("F2", CultureInfo.InvariantCulture))
                    .Append(" rt=").Append((_rtSum * inv).ToString("F2", CultureInfo.InvariantCulture))
                    .Append('/').Append(_rtMax.ToString("F2", CultureInfo.InvariantCulture))
                    .Append(" main=").Append((_mainSum * inv).ToString("F2", CultureInfo.InvariantCulture))
                    .Append(" wait=").Append((_waitSum * inv).ToString("F2", CultureInfo.InvariantCulture))
                    .Append('/').Append(_waitMax.ToString("F2", CultureInfo.InvariantCulture));
            }

            if (_windowSpanCount > 0)
            {
                text.Append(" |");
                for (int i = 0; i < _windowSpanCount; i++)
                {
                    double mean = _windowSpanSums[i] / _frames;
                    if (mean < 0.01d && _windowSpanMax[i] < 0.5d) continue;
                    text.Append(' ').Append(_windowSpanLabels[i])
                        .Append('=').Append(mean.ToString("F2", CultureInfo.InvariantCulture))
                        .Append('/').Append(_windowSpanMax[i].ToString("F2", CultureInfo.InvariantCulture))
                        .Append('(').Append(_windowSpanHits[i]).Append(')');
                }
            }

            return text.ToString();
        }

        private static void Accumulate(long end, int spanCount, bool hasTiming, in FrameTiming timing)
        {
            for (int i = 0; i < _stamps.Length; i++)
            {
                double ms = PartMs(_stamps, i, end);
                if (ms > 0d) _sums[i] += ms;
            }

            if (hasTiming)
            {
                _timingSamples++;
                _gpuSum += timing.gpuFrameTime;
                if (timing.gpuFrameTime > _gpuMax) _gpuMax = timing.gpuFrameTime;
                _rtSum += timing.cpuRenderThreadFrameTime;
                if (timing.cpuRenderThreadFrameTime > _rtMax) _rtMax = timing.cpuRenderThreadFrameTime;
                _mainSum += timing.cpuMainThreadFrameTime;
                _waitSum += timing.cpuMainThreadPresentWaitTime;
                if (timing.cpuMainThreadPresentWaitTime > _waitMax) _waitMax = timing.cpuMainThreadPresentWaitTime;
            }

            for (int i = 0; i < spanCount; i++)
            {
                AccumulateWindowSpan(_frameSpanLabels[i], _frameSpanMs[i]);
            }

            _frames++;
        }

        private static void AccumulateWindowSpan(string label, double ms)
        {
            if (string.IsNullOrEmpty(label)) return;
            for (int i = 0; i < _windowSpanCount; i++)
            {
                if (_windowSpanLabels[i] != label) continue;
                _windowSpanSums[i] += ms;
                if (ms > _windowSpanMax[i]) _windowSpanMax[i] = ms;
                _windowSpanHits[i]++;
                return;
            }

            if (_windowSpanCount >= WINDOW_SPAN_CAPACITY) return;
            _windowSpanLabels[_windowSpanCount] = label;
            _windowSpanSums[_windowSpanCount] = ms;
            _windowSpanMax[_windowSpanCount] = ms;
            _windowSpanHits[_windowSpanCount] = 1;
            _windowSpanCount++;
        }

        private static void ClearFrameSpanLabels(int count)
        {
            for (int i = 0; i < count; i++) _frameSpanLabels[i] = null;
        }

        private static void ResetWindowStats(long now)
        {
            Array.Clear(_sums, 0, _sums.Length);
            Array.Clear(_windowSpanLabels, 0, _windowSpanCount);
            Array.Clear(_windowSpanSums, 0, _windowSpanCount);
            Array.Clear(_windowSpanMax, 0, _windowSpanCount);
            Array.Clear(_windowSpanHits, 0, _windowSpanCount);
            _windowSpanCount = 0;
            _frames = 0;
            _timingSamples = 0;
            _gpuSum = 0d;
            _gpuMax = 0d;
            _rtSum = 0d;
            _rtMax = 0d;
            _mainSum = 0d;
            _waitSum = 0d;
            _waitMax = 0d;
            _windowStart = now;
        }

        private static PlayerLoopSystem WithStampAtStart(PlayerLoopSystem parent, int index)
        {
            var children = new List<PlayerLoopSystem>(parent.subSystemList ?? Array.Empty<PlayerLoopSystem>());
            children.Insert(0, StampSystem(index));
            parent.subSystemList = children.ToArray();
            return parent;
        }

        private static PlayerLoopSystem WithStampsAround(PlayerLoopSystem parent, Type target, int index)
        {
            var children = new List<PlayerLoopSystem>(parent.subSystemList);
            int at = children.FindIndex(system => system.type == target);
            if (at < 0) return parent;
            children.Insert(at + 1, StampSystem(index + 1));
            children.Insert(at, StampSystem(index));
            parent.subSystemList = children.ToArray();
            return parent;
        }

        // The render stretch is every camera's turn in one; a span per camera says whose turn a stall was.
        private static void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            string label = _cameraLabels.GetValue(camera, static key => "camera:" + key.name);
            _camera = FrameSpans.Measure(label);
        }

        private static void EndCamera(ScriptableRenderContext context, Camera camera)
        {
            _camera.Dispose();
            _camera = default;
        }

        private static PlayerLoopSystem StampSystem(int index) => new PlayerLoopSystem
        {
            type = typeof(LongFrameLog),
            updateDelegate = () => Stamp(index),
        };
    }
}
