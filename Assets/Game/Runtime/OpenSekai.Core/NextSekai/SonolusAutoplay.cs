using System;
using System.Collections.Generic;

namespace OpenSekai.NextSekai
{
    /// <summary>
    /// Autoplay for the Next SEKAI play mode, which has none of its own (upstream autoplay is the separate watch
    /// mode). After <see cref="SonolusPlayRuntime.Prepare"/> every scored note has its judgment time and hitbox in
    /// memory; this plans touches that land on those hitboxes at those times and feeds them through the same path
    /// as the player's fingers, so the engine judges them itself.
    /// </summary>
    /// <remarks>
    /// A slide is one finger from its first scored note to its last, visiting each scored note of the slide (its
    /// ticks, hidden ticks and attached notes) at its time. A note that needs a finger to come down (a tap, a flick
    /// that is not a trace or tail) gets a touch that starts on it, unless it begins a slide. Any other note off a
    /// slide (a trace, a release), and a slide that does not begin with a press, gets a finger that is already down:
    /// it comes down off the stage and jumps onto the note at its time, since a touch that starts on such a note
    /// would also start inside a nearby tap, which takes it as an early hit. For the same reason a finger that is
    /// done moves off the stage before it lifts, unless it lifts on a release; the engine gives a note any touch
    /// over its lanes, however far above or below, so off the stage means along the lane axis, clear of every note
    /// near that time. A flick, on a slide or not, is swiped along the direction it asks for: the hitbox's on-screen
    /// up (which carries the camera and stage rotation at the note's time), tilted 45° for a left or right flick and
    /// reversed for a down one; the engine allows 90° either way. Touch times are the notes' own times, so every hit
    /// is exact. Plans once; a frame allocates nothing.
    /// </remarks>
    public sealed class SonolusAutoplay
    {
        /// <summary>
        /// Entity data index of a note's judgment time in the pinned engine (BaseNote.target_time).
        /// <see cref="SonolusPlayRuntime.Prepare"/> refuses an engine whose notes do not keep it here.
        /// </summary>
        public const int NOTE_TARGET_TIME = 26;

        /// <summary>
        /// Entity shared-memory index of a note's hitbox quad (bl, tl, tr, br) in the pinned engine.
        /// <see cref="SonolusPlayRuntime.Prepare"/> refuses an engine whose notes do not keep it here.
        /// </summary>
        public const int NOTE_HITBOX_BOUNDS = 19;

        private const double FLICK_SPEED = 1000.0;
        private const double FLICK_STEP = 1e-4;
        private const int MAXIMUM_TOUCHES = 32;
        private const double FLICK_TILT = Math.PI / 4;
        private const double APPROACH_SECONDS = 0.05;

        // A note answers a touch that starts, stays or lifts in its band up to this long either side of its time.
        private const double NOTE_REACH_SECONDS = 0.25;

        // How far outside a hitbox's side edges a touch still counts as over its lanes, in screen heights.
        private const double BAND_MARGIN = 0.25;
        private const string MIRROR_OPTION = "#MIRROR";

        // How far along its stage's lane axis a finger goes off the stage, in screen heights; the last is a
        // fallback when every one of them is in a nearby note's band.
        private static readonly double[] _offStageOffsets = { 3, -3, 6, -6, 12, -12, 50 };

        private static readonly Waypoint _noPark = new Waypoint { X = double.NaN, Y = double.NaN, Angle = double.NaN };

        private readonly Contact[] _contacts;
        private readonly double[] _times;
        private readonly double[] _xs;
        private readonly double[] _ys;
        private readonly double[] _angles;

        private readonly int[] _active;
        private int _activeCount;
        private int _next;
        private int _nextId = 1;
        private double _endExclusive = double.PositiveInfinity;
        private readonly SonolusTouch[] _touches = new SonolusTouch[MAXIMUM_TOUCHES];

        private struct Contact
        {
            public int First;
            public int Count;
            public bool IsSwipe;
            public bool ReleaseAtEnd;

            // Comes down off the stage and stays there until its first note is due, then jumps onto it.
            public bool JumpsIn;

            // Where a finger that does not lift on a release moves to before lifting, or NaN to lift in place.
            public double ParkX;
            public double ParkY;

