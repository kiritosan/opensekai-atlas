using System;

namespace OpenSekai.Diagnostics
{
    internal sealed class FrameTail
    {
        private readonly float[] _recent = new float[4096];
        private readonly float[] _sorted = new float[4096];
        private int _first;
        private double _total;
        internal int Count { get; private set; }
        internal int Slow { get; private set; }
        internal double Low { get; private set; }
        internal double Seconds => _total / 1000;
        internal double Threshold { get; private set; }

        internal void Reset()
        {
            _first = Count = Slow = 0;
            _total = Low = 0;
        }

        internal void Add(float ms)
        {
            if (!float.IsFinite(ms) || ms <= 0) return;
            while (Count > 0 && (Count == _recent.Length || _total + ms > 10000))
            {
                _total -= _recent[_first];
                _first = (_first + 1) % _recent.Length;
                Count--;
            }
            _recent[(_first + Count++) % _recent.Length] = ms;
            _total += ms;
        }

        internal void Summarize(double threshold)
        {
            Threshold = threshold;
            Slow = 0;
            for (int i = 0; i < Count; i++)
            {
                float ms = _recent[(_first + i) % _recent.Length];
                _sorted[i] = ms;
                if (ms >= threshold) Slow++;
            }
            Array.Sort(_sorted, 0, Count);
            int worst = (Count + 99) / 100;
            double total = 0;
            for (int i = Count - worst; i < Count; i++) total += _sorted[i];
            Low = total > 0 ? 1000 * worst / total : 0;
        }
    }
}
