using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace OpenSekai.Shared.Diagnostics
{
    /// <summary>
    /// Named stretches of main-thread work inside one frame, for the long-frame log. A release
    /// player has no profiler markers, so the code that is suspected of a stall says so itself.
    /// Free while <see cref="Active"/> is off: nothing is timed, joined or stored.
    /// </summary>
    public static class FrameSpans
    {
        private const int CAPACITY = 64;

        private static readonly string[] _labels = new string[CAPACITY];
        private static readonly long[] _ticks = new long[CAPACITY];
        private static int _count;

        public static bool Active { get; set; }

        /// <summary>Times the code up to the scope's disposal. Main thread only.</summary>
        public static Scope Measure(string label) => new Scope(Active ? label : null);

        /// <summary>As <see cref="Measure(string)"/>, reported as <c>label:detail</c>.</summary>
        public static Scope Measure(string label, string detail) => new Scope(Active ? label + ":" + detail : null);

        /// <summary>
        /// Appends <c> label=ms</c> for every span of at least <paramref name="minimumMs"/> recorded
        /// since the last call, in the order they first ran, and forgets them all.
        /// </summary>
        public static void Drain(StringBuilder text, double minimumMs)
        {
            for (int i = 0; i < _count; i++)
            {
                double ms = _ticks[i] * 1000d / Stopwatch.Frequency;
                if (text != null && ms >= minimumMs)
                {
                    text.Append(' ').Append(_labels[i]).Append('=').Append(ms.ToString("F1", CultureInfo.InvariantCulture));
                }

                _labels[i] = null;
            }

            _count = 0;
        }

        /// <summary>
        /// Copies every recorded span into caller-owned buffers (zero allocation) and clears them.
        /// </summary>
        public static int CopyAndClear(string[] labels, double[] milliseconds)
        {
            int count = _count;
            int limit = labels != null && milliseconds != null
                ? Math.Min(count, Math.Min(labels.Length, milliseconds.Length))
                : 0;
            double perTick = 1000d / Stopwatch.Frequency;
            for (int i = 0; i < count; i++)
            {
                if (i < limit)
                {
                    labels[i] = _labels[i];
                    milliseconds[i] = _ticks[i] * perTick;
                }

                _labels[i] = null;
            }

            _count = 0;
            return limit;
        }

        private static void Add(string label, long ticks)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_labels[i] == label)
                {
                    _ticks[i] += ticks;
                    return;
                }
            }

            // A frame with more distinct spans than this is not one a reader could use anyway.
            if (_count == CAPACITY) return;
            _labels[_count] = label;
            _ticks[_count++] = ticks;
        }

        public readonly struct Scope : IDisposable
        {
            private readonly string _label;
            private readonly long _start;

            internal Scope(string label)
            {
                _label = label;
                _start = label != null ? Stopwatch.GetTimestamp() : 0L;
            }

            public void Dispose()
            {
                if (_label != null) Add(_label, Stopwatch.GetTimestamp() - _start);
            }
        }
    }
}
