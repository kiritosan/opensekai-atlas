using System;
using System.Collections.Generic;

namespace OpenSekai.NextSekai
{
    /// <summary>What the game plays an engine's sound effects with.</summary>
    public interface ISonolusSoundOutput
    {
        /// <summary>
        /// Plays a clip once or looped. <paramref name="at"/> is the engine time it is due at, NaN for as soon as
        /// possible. Returns the playback, 0 when nothing plays.
        /// </summary>
        uint Play(int clipId, bool loop, double at);

        void Stop(uint playback);
    }

    /// <summary>
    /// An engine's sound effects as Sonolus plays them: a clip played within its minimum distance of the last time
    /// the same clip played is dropped, scheduled clips and looped clips' scheduled stops wait for their time, and a
    /// looped clip's handle stands for its playback. A pause stops the looped clips' playbacks and keeps them open,
    /// and the scheduled clips wait, so resuming takes up where the pause left off. The engine schedules autoplay's
    /// effects while it prepares the level; after that, a frame allocates nothing unless more loops are open at once
    /// than ever before.
    /// </summary>
    public sealed class SonolusSoundEffects
    {
        private const byte EVENT_PLAY = 0;
        private const byte EVENT_START_LOOP = 1;
        private const byte EVENT_STOP_LOOP = 2;
        private const int INITIAL_EVENTS = 256;

        private readonly ISonolusSoundOutput _output;
        private readonly bool[] _available;
        private readonly double[] _lastPlayed;
        private readonly Dictionary<int, Loop> _loops = new Dictionary<int, Loop>(64);
        private readonly List<int> _stopping = new List<int>(64);
        private bool _paused;

        // The scheduled events, in the order the engine gave them until they are sorted by time (ties keep it).
        private Event[] _events = new Event[INITIAL_EVENTS];
        private int _count;
        private int _next;
        private bool _sorted = true;
        private int _nextHandle = 1;
        private double _now = double.NegativeInfinity;
        private double _engineRate = 1.0;
        private double _endExclusive = double.PositiveInfinity;

        private struct Loop
        {
            internal int Clip;

            // 0 while paused, or when the output played nothing.
            internal uint Playback;
        }

        private struct Event
        {
            internal double Time;
            internal int Order;
            internal byte Kind;
            internal int Clip;
            internal int Handle;
            internal double MinDistance;
        }

        /// <param name="available">For each of the engine's clips, whether the game has a sound for it.</param>
        public SonolusSoundEffects(IReadOnlyList<bool> available, ISonolusSoundOutput output)
        {
            _output = output ?? throw new ArgumentNullException(nameof(output));
            _available = new bool[available.Count];
            for (int i = 0; i < _available.Length; i++) _available[i] = available[i];
            _lastPlayed = new double[_available.Length];
            for (int i = 0; i < _lastPlayed.Length; i++) _lastPlayed[i] = double.NegativeInfinity;
        }

        /// <summary>Scheduled events not played yet.</summary>
        public int Pending => _count - _next;

        /// <summary>Looped clips open: playing, or held by a pause.</summary>
        public int OpenLoops => _loops.Count;

        public bool IsPaused => _paused;

        /// <summary>Engine seconds per wall-clock second (playbackRate / timeScale), used to keep minDistance in wall-clock seconds.</summary>
        public double EngineRate
        {
            get => _engineRate;
            set
            {
                if (value > 0.0 && !double.IsInfinity(value) && !double.IsNaN(value)) _engineRate = value;
            }
        }

        public bool Has(int clipId) => clipId >= 0 && clipId < _available.Length && _available[clipId];

        /// <summary>The engine time of the frame about to run: clips played now are played at it.</summary>
        public void BeginFrame(double now) => _now = now;

        public void Play(int clipId, double time, double minDistance)
        {
            if (!Has(clipId)) return;
            if (double.IsNaN(time)) PlayAt(clipId, double.NaN, _now, minDistance);
            else Schedule(time, EVENT_PLAY, clipId, 0, minDistance);
        }

        public int PlayLooped(int clipId, double time)
        {
            int handle = _nextHandle++;
            if (!Has(clipId)) return handle;
            if (double.IsNaN(time)) StartLoop(handle, clipId, double.NaN);
            else Schedule(time, EVENT_START_LOOP, clipId, handle, 0);
            return handle;
        }

        public void StopLooped(int handle, double time)
        {
            if (double.IsNaN(time)) StopLoop(handle);
            else Schedule(time, EVENT_STOP_LOOP, 0, handle, 0);
        }

        /// <summary>Plays the scheduled events due by <paramref name="now"/>, the engine time of the frame that ran.</summary>
        public void Update(double now)
        {
            _now = now;
            if (!_sorted) Sort();
            double limit = Math.Min(now, _endExclusive);
            while (_next < _count && _events[_next].Time <= limit)
            {
                if (_events[_next].Time >= _endExclusive) break;
                Event e = _events[_next++];
                double at = e.Time;
                switch (e.Kind)
                {
                    case EVENT_PLAY:
                        PlayAt(e.Clip, at, at, e.MinDistance);
                        break;
                    case EVENT_START_LOOP:
                        StartLoop(e.Handle, e.Clip, at);
                        break;
                    default:
                        StopLoop(e.Handle);
                        break;
                }
            }
        }