            // Playing state.
            public int Id;
            public int Cursor;
            public bool Ending;
            public double X;
            public double Y;
        }

        private struct Waypoint
        {
            public double Time;
            public double X;
            public double Y;

            /// <summary>The swipe angle a flick asks for at this point, or NaN.</summary>
            public double Angle;
        }

        private sealed class Plan
        {
            public readonly List<Contact> Contacts = new List<Contact>();
            public readonly List<Waypoint> Waypoints = new List<Waypoint>();

            public void Add(IReadOnlyList<Waypoint> path, bool releaseAtEnd, Waypoint park, bool jumpsIn = false)
            {
                Contacts.Add(new Contact
                {
                    First = Waypoints.Count, Count = path.Count, IsSwipe = !double.IsNaN(path[0].Angle),
                    ReleaseAtEnd = releaseAtEnd, JumpsIn = jumpsIn, ParkX = park.X, ParkY = park.Y,
                });
                Waypoints.AddRange(path);
            }
        }

        [Flags]
        private enum Input
        {
            None = 0,
            Press = 1,
            Release = 2,
            Flick = 4,
            Follow = 8,
        }

        /// <param name="runtime">A runtime after Prepare and before its first step.</param>
        public SonolusAutoplay(SonolusPlayRuntime runtime)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            var plan = BuildPlan(runtime);
            // By start time; at the same time plain touches before flick swipes, since the engine reads only its
            // first INPUT_SLOTS touches.
            var order = new int[plan.Contacts.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                var first = plan.Contacts[a];
                var second = plan.Contacts[b];
                int byTime = plan.Waypoints[first.First].Time.CompareTo(plan.Waypoints[second.First].Time);
                if (byTime != 0) return byTime;
                int bySwipe = first.IsSwipe.CompareTo(second.IsSwipe);
                return bySwipe != 0 ? bySwipe : a.CompareTo(b);
            });

            _contacts = new Contact[order.Length];
            for (int i = 0; i < order.Length; i++) _contacts[i] = plan.Contacts[order[i]];
            _times = new double[plan.Waypoints.Count];
            _xs = new double[plan.Waypoints.Count];
            _ys = new double[plan.Waypoints.Count];
            _angles = new double[plan.Waypoints.Count];
            for (int i = 0; i < plan.Waypoints.Count; i++)
            {
                _times[i] = plan.Waypoints[i].Time;
                _xs[i] = plan.Waypoints[i].X;
                _ys[i] = plan.Waypoints[i].Y;
                _angles[i] = plan.Waypoints[i].Angle;
            }

