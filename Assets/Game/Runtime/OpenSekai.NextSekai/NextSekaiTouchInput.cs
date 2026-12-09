using System;
using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Playback;
using Sekai;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using EnhancedTouch = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace OpenSekai.NextSekai.Live
{
    /// <summary>
    /// The player's fingers as the Next SEKAI engine reads them: Sonolus screen units (y from -1 at the bottom
    /// to 1 at the top, x scaled by the aspect ratio), a stable id per finger, started on the first frame and ended
    /// on the last, and times on the engine's clock. An event's time is carried back from the frame's clock by the
    /// same rule as the original live (InputTimeMapping.FromClock: up to 250 ms, never ahead of the frame). A
    /// finger that disappears without an end (lifted during a pause) ends on the next frame where it was last seen.
    /// Allocates nothing per frame.
    /// </summary>
    internal sealed class NextSekaiTouchInput : IDisposable
    {
        private const int MAXIMUM_TOUCHES = 16;
        private const int MAXIMUM_IGNORED = 32;

        private readonly double _aspect;
        private readonly SonolusTouch[] _touches = new SonolusTouch[MAXIMUM_TOUCHES];
        private readonly int[] _fingers = new int[MAXIMUM_TOUCHES];
        private readonly double[] _startTimes = new double[MAXIMUM_TOUCHES];
        private readonly double[] _startXs = new double[MAXIMUM_TOUCHES];
        private readonly double[] _startYs = new double[MAXIMUM_TOUCHES];
        private readonly double[] _lastXs = new double[MAXIMUM_TOUCHES];
        private readonly double[] _lastYs = new double[MAXIMUM_TOUCHES];
        private readonly bool[] _seen = new bool[MAXIMUM_TOUCHES];
        private readonly bool[] _reported = new bool[MAXIMUM_TOUCHES];
        private readonly int[] _ignored = new int[MAXIMUM_IGNORED];
        private readonly bool[] _ignoredSeen = new bool[MAXIMUM_IGNORED];
        private int _tracked;
        private int _ignoredCount;
        private readonly bool _simulating;

        public IPracticeInputArea PracticeInputArea { get; set; }

        public NextSekaiTouchInput(double aspect)
        {
            _aspect = aspect;
            NativeInput.Enable();
#if UNITY_EDITOR
            // In the editor the mouse stands in for a finger.
            if (!TouchSimulation.instance)
            {
                TouchSimulation.Enable();
                _simulating = true;
            }
#endif
        }

        /// <param name="engineTime">The time this frame passes to the engine.</param>
        /// <param name="frameClock">Time.realtimeSinceStartupAsDouble read this frame, the clock input events use.</param>
        /// <param name="deltaWall">Elapsed wall-clock seconds since the last step, used for screen swipe velocity.</param>
        /// <param name="rates">Playback-rate history for variable-speed practice/courses, or null at 1x.</param>
        /// <param name="timeScale">The runtime's timeScale so chart deltas convert cleanly to engine time.</param>
        /// <param name="filterAfterClock">When true, drops samples recorded after <paramref name="frameClock"/> (practice segment end).</param>
        public ReadOnlySpan<SonolusTouch> Read(double engineTime, double frameClock, double deltaWall,
            PracticeRateHistory rates = null, double timeScale = 1.0, bool filterAfterClock = false)
        {
            for (int i = 0; i < _tracked; i++)
            {
                _seen[i] = false;
                _reported[i] = false;
            }

            for (int i = 0; i < _ignoredCount; i++) _ignoredSeen[i] = false;

            int count = 0;
            var active = NativeInput.ActiveTouches;
            for (int i = 0; i < active.Count && count < MAXIMUM_TOUCHES; i++)
            {
                EnhancedTouch touch = active[i];
                // EnhancedTouch may surface Began on a newer record when several events arrive together.
                bool began = touch.began;
                var phase = touch.phase;
                bool ended = phase == UnityEngine.InputSystem.TouchPhase.Ended || phase == UnityEngine.InputSystem.TouchPhase.Canceled;
                double rawClock = began ? touch.startTime : touch.time;
                if (filterAfterClock && rawClock > frameClock) continue;
                int slot = Find(touch.touchId);
                if (slot < 0)
                {
                    int ignoredSlot = FindIgnored(touch.touchId);
                    if (ignoredSlot >= 0)
                    {
                        if (!ended) _ignoredSeen[ignoredSlot] = true;
                        continue;
                    }

                    if (PracticeInputArea != null && PracticeInputArea.ContainsControl(touch.startScreenPosition))
                    {
                        if (!ended && _ignoredCount < MAXIMUM_IGNORED)
                        {
                            _ignoredSeen[_ignoredCount] = true;
                            _ignored[_ignoredCount++] = touch.touchId;
                        }

                        continue;
                    }
                }

                Vector2 position = began ? touch.startScreenPosition : touch.screenPosition;
                double time = EventTime(engineTime, frameClock, rawClock, rates, timeScale);
                ToScreen(position, out double x, out double y);

                bool started = slot < 0;
                if (started)
                {
                    if (_tracked == MAXIMUM_TOUCHES) continue;
                    slot = _tracked++;
                    _fingers[slot] = touch.touchId;
                    _startTimes[slot] = time;
                    ToScreen(touch.startScreenPosition, out _startXs[slot], out _startYs[slot]);
                    _lastXs[slot] = x;
                    _lastYs[slot] = y;
                }

                _seen[slot] = true;
                _reported[slot] = true;
                double dx = x - _lastXs[slot];
                double dy = y - _lastYs[slot];
                double vx = deltaWall > 0 ? dx / deltaWall : 0;
                double vy = deltaWall > 0 ? dy / deltaWall : 0;
                _touches[count++] = new SonolusTouch
                {
                    Id = Id(touch.touchId), Started = started, Ended = ended, Time = time, StartTime = _startTimes[slot],
                    X = x, Y = y, StartX = _startXs[slot], StartY = _startYs[slot], DeltaX = dx, DeltaY = dy,
                    VelocityX = vx, VelocityY = vy, Speed = Math.Sqrt(vx * vx + vy * vy), Angle = Math.Atan2(vy, vx),
                };
                _lastXs[slot] = x;
                _lastYs[slot] = y;
                if (ended) _seen[slot] = false;
            }

            // A finger that went missing without an end (lifted while the run was paused, or lost by the system)
            // ends where it was last seen, so the engine sees it let go.
            for (int i = 0; i < _tracked && count < MAXIMUM_TOUCHES; i++)
            {
                if (_reported[i]) continue;
                double x = _lastXs[i], y = _lastYs[i];
                _touches[count++] = new SonolusTouch
                {
                    Id = Id(_fingers[i]), Started = false, Ended = true, Time = engineTime, StartTime = _startTimes[i],
                    X = x, Y = y, StartX = _startXs[i], StartY = _startYs[i], DeltaX = 0, DeltaY = 0,
                    VelocityX = 0, VelocityY = 0, Speed = 0, Angle = 0,
                };
            }

            // Fingers that ended, or went missing without an end, stop being tracked.
            int kept = 0;
            for (int i = 0; i < _tracked; i++)
            {
                if (!_seen[i]) continue;
                _fingers[kept] = _fingers[i];
                _startTimes[kept] = _startTimes[i];
                _startXs[kept] = _startXs[i];
                _startYs[kept] = _startYs[i];
                _lastXs[kept] = _lastXs[i];
                _lastYs[kept] = _lastYs[i];
                kept++;
            }

            _tracked = kept;

            int keptIgnored = 0;
            for (int i = 0; i < _ignoredCount; i++)
            {
                if (_ignoredSeen[i]) _ignored[keptIgnored++] = _ignored[i];
            }

            _ignoredCount = keptIgnored;
            return new ReadOnlySpan<SonolusTouch>(_touches, 0, count);
        }

        /// <summary>A new run: fingers still down are new touches to it, and none from the last run ends in it.</summary>
        public void Reset()
        {
            _tracked = 0;
            _ignoredCount = 0;
        }

        public void Dispose()
        {
#if UNITY_EDITOR
            if (_simulating) TouchSimulation.Disable();
#endif
        }

        /// <summary>InputTimeMapping.FromClock in double precision: long charts outrun a float's millisecond.</summary>
        private static double EventTime(double engineTime, double frameClock, double eventClock,
            PracticeRateHistory rates, double timeScale)
        {
            double wallDelta = Math.Clamp(eventClock - frameClock, -InputTimeMapping.MAX_INPUT_LATENCY_SECONDS, 0.0);
            double chartDelta = rates != null ? -rates.Distance(frameClock + wallDelta, frameClock) : wallDelta;
            return engineTime + chartDelta / timeScale;
        }

        // The engine reads touch id 0 as "no touch"; Input System ids start at 1, but keep it safe.
        private static int Id(int touchId) => touchId != 0 ? touchId : int.MaxValue;

        private int Find(int touchId)
        {
            for (int i = 0; i < _tracked; i++)
            {
                if (_fingers[i] == touchId) return i;
            }

            return -1;
        }

        private int FindIgnored(int touchId)
        {
            for (int i = 0; i < _ignoredCount; i++)
            {
                if (_ignored[i] == touchId) return i;
            }

            return -1;
        }

        /// <summary>
        /// A screen pixel in Sonolus screen units, on the stage's base place: the settings may move or scale the
        /// stage on screen (<see cref="LiveStageFrame"/>), and the engine lays it out and judges it unmoved.
        /// </summary>
        private void ToScreen(Vector2 pixels, out double x, out double y)
        {
            double nx = pixels.x / Math.Max(1, Screen.width) * 2.0 - 1.0;
            double ny = pixels.y / Math.Max(1, Screen.height) * 2.0 - 1.0;
            LiveStageFrame frame = LiveStageFrame.Current;
            if (!frame.IsIdentity)
            {
                Vector2 shift = frame.NdcShift;
                nx = (nx - shift.x) / frame.Scale;
                ny = (ny - shift.y) / frame.Scale;
            }

            x = nx * _aspect;
            y = ny;
        }
    }
}