        /// <summary>Drops scheduled events earlier than <paramref name="time"/> without playing them (for an intro skip).</summary>
        public void SkipScheduledBefore(double time)
        {
            if (!_sorted) Sort();
            while (_next < _count && _events[_next].Time < time) _next++;
        }

        /// <summary>
        /// Stops any open loops and repositions the scheduled playback cursor to <paramref name="startTime"/>
        /// without discarding the level's scheduled events (for practice seeking).
        /// </summary>
        public void SeekScheduled(double startTime, double endExclusiveTime = double.PositiveInfinity)
        {
            bool wasPaused = _paused;
            StopAll();
            _paused = wasPaused;
            _endExclusive = endExclusiveTime;
            _now = startTime;
            for (int i = 0; i < _lastPlayed.Length; i++) _lastPlayed[i] = double.NegativeInfinity;
            // Seeking can revisit consumed events, including runs where only the unplayed suffix was sorted.
            _next = 0;
            Sort();
            while (_next < _count && _events[_next].Time < startTime) _next++;
        }

        /// <summary>Stops every looped clip and drops what is still scheduled: the run is over.</summary>
        public void StopAll()
        {
            _next = _count;
            _paused = false;
            CollectLoops();
            for (int i = 0; i < _stopping.Count; i++) StopLoop(_stopping[i]);
        }

        /// <summary>
        /// Starts over for a new run from an earlier time: stops everything, drops the schedule and forgets when each
        /// clip last played.
        /// </summary>
        public void Reset()
        {
            StopAll();
            _count = 0;
            _next = 0;
            _sorted = true;
            _now = double.NegativeInfinity;
            _endExclusive = double.PositiveInfinity;
            for (int i = 0; i < _lastPlayed.Length; i++) _lastPlayed[i] = double.NegativeInfinity;
        }

        /// <summary>The run is paused: the looped clips go quiet but stay open; the schedule waits.</summary>
        public void Pause()
        {
            if (_paused) return;
            _paused = true;
            CollectLoops();
            for (int i = 0; i < _stopping.Count; i++)
            {
                int handle = _stopping[i];
                Loop loop = _loops[handle];
                if (loop.Playback != 0) _output.Stop(loop.Playback);
                _loops[handle] = new Loop { Clip = loop.Clip, Playback = 0 };
            }
        }

        /// <summary>The run goes on: the looped clips still open play again.</summary>
        public void Resume()
        {
            if (!_paused) return;
            _paused = false;
            CollectLoops();
            for (int i = 0; i < _stopping.Count; i++)
            {
                int handle = _stopping[i];
                int clip = _loops[handle].Clip;
                _loops[handle] = new Loop { Clip = clip, Playback = _output.Play(clip, true, double.NaN) };
            }
        }

        private void CollectLoops()
        {
            _stopping.Clear();
            foreach (int handle in _loops.Keys) _stopping.Add(handle);
        }

        private void PlayAt(int clipId, double at, double time, double minDistance)
        {
            if (time - _lastPlayed[clipId] < minDistance * _engineRate) return;
            _lastPlayed[clipId] = time;
            _output.Play(clipId, false, at);
        }

        private void StartLoop(int handle, int clipId, double at)
        {
            uint playback = _paused ? 0 : _output.Play(clipId, true, at);
            if (playback != 0 || _paused) _loops[handle] = new Loop { Clip = clipId, Playback = playback };
        }

        private void StopLoop(int handle)
        {
            if (_loops.TryGetValue(handle, out Loop loop))
            {
                _loops.Remove(handle);
                if (loop.Playback != 0) _output.Stop(loop.Playback);
            }
        }

        private void Schedule(double time, byte kind, int clipId, int handle, double minDistance)
        {
            if (_next > 0 && _next == _count)
            {
                // Everything scheduled so far has played: start the queue over.
                _count = 0;
                _next = 0;
            }

            if (_count == _events.Length) Array.Resize(ref _events, _count * 2);
            if (_count > _next && time < _events[_count - 1].Time) _sorted = false;
            _events[_count] = new Event
            {
                Time = time, Order = _count, Kind = kind, Clip = clipId, Handle = handle, MinDistance = minDistance,
            };
            _count++;
        }

        private void Sort()
        {
            Array.Sort(_events, _next, _count - _next, EventOrder.INSTANCE);
            _sorted = true;
        }

        /// <summary>By time, then by the order they were scheduled in.</summary>
        private sealed class EventOrder : IComparer<Event>
        {
            internal static readonly EventOrder INSTANCE = new EventOrder();

            public int Compare(Event a, Event b)
            {
                int byTime = a.Time.CompareTo(b.Time);
                return byTime != 0 ? byTime : a.Order.CompareTo(b.Order);
            }
        }
    }
}