            _active = new int[_contacts.Length];
        }

        /// <summary>Touches planned, slide fingers included.</summary>
        public int ContactCount => _contacts.Length;

        /// <summary>
        /// Repositions autoplay to <paramref name="engineTime"/> (in engine seconds), stopping at
        /// <paramref name="endExclusiveEngineTime"/>. Contacts that span the seek point resume as already held.
        /// </summary>
        public void Seek(double engineTime, double endExclusiveEngineTime = double.PositiveInfinity)
        {
            _activeCount = 0;
            _next = 0;
            _nextId = 1;
            _endExclusive = endExclusiveEngineTime;
            for (int c = 0; c < _contacts.Length; c++)
            {
                ref Contact contact = ref _contacts[c];
                int first = contact.First;
                if (_times[first] >= endExclusiveEngineTime) break;
                if (_times[first] >= engineTime) break;

                _next = c + 1;
                int last = first + contact.Count - 1;
                if (_times[last] < engineTime) continue;

                int k = first + 1;
                while (k <= last && _times[k] < engineTime) k++;
                double x = _xs[first];
                double y = _ys[first];
                if (k <= last && (!contact.JumpsIn || k > first + 1))
                {
                    double span = _times[k] - _times[k - 1];
                    double f = span > 0 ? (engineTime - _times[k - 1]) / span : 1.0;
                    x = _xs[k - 1] + (_xs[k] - _xs[k - 1]) * f;
                    y = _ys[k - 1] + (_ys[k] - _ys[k - 1]) * f;
                }

                contact.Id = _nextId++;
                contact.Cursor = k;
                contact.Ending = k <= last && _times[k] >= endExclusiveEngineTime;
                contact.X = x;
                contact.Y = y;
                _active[_activeCount++] = c;
            }
        }

        /// <summary>
        /// This frame's touches. Call once per step with the time passed to Step; time must not go back. The
        /// returned span is valid until the next call.
        /// </summary>
        public ReadOnlySpan<SonolusTouch> Touches(double time, double deltaTime)
        {
            int count = 0;
            int kept = 0;
            for (int i = 0; i < _activeCount; i++)
            {
                int c = _active[i];
                // Past the slot limit a finger skips a frame rather than lifting.
                if (count >= MAXIMUM_TOUCHES || Continue(ref _contacts[c], time, deltaTime, ref _touches[count++]))
                {
                    _active[kept++] = c;
                }
            }

            _activeCount = kept;
            while (_next < _contacts.Length && _times[_contacts[_next].First] <= time && _times[_contacts[_next].First] < _endExclusive)
            {
                int c = _next++;
                if (count >= MAXIMUM_TOUCHES) continue;
                if (Start(ref _contacts[c], ref _touches[count])) _active[_activeCount++] = c;
                count++;
            }

            return new ReadOnlySpan<SonolusTouch>(_touches, 0, count);
        }

        /// <summary>The touch's first frame; false when it also ends in this frame.</summary>
        private bool Start(ref Contact contact, ref SonolusTouch touch)
        {
            int w = contact.First;
            contact.Id = _nextId++;
            contact.Cursor = w + 1;
            contact.Ending = false;
            contact.X = _xs[w];
            contact.Y = _ys[w];
            touch = new SonolusTouch
            {
                Id = contact.Id, Started = true, Time = _times[w], StartTime = _times[w],
                X = _xs[w], Y = _ys[w], StartX = _xs[w], StartY = _ys[w],
            };
            if (!double.IsNaN(_angles[w])) Swipe(ref touch, _angles[w]);
            return !Finish(ref contact, ref touch, _times[w]);
        }

        /// <summary>A later frame; false when the touch ends in this frame.</summary>
        private bool Continue(ref Contact contact, double time, double deltaTime, ref SonolusTouch touch)
        {
            int start = contact.First;
            double x = contact.X;
            double y = contact.Y;
            double touchTime = time;
            double angle = double.NaN;
            bool teleport = false;
            if (contact.Ending)
            {
                // Lifting off the stage, so no nearby release takes this finger's lift as its own.
                if (!double.IsNaN(contact.ParkX))
                {
                    x = contact.ParkX;
                    y = contact.ParkY;
                    teleport = true;
                }
            }
            else
            {
                int k = contact.Cursor;
                if (_times[k] >= _endExclusive)
                {
                    contact.Ending = true;
                    if (!double.IsNaN(contact.ParkX))
                    {
                        x = contact.ParkX;
                        y = contact.ParkY;
                        teleport = true;
                    }
                }
                else if (_times[k] <= time)
                {
                    // One waypoint a frame: a tick is judged by a touch inside it on any frame at or after its time.
                    x = _xs[k];
                    y = _ys[k];
                    angle = _angles[k];
                    contact.Cursor = k + 1;
                    teleport = contact.JumpsIn && k == start + 1;
                }
                else if (!contact.JumpsIn || k > start + 1)
                {
                    double span = _times[k] - _times[k - 1];
                    double f = span > 0 ? (time - _times[k - 1]) / span : 1.0;
                    x = _xs[k - 1] + (_xs[k] - _xs[k - 1]) * f;
                    y = _ys[k - 1] + (_ys[k] - _ys[k - 1]) * f;
                }
            }

            double dx = x - contact.X;
            double dy = y - contact.Y;
            touch = new SonolusTouch
            {
                Id = contact.Id, Ended = contact.Ending, Time = touchTime, StartTime = _times[start],
                X = x, Y = y, StartX = _xs[start], StartY = _ys[start], DeltaX = dx, DeltaY = dy,
            };
            if (deltaTime > 0 && !teleport)
            {
                touch.VelocityX = dx / deltaTime;
                touch.VelocityY = dy / deltaTime;
                touch.Speed = Math.Sqrt(touch.VelocityX * touch.VelocityX + touch.VelocityY * touch.VelocityY);
                touch.Angle = Math.Atan2(dy, dx);
            }

            // A flick on the way: the finger swipes as it reaches the note, whichever way it was moving.
            if (!double.IsNaN(angle)) Swipe(ref touch, angle);
            contact.X = x;
            contact.Y = y;
            if (contact.Ending) return false;
            return !Finish(ref contact, ref touch, touchTime);
        }

        private static void Swipe(ref SonolusTouch touch, double angle)
        {
            double dx = Math.Cos(angle);
            double dy = Math.Sin(angle);
            touch.DeltaX = dx * FLICK_STEP;
            touch.DeltaY = dy * FLICK_STEP;
            touch.VelocityX = dx * FLICK_SPEED;
            touch.VelocityY = dy * FLICK_SPEED;
            touch.Speed = FLICK_SPEED;
            touch.Angle = angle;
        }

        /// <summary>
        /// After the last waypoint: a release lifts in the same frame at the release note's time, anything else
        /// lifts in the next frame, so the note sees a finger on it at or after its time. True when it lifted now.
        /// </summary>
        private bool Finish(ref Contact contact, ref SonolusTouch touch, double time)
        {
            int last = contact.First + contact.Count - 1;
            if (contact.Cursor <= last && _times[contact.Cursor] < _endExclusive) return false;
            if (contact.ReleaseAtEnd && contact.Cursor > last)
            {
                touch.Ended = true;
                touch.Time = Math.Max(_times[last], touch.StartTime);
                return true;
            }

            contact.Ending = true;
            return false;
        }

        // Planning --------------------------------------------------------------------------------------------------

        private static Plan BuildPlan(SonolusPlayRuntime runtime)
        {
            var engine = runtime.Engine;
            int count = runtime.LevelEntityCount;
            bool mirror = IsMirrored(runtime);
            var input = new Input[count];
            var next = new int[count];
            var attachHead = new int[count];
            var isNext = new bool[count];
            for (int e = 0; e < count; e++)
            {
                var archetype = engine.Archetypes[runtime.ArchetypeOf(e)];
                next[e] = Reference(runtime, e, archetype, "next", count);
                attachHead[e] = Reference(runtime, e, archetype, "attachHead", count);
                if (next[e] >= 0) isNext[next[e]] = true;
                if (archetype.HasInput) input[e] = InputOf(archetype.Name);
            }

            var attached = new List<int>[count];
            for (int e = 0; e < count; e++)
            {
                if (input[e] == Input.None || attachHead[e] < 0) continue;
                (attached[attachHead[e]] ??= new List<int>()).Add(e);
            }

            var scored = new List<int>();
            for (int e = 0; e < count; e++)
            {
                if (engine.Archetypes[runtime.ArchetypeOf(e)].HasInput) scored.Add(e);
            }

            scored.Sort((a, b) => TargetTime(runtime, a).CompareTo(TargetTime(runtime, b)));
            var plan = new Plan();
            var covered = new bool[count];
            var path = new List<Waypoint>();
            var members = new List<int>();
            var visited = new bool[count];
            for (int root = 0; root < count; root++)
            {
                if (next[root] < 0 || isNext[root]) continue;
                members.Clear();
                for (int e = root; e >= 0 && !visited[e]; e = next[e])
                {
                    visited[e] = true;
                    if (input[e] != Input.None) members.Add(e);
                    if (attached[e] != null) members.AddRange(attached[e]);
                }

                if (members.Count < 2) continue;
                members.Sort((a, b) => TargetTime(runtime, a).CompareTo(TargetTime(runtime, b)));
                path.Clear();
                // A slide that does not begin with a press (a hidden tick, a trace) gets a finger that is already
                // down: one that came down on it would also come down in a nearby tap.
                bool jumpsIn = (input[members[0]] & Input.Press) == 0;
                if (jumpsIn)
                {
                    var first = CenterOf(runtime, members[0]);
                    first.Time -= APPROACH_SECONDS;
                    path.Add(OffStage(runtime, members[0], scored, first));
                }

                for (int i = 0; i < members.Count; i++)
                {
                    int e = members[i];
                    path.Add(WaypointOf(runtime, e, engine, input[e], mirror));
                    var kind = input[e];
                    covered[e] = i == 0
                        ? (kind & Input.Release) == 0
                        : (kind & Input.Press) == 0 && ((kind & Input.Release) == 0 || i == members.Count - 1);
                }

                int end = members[members.Count - 1];
                bool releaseAtEnd = (input[end] & Input.Release) != 0;
                var park = releaseAtEnd ? _noPark : OffStage(runtime, end, scored, path[path.Count - 1]);
                plan.Add(path, releaseAtEnd, park, jumpsIn);
            }

            var single = new Waypoint[1];
            var approach = new Waypoint[2];
            for (int e = 0; e < count; e++)
            {
                var kind = input[e];
                if (kind == Input.None || covered[e]) continue;
                var point = WaypointOf(runtime, e, engine, kind, mirror);
                if ((kind & Input.Press) != 0)
                {
                    single[0] = point;
                    plan.Add(single, false, OffStage(runtime, e, scored, point));
                    continue;
                }

                // From off the stage, arriving on the note at its time.
                bool release = (kind & Input.Release) != 0;
                var start = point;
                start.Time -= APPROACH_SECONDS;
                approach[0] = OffStage(runtime, e, scored, start);
                approach[1] = point;
                plan.Add(approach, release, release ? _noPark : OffStage(runtime, e, scored, point), jumpsIn: true);
            }

            return plan;
        }

        /// <summary>What a note asks of a finger, from its archetype name; damage notes ask for none.</summary>
        private static Input InputOf(string name)
        {
            if (name.Contains("Damage")) return Input.None;
            if (name.Contains("Release")) return Input.Release;
            bool flick = name.Contains("Flick");
            bool follow = name.Contains("Trace") || name.Contains("Tick") || flick && name.Contains("Tail");
            var kind = follow ? Input.Follow : Input.Press;
            return flick ? kind | Input.Flick : kind;
        }

        private static int Reference(SonolusPlayRuntime runtime, int entity, SonolusArchetype archetype, string name, int count)
        {
            int index = archetype.ImportIndex(name);
            if (index < 0) return -1;
            double value = runtime.EntityData(entity, index);
            return value > 0 && value < count ? (int)value : -1;
        }

        private static double TargetTime(SonolusPlayRuntime runtime, int entity) => runtime.EntityData(entity, NOTE_TARGET_TIME);

        /// <summary>
        /// A point off the stage, along the note's lane axis from the given point, in the band of no note near the
        /// given time: the engine gives a touch to a note whose lanes it is over, however far above or below.
        /// </summary>
        private static Waypoint OffStage(SonolusPlayRuntime runtime, int entity, List<int> notes, Waypoint from)
        {
            double time = from.Time;
            double axisX = Corner(runtime, entity, 3, 0) - Corner(runtime, entity, 0, 0);
            double axisY = Corner(runtime, entity, 3, 1) - Corner(runtime, entity, 0, 1);
            double length = Math.Sqrt(axisX * axisX + axisY * axisY);
            if (length > 1e-9)
            {
                axisX /= length;
                axisY /= length;
            }
            else
            {
                axisX = 1;
                axisY = 0;
            }

            int first = LowerBound(runtime, notes, time - NOTE_REACH_SECONDS);
            double x = from.X;
            double y = from.Y;
            foreach (double offset in _offStageOffsets)
            {
                x = from.X + axisX * offset;
                y = from.Y + axisY * offset;
                bool taken = false;
                for (int i = first; i < notes.Count && TargetTime(runtime, notes[i]) <= time + NOTE_REACH_SECONDS; i++)
                {
                    if (InBand(runtime, notes[i], x, y))
                    {
                        taken = true;
                        break;
                    }
                }

                if (!taken) break;
            }

            return new Waypoint { Time = time, X = x, Y = y, Angle = double.NaN };
        }

        private static double Corner(SonolusPlayRuntime runtime, int entity, int corner, int axis) =>
            runtime.EntitySharedMemory(entity, NOTE_HITBOX_BOUNDS + corner * 2 + axis);

        private static int LowerBound(SonolusPlayRuntime runtime, List<int> sorted, double time)
        {
            int low = 0;
            int high = sorted.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (TargetTime(runtime, sorted[middle]) < time) low = middle + 1;
                else high = middle;
            }

            return low;
        }

        /// <summary>
        /// Whether the point is between the lines through the hitbox's left edge (bl–tl) and right edge (br–tr),
        /// with some margin: the hitbox stretched without end along its stage's up.
        /// </summary>
        private static bool InBand(SonolusPlayRuntime runtime, int entity, double x, double y)
        {
            double left = Side(runtime, entity, 0, 1, x, y);
            double right = Side(runtime, entity, 3, 2, x, y);
            return left > -BAND_MARGIN && right < BAND_MARGIN || left < BAND_MARGIN && right > -BAND_MARGIN;
        }

        /// <summary>Signed distance of the point from the line through two hitbox corners.</summary>
        private static double Side(SonolusPlayRuntime runtime, int entity, int from, int to, double x, double y)
        {
            double ax = Corner(runtime, entity, from, 0);
            double ay = Corner(runtime, entity, from, 1);
            double dx = Corner(runtime, entity, to, 0) - ax;
            double dy = Corner(runtime, entity, to, 1) - ay;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1e-9) return 0;
            return (dx * (y - ay) - dy * (x - ax)) / length;
        }

        private static bool IsMirrored(SonolusPlayRuntime runtime)
        {
            var names = runtime.Engine.OptionNames;
            for (int i = 0; i < names.Count; i++)
            {
                if (names[i] == MIRROR_OPTION) return runtime.ReadGlobal(SonolusPlayRuntime.LEVEL_OPTION, i) != 0;
            }

            return false;
        }

        /// <summary>
        /// The swipe angle a flick asks for; a hitbox with no height counts as upright. Level direction values:
        /// 0 up, 1 up-left, 2 up-right, 3 down, 4 down-left, 5 down-right; the mirror option swaps left and right.
        /// </summary>
        private static double FlickAngle(SonolusPlayRuntime runtime, int entity, SonolusArchetype archetype, bool mirror)
        {
            double Corner(int corner, int axis) => runtime.EntitySharedMemory(entity, NOTE_HITBOX_BOUNDS + corner * 2 + axis);

            // Corners bl, tl, tr, br: up is from the bottom edge's middle to the top edge's.
            double upX = (Corner(1, 0) + Corner(2, 0) - Corner(0, 0) - Corner(3, 0)) / 2;
            double upY = (Corner(1, 1) + Corner(2, 1) - Corner(0, 1) - Corner(3, 1)) / 2;
            if (!(upX * upX + upY * upY > 1e-12))
            {
                upX = 0;
                upY = 1;
            }

            int index = archetype.ImportIndex("direction");
            int direction = index >= 0 ? (int)runtime.EntityData(entity, index) : 0;
            double angle = Math.Atan2(upY, upX);
            if (direction >= 3) angle += Math.PI;
            int side = direction % 3;
            if (mirror && side != 0) side = 3 - side;
            bool down = direction >= 3;
            // Left turns counterclockwise from up; seen from a down flick, left is still the screen's left.
            if (side == 1) angle += down ? -FLICK_TILT : FLICK_TILT;
            if (side == 2) angle += down ? FLICK_TILT : -FLICK_TILT;
            return angle;
        }

        private static Waypoint WaypointOf(SonolusPlayRuntime runtime, int entity, SonolusEngine engine, Input kind, bool mirror)
        {
            var point = CenterOf(runtime, entity);
            point.Angle = (kind & Input.Flick) != 0
                ? FlickAngle(runtime, entity, engine.Archetypes[runtime.ArchetypeOf(entity)], mirror)
                : double.NaN;
            return point;
        }

        private static Waypoint CenterOf(SonolusPlayRuntime runtime, int entity)
        {
            double x = 0;
            double y = 0;
            for (int corner = 0; corner < 4; corner++)
            {
                x += runtime.EntitySharedMemory(entity, NOTE_HITBOX_BOUNDS + corner * 2);
                y += runtime.EntitySharedMemory(entity, NOTE_HITBOX_BOUNDS + corner * 2 + 1);
            }

            return new Waypoint { Time = TargetTime(runtime, entity), X = x / 4, Y = y / 4 };
        }
    }
}
