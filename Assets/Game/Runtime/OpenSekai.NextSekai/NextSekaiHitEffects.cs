using System;
using System.Collections.Generic;
using Sekai;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.NextSekai.Live
{
    /// <summary>
    /// Plays the dynamic stage's hit effects with the live's own (TapEffectView, LongTapEffectView), the same prefabs,
    /// resource-pack skins and effect set as the original live, instead of drawing the engine's particle effects. The
    /// engine says where: a frame's spawns are read per note at the end of the frame, its lying hit (Circular) or its
    /// square (Tick) giving the lane, the note's data its width, direction, colour and kind, and its judgement the
    /// result. Each effect is carried to where the stage put the hit by a map of the screen
    /// (<see cref="SonolusHitGeometry.Map"/>, the identity on the default stage), so it follows a stage the level
    /// moves, turns, scales or tilts.
    /// </summary>
    /// <remarks>
    /// The engine's lane lights, slot lights, standing sparks, flick streaks and trails are not drawn: the live's own
    /// effects for the note already include them. A hold's looped glow is the live's hold effect, placed from the
    /// engine's standing hold quad (HoldLinear) every frame it moves; its width is the head note's. Allocates only
    /// when a frame has more spawns or holds than any before it.
    /// </remarks>
    internal sealed class NextSekaiHitEffects
    {
        // Native lanes are numbered from the stage's left edge, 0 to 11; the engine's from its middle, -6 to 6 at the
        // edges, so a lane's centre is 5.5 more natively.
        private const double NATIVE_LANE_OFFSET = 5.5;
        private const int LAST_NATIVE_LANE = 11;
        private const float DEFAULT_HALF_WIDTH = 1.5f;
        // A note's lane read back from its quad is off by about 1e-5, enough to light one lane too many at a whole
        // lane's edge: it is taken to the nearest thousandth of a lane, far finer than anything drawn.
        private const double LANE_STEPS = 1000.0;
        private const int QUAD = 8;

        private enum Role : byte
        {
            Ignored,
            Hit,
            Standing,
            NoteLane,
            Trace,
            Tick,
            EmptyLane,
            HoldLoop,
            HoldGlow,
        }

        private sealed class Hold
        {
            internal int Handle;
            internal bool Critical;
            internal int Style;
            internal bool Sized;
            internal float HalfWidth = DEFAULT_HALF_WIDTH;
            internal readonly double[] Quad = new double[QUAD];
            internal LongTapEffectView.EffectPair Pair;
        }

        private readonly TapEffectView _tap;
        private readonly LongTapEffectView _hold;
        private readonly Camera _camera;
        private readonly bool _mirror;
        private readonly double _aspect;
        private readonly double _scale;

        private readonly Role[] _roles;
        private readonly bool[] _drawn;
        private readonly bool[] _criticalEffects;
        private readonly byte[] _effectStyles;
        private readonly NoteCategory[] _effectCategories;

        private readonly NoteCategory[] _categories;
        private readonly bool[] _known;
        private readonly bool[] _skipped;
        private readonly bool[] _criticalArchetypes;
        private readonly bool[] _heads;
        private readonly int[] _sizeIndices;
        private readonly int[] _directionIndices;
        private readonly int[] _styleIndices;

        private SonolusPlayRuntime _runtime;
        private int _nextHandle = 1;
        private int _nextEmptyLaneSlot;
        private int[] _pendingEntities = new int[64];
        private int[] _pendingEffects = new int[64];
        private double[] _pendingQuads = new double[64 * QUAD];
        private int _pendingCount;
        private readonly List<Hold> _holds = new List<Hold>();
        private readonly Stack<Hold> _freeHolds = new Stack<Hold>();

        /// <param name="aspectRatio">The screen's width over height, as the engine lays its stage out for.</param>
        /// <param name="mirror">The run is mirrored: the engine turns flicks the other way, and so do the effects.</param>
        /// <param name="effectCamera">The camera the live's effects are drawn by; its lanes are lined up with the engine's.</param>
        public NextSekaiHitEffects(SonolusEngine engine, TapEffectView tap, LongTapEffectView hold, Camera effectCamera,
            double aspectRatio, bool mirror)
        {
            _tap = tap;
            _hold = hold;
            _camera = effectCamera;
            _mirror = mirror;
            _aspect = aspectRatio;
            _scale = SonolusHitGeometry.StageScale(aspectRatio);

            IReadOnlyList<string> names = engine.ParticleEffectNames;
            _roles = new Role[names.Count];
            _drawn = new bool[names.Count];
            _criticalEffects = new bool[names.Count];
            _effectStyles = new byte[names.Count];
            _effectCategories = new NoteCategory[names.Count];
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i] ?? string.Empty;
                SonolusParticleStyle style = SonolusParticleStyle.For(name);
                _roles[i] = RoleOf(style, name);
                _drawn[i] = style.IsDrawn;
                _criticalEffects[i] = Has(name, "Critical");
                _effectStyles[i] = StyleOf(name);
                _effectCategories[i] = Has(name, "Flick") ? NoteCategory.Flick
                    : Has(name, "Slide") ? NoteCategory.Long
                    : Has(name, "Trace") ? NoteCategory.Friction
                    : NoteCategory.Normal;
            }

            IReadOnlyList<SonolusArchetype> archetypes = engine.Archetypes;
            _categories = new NoteCategory[archetypes.Count];
            _known = new bool[archetypes.Count];
            _skipped = new bool[archetypes.Count];
            _criticalArchetypes = new bool[archetypes.Count];
            _heads = new bool[archetypes.Count];
            _sizeIndices = new int[archetypes.Count];
            _directionIndices = new int[archetypes.Count];
            _styleIndices = new int[archetypes.Count];
            for (int i = 0; i < archetypes.Count; i++)
            {
                SonolusArchetype archetype = archetypes[i];
                string name = archetype.Name ?? string.Empty;
                _skipped[i] = Has(name, "Damage");
                _known[i] = TryCategoryOf(name, out _categories[i]);
                _heads[i] = Has(name, "Head");
                _criticalArchetypes[i] = name.StartsWith("Critical", StringComparison.Ordinal)
                    || name.StartsWith("FakeCritical", StringComparison.Ordinal);
                _sizeIndices[i] = archetype.ImportIndex("size");
                _directionIndices[i] = archetype.ImportIndex("direction");
                _styleIndices[i] = archetype.ImportIndex("style");
            }
        }

        /// <summary>Hits played since the run started: notes, ticks, traces and empty-lane taps.</summary>
        public int HitCount { get; private set; }

        /// <summary>Holds whose effect is on now.</summary>
        public int HeldCount
        {
            get
            {
                int count = 0;
                foreach (Hold hold in _holds) if (hold.Pair != null) count++;
                return count;
            }
        }

        /// <summary>
        /// Whether the engine's effect is taken care of, drawn or deliberately left out, so the engine does not fall
        /// back to another.
        /// </summary>
        public bool Has(int effectId) => effectId >= 0 && effectId < _drawn.Length && _drawn[effectId];

        /// <summary>Starts a frame of <paramref name="runtime"/>: its spawns are read when it ends.</summary>
        public void BeginFrame(SonolusPlayRuntime runtime)
        {
            _runtime = runtime;
            _pendingCount = 0;
        }

        public int Spawn(int effectId, double x1, double y1, double x2, double y2, double x3, double y3, double x4,
            double y4, bool loop)
        {
            int handle = _nextHandle++;
            if (effectId < 0 || effectId >= _roles.Length) return handle;
            Role role = _roles[effectId];
            if (role == Role.HoldLoop && loop)
            {
                Hold hold = _freeHolds.Count > 0 ? _freeHolds.Pop() : new Hold();
                hold.Handle = handle;
                hold.Critical = _criticalEffects[effectId];
                hold.Style = _effectStyles[effectId];
                hold.Sized = false;
                hold.HalfWidth = DEFAULT_HALF_WIDTH;
                hold.Pair = null;
                SetQuad(hold.Quad, x1, y1, x2, y2, x3, y3, x4, y4);
                _holds.Add(hold);
                return handle;
            }

            if (role is Role.Ignored or Role.HoldGlow or Role.HoldLoop) return handle;
            int entity = _runtime != null ? _runtime.CurrentEntity : -1;
            if (entity < 0) return handle;
            if (_pendingCount == _pendingEntities.Length)
            {
                Array.Resize(ref _pendingEntities, _pendingCount * 2);
                Array.Resize(ref _pendingEffects, _pendingCount * 2);
                Array.Resize(ref _pendingQuads, _pendingCount * 2 * QUAD);
            }

            _pendingEntities[_pendingCount] = entity;
            _pendingEffects[_pendingCount] = effectId;
            int at = _pendingCount * QUAD;
            _pendingQuads[at] = x1;
            _pendingQuads[at + 1] = y1;
            _pendingQuads[at + 2] = x2;
            _pendingQuads[at + 3] = y2;
            _pendingQuads[at + 4] = x3;
            _pendingQuads[at + 5] = y3;
            _pendingQuads[at + 6] = x4;
            _pendingQuads[at + 7] = y4;
            _pendingCount++;
            return handle;
        }

        public void Move(int handle, double x1, double y1, double x2, double y2, double x3, double y3, double x4, double y4)
        {
            Hold hold = Find(handle);
            if (hold != null) SetQuad(hold.Quad, x1, y1, x2, y2, x3, y3, x4, y4);
        }

        public void Destroy(int handle)
        {
            Hold hold = Find(handle);
            if (hold == null) return;
            Release(hold);
        }

        /// <summary>Plays the frame's hits and draws its holds where the engine left them.</summary>
        public void EndFrame()
        {
            for (int i = 0; i < _pendingCount; i++)
            {
                switch (_roles[_pendingEffects[i]])
                {
                    case Role.Hit:
                        PlayHit(i);
                        break;
                    case Role.Trace:
                        if (!EntityHas(_pendingEntities[i], Role.Hit)) PlayTrace(i);
                        break;
                    case Role.Tick:
                        PlayTick(i);
                        break;
                    case Role.EmptyLane:
                        PlayEmptyLane(i);
                        break;
                }
            }

            foreach (Hold hold in _holds) DrawHold(hold);
            _pendingCount = 0;
        }

        /// <summary>Lets every hold go: the run is over or starts again.</summary>
        public void Clear()
        {
            for (int i = _holds.Count - 1; i >= 0; i--) Release(_holds[i]);
            _pendingCount = 0;
            _nextEmptyLaneSlot = 0;
        }

        private void PlayHit(int index)
        {
            int entity = _pendingEntities[index], effect = _pendingEffects[index], archetype = _runtime.ArchetypeOf(entity);
            if (_skipped[archetype]) return;
            Span<double> quad = _pendingQuads.AsSpan(index * QUAD, QUAD);
            int linear = Find(entity, Role.Standing);
            ReadOnlySpan<double> linearQuad = linear >= 0 ? _pendingQuads.AsSpan(linear * QUAD, QUAD) : ReadOnlySpan<double>.Empty;
            double lane = linear >= 0 ? SonolusHitGeometry.LinearShearLane(linearQuad) : double.NaN;
            if (double.IsNaN(lane) || double.IsInfinity(lane)) lane = SonolusHitGeometry.LaneOf(SonolusParticleKind.Circular, quad, _scale);
            if (double.IsNaN(lane) || double.IsInfinity(lane)) return;
            lane = Math.Clamp(lane, -6.0, 6.0);

            float half = HalfWidthOf(entity, archetype);
            Span<double> flat = stackalloc double[9];
            Span<double> standing = stackalloc double[9];
            Span<double> laneMap = stackalloc double[9];
            MapFrom(SonolusParticleKind.Circular, lane, quad, flat);
            if (linear >= 0) MapFrom(SonolusParticleKind.Linear, lane, linearQuad, standing);
            else flat.CopyTo(standing);

            float center = (float)(Math.Round((lane + NATIVE_LANE_OFFSET) * LANE_STEPS) / LANE_STEPS);
            float laneStart = center - half + 0.5f;
            float laneEnd = center + half - 0.5f;
            BuildNoteLaneMap(entity, laneStart, laneEnd, quad, linearQuad, flat, laneMap);

            NoteCategory category = _known[archetype] ? _categories[archetype] : _effectCategories[effect];
            if (category == NoteCategory.Connection) category = NoteCategory.Normal;
            PlayNote(entity, archetype, effect, category, laneStart, laneEnd, flat, standing, laneMap);
            if (_heads[archetype]) TakeHoldWidth((quad[0] + quad[2] + quad[4] + quad[6]) * 0.25, (quad[1] + quad[3] + quad[5] + quad[7]) * 0.25, half);
        }

        private void BuildNoteLaneMap(int entity, float laneStart, float laneEnd, ReadOnlySpan<double> circularQuad,
            ReadOnlySpan<double> linearQuad, ReadOnlySpan<double> fallback, Span<double> laneMap)
        {
            int noteLane = Find(entity, Role.NoteLane);
            if (noteLane < 0)
            {
                fallback.CopyTo(laneMap);
                return;
            }

            int first = Math.Max(0, (int)Math.Ceiling(laneStart - 0.999999f));
            int last = Math.Min(LAST_NATIVE_LANE, (int)Math.Floor(laneEnd + 0.999999f));
            if (first > last)
            {
                fallback.CopyTo(laneMap);
                return;
            }

            double refLeft = first - 0.5 - NATIVE_LANE_OFFSET;
            double refRight = last + 0.5 - NATIVE_LANE_OFFSET;
            ReadOnlySpan<double> laneQuad = _pendingQuads.AsSpan(noteLane * QUAD, QUAD);
            double p0x, p0y, p1x, p1y;
            if (!linearQuad.IsEmpty)
            {
                p0x = linearQuad[0];
                p0y = linearQuad[1];
                p1x = linearQuad[6];
                p1y = linearQuad[7];
            }
            else
            {
                p0x = (circularQuad[0] + circularQuad[2]) * 0.5;
                p0y = (circularQuad[1] + circularQuad[3]) * 0.5;
                p1x = (circularQuad[4] + circularQuad[6]) * 0.5;
                p1y = (circularQuad[5] + circularQuad[7]) * 0.5;
            }

            Span<double> reference = stackalloc double[QUAD];
            Span<double> clipped = stackalloc double[QUAD];
            if (SonolusHitGeometry.ClipLaneQuadToJudgeLine(laneQuad, p0x, p0y, p1x, p1y, clipped))
            {
                SonolusHitGeometry.LaneLightReferenceFromJudgeLine(refLeft, refRight, _scale, reference);
                SonolusHitGeometry.Map(reference, clipped, laneMap);
                return;
            }

            SonolusHitGeometry.Reference(SonolusParticleKind.Lane, (refLeft + refRight) * 0.5, refRight - refLeft, _scale, reference);
            SonolusHitGeometry.Map(reference, laneQuad, laneMap);
        }

        private void PlayTrace(int index)
        {
            int entity = _pendingEntities[index], effect = _pendingEffects[index], archetype = _runtime.ArchetypeOf(entity);
            if (_skipped[archetype]) return;
            Span<double> quad = _pendingQuads.AsSpan(index * QUAD, QUAD);
            double lane = SonolusHitGeometry.LaneOf(SonolusParticleKind.Tick, quad, _scale);
            if (double.IsNaN(lane) || double.IsInfinity(lane)) return;
            lane = Math.Clamp(lane, -6.0, 6.0);
            Span<double> map = stackalloc double[9];
            MapFrom(SonolusParticleKind.Tick, lane, quad, map);
            float half = HalfWidthOf(entity, archetype);
            float center = (float)(Math.Round((lane + NATIVE_LANE_OFFSET) * LANE_STEPS) / LANE_STEPS);
            PlayNote(entity, archetype, effect, NoteCategory.Friction, center - half + 0.5f, center + half - 0.5f, map, map, map);
            if (_heads[archetype]) TakeHoldWidth((quad[0] + quad[2] + quad[4] + quad[6]) * 0.25, (quad[1] + quad[3] + quad[5] + quad[7]) * 0.25, half);
        }

        private void PlayTick(int index)
        {
            int entity = _pendingEntities[index], effect = _pendingEffects[index], archetype = _runtime.ArchetypeOf(entity);
            if (_skipped[archetype]) return;
            Span<double> quad = _pendingQuads.AsSpan(index * QUAD, QUAD);
            double lane = SonolusHitGeometry.LaneOf(SonolusParticleKind.Tick, quad, _scale);
            if (double.IsNaN(lane) || double.IsInfinity(lane)) return;
            lane = Math.Clamp(lane, -6.0, 6.0);
            Span<double> map = stackalloc double[9];
            MapFrom(SonolusParticleKind.Tick, lane, quad, map);
            float center = (float)(Math.Round((lane + NATIVE_LANE_OFFSET) * LANE_STEPS) / LANE_STEPS);
            PlayNote(entity, archetype, effect, NoteCategory.Connection, center, center, map, map, map);
        }

        private void PlayEmptyLane(int index)
        {
            Span<double> quad = _pendingQuads.AsSpan(index * QUAD, QUAD);
            for (int i = 0; i < QUAD; i++)
            {
                if (double.IsNaN(quad[i]) || double.IsInfinity(quad[i])) return;
            }

            // Pick the native slot matching the lane when the stage is roughly upright so the default stage maps with
            // the identity; when rotated or tilted out of range, cycle slots so swiping across lanes does not cut off
            // the previous lane's fade-out.
            int native;
            if (Math.Abs(quad[7] - quad[1]) < 0.05 && quad[3] > quad[1] + 0.2
                && SonolusHitGeometry.ReadLaneLight(quad, _scale, out double lane, out _)
                && lane >= -6.0 && lane <= 6.0)
            {
                native = Math.Clamp((int)Math.Round(lane + NATIVE_LANE_OFFSET), 0, LAST_NATIVE_LANE);
            }
            else
            {
                native = _nextEmptyLaneSlot;
                _nextEmptyLaneSlot = (_nextEmptyLaneSlot + 1) % (LAST_NATIVE_LANE + 1);
            }

            Span<double> reference = stackalloc double[QUAD];
            Span<double> map = stackalloc double[9];
            double placed = native - NATIVE_LANE_OFFSET;
            SonolusHitGeometry.EmptyLaneReference(placed, 1.0, _scale, reference);
            SonolusHitGeometry.Map(reference, quad, map);
            _tap.PlayDynamicEmptyLane(native, ToScreenMap(map, map));
            HitCount++;
        }

        private void PlayNote(int entity, int archetype, int effect, NoteCategory category, float laneStart, float laneEnd,
            ReadOnlySpan<double> flat, ReadOnlySpan<double> standing, ReadOnlySpan<double> laneMap)
        {
            bool critical = _criticalArchetypes[archetype] || _criticalEffects[effect];
            var direction = NoteDirection.Default;
            int directionIndex = _directionIndices[archetype];
            if (directionIndex >= 0)
            {
                int value = (int)_runtime.EntityData(entity, directionIndex);
                if (value > 0 && value <= (int)NoteDirection.DownRight) direction = (NoteDirection)value;
                if (_mirror) direction = direction.Mirrored();
            }

            int style = _effectStyles[effect];
            int styleIndex = _styleIndices[archetype];
            if (styleIndex >= 0)
            {
                double value = _runtime.EntityData(entity, styleIndex);
                if (value >= 0 && value <= 8 && value % 1 == 0) style = (int)value;
            }

            _tap.PlayDynamicHit(category, critical ? NoteType.Critical : NoteType.Default, direction,
                ResultOf(entity), style, laneStart, laneEnd, ToScreenMap(flat, standing), ToScreenMap(laneMap, laneMap));
            HitCount++;
        }

        private NoteResult ResultOf(int entity)
        {
            switch ((int)_runtime.EntityInput(entity, 0))
            {
                case SonolusJudgmentTally.JUDGMENT_GREAT: return NoteResult.Great;
                case SonolusJudgmentTally.JUDGMENT_GOOD: return NoteResult.Good;
                default: return NoteResult.Perfect;
            }
        }

        private float HalfWidthOf(int entity, int archetype)
        {
            int index = _sizeIndices[archetype];
            if (index < 0) return DEFAULT_HALF_WIDTH;
            double size = _runtime.EntityData(entity, index);
            return size > 0 && size <= 6 ? (float)size : DEFAULT_HALF_WIDTH;
        }

        // A hold starts on the frame its head is hit, a tap's or a trace's: the hold nearest the head in screen space
        // takes its width.
        private void TakeHoldWidth(double cx, double cy, float half)
        {
            Hold nearest = null;
            double distance = double.MaxValue;
            foreach (Hold hold in _holds)
            {
                if (hold.Sized) continue;
                double dx = (hold.Quad[0] + hold.Quad[6]) * 0.5 - cx;
                double dy = (hold.Quad[1] + hold.Quad[7]) * 0.5 - cy;
                double away = dx * dx + dy * dy;
                if (away < distance)
                {
                    distance = away;
                    nearest = hold;
                }
            }

            if (nearest == null) return;
            nearest.HalfWidth = half;
            nearest.Sized = true;
        }

        private void DrawHold(Hold hold)
        {
            double lane = SonolusHitGeometry.LinearShearLane(hold.Quad);
            if (double.IsNaN(lane) || double.IsInfinity(lane)) lane = SonolusHitGeometry.LaneOf(SonolusParticleKind.HoldLinear, hold.Quad, _scale);
            if (double.IsNaN(lane) || double.IsInfinity(lane)) return;
            lane = Math.Clamp(lane, -6.0, 6.0);
            if (hold.Pair == null)
            {
                hold.Pair = _hold.ReserveDynamicHold(hold.Critical);
                if (hold.Pair == null) return;
            }

            Span<double> map = stackalloc double[9];
            MapFrom(SonolusParticleKind.HoldLinear, lane, hold.Quad, map);
            float center = (float)(lane + NATIVE_LANE_OFFSET);
            _hold.RenderDynamicHold(hold.Pair, center - hold.HalfWidth + 0.5f, center + hold.HalfWidth - 0.5f, hold.Style,
                ToScreenMap(map, map));
        }

        private void Release(Hold hold)
        {
            LongTapEffectView.ReleaseDynamicHold(hold.Pair);
            hold.Pair = null;
            _holds.Remove(hold);
            _freeHolds.Push(hold);
        }

        private void MapFrom(SonolusParticleKind kind, double lane, ReadOnlySpan<double> quad, Span<double> map)
        {
            Span<double> reference = stackalloc double[QUAD];
            if (SonolusHitGeometry.Reference(kind, lane, 0.0, _scale, reference)) SonolusHitGeometry.Map(reference, quad, map);
            else SonolusHitGeometry.Identity(map);
        }

        // The maps are over the engine's screen units, x scaled by the aspect ratio; the shader's are over device
        // coordinates, x from -1 to 1.
        private HitFxScreenMap ToScreenMap(ReadOnlySpan<double> stage, ReadOnlySpan<double> standing)
        {
            float a = (float)_aspect;
            // What lies on the stage is drawn by the effect camera, whose lanes are a little off the engine's: put its
            // lane lines on the engine's first, then carry them to where the stage is.
            Span<double> flat = stackalloc double[9];
            RefreshLaneFit();
            SonolusHitGeometry.Multiply(stage, _laneFit, flat);
            return new HitFxScreenMap(
                new Vector4((float)flat[0], (float)flat[1] / a, (float)flat[2] / a, 0f),
                new Vector4((float)flat[3] * a, (float)flat[4], (float)flat[5], 0f),
                new Vector4((float)flat[6] * a, (float)flat[7], (float)flat[8], 0f),
                new Vector4((float)standing[0], (float)standing[1] / a, (float)standing[2] / a, 0f),
                new Vector4((float)standing[3] * a, (float)standing[4], (float)standing[5], 0f),
                new Vector4((float)standing[6] * a, (float)standing[7], (float)standing[8], 0f));
        }

        // The effect camera's lane lines to the engine's, over screen units. The camera's lane is 1.1% wider than the
        // engine's at the line and its lines meet somewhere else, so the outer lanes' effects sat a few pixels off.
        private readonly double[] _laneFit = { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
        private float _fitAspect, _fitFov;
        private const float FIT_LEFT_LANE = -6f, FIT_RIGHT_LANE = 6f, FIT_NEAR_DEPTH = 0f, FIT_FAR_DEPTH = 3f;

        private void RefreshLaneFit()
        {
            if (_camera == null) return;
            if (_camera.aspect == _fitAspect && _camera.fieldOfView == _fitFov) return;
            _fitAspect = _camera.aspect;
            _fitFov = _camera.fieldOfView;
            Transform floor = _tap.transform;
            float lane = LiveUtility.EFFECT_LANE_WIDTH;
            Span<double> native = stackalloc double[QUAD];
            Span<double> engine = stackalloc double[QUAD];
            // The corners in the engine's order: bottom left, top left, top right, bottom right.
            Corner(floor, FIT_LEFT_LANE * lane, FIT_NEAR_DEPTH, native, 0);
            Corner(floor, FIT_LEFT_LANE * lane, FIT_FAR_DEPTH, native, 2);
            Corner(floor, FIT_RIGHT_LANE * lane, FIT_FAR_DEPTH, native, 4);
            Corner(floor, FIT_RIGHT_LANE * lane, FIT_NEAR_DEPTH, native, 6);
            SonolusHitGeometry.LaneLineQuad(FIT_LEFT_LANE, FIT_RIGHT_LANE, native[1], native[3], _scale, engine); // each row as high as the camera's
            SonolusHitGeometry.Map(native, engine, _laneFit);
        }

        private void Corner(Transform floor, float x, float z, Span<double> quad, int at)
        {
            Vector3 view = _camera.WorldToViewportPoint(floor.TransformPoint(new Vector3(x, 0f, z)));
            quad[at] = (view.x * 2f - 1f) * _aspect;
            quad[at + 1] = view.y * 2f - 1f;
        }

        private int Find(int entity, Role role)
        {
            for (int i = 0; i < _pendingCount; i++)
            {
                if (_pendingEntities[i] == entity && _roles[_pendingEffects[i]] == role) return i;
            }

            return -1;
        }

        private bool EntityHas(int entity, Role role) => Find(entity, role) >= 0;

        private Hold Find(int handle)
        {
            foreach (Hold hold in _holds)
            {
                if (hold.Handle == handle) return hold;
            }

            return null;
        }

        private static void SetQuad(double[] quad, double x1, double y1, double x2, double y2, double x3, double y3,
            double x4, double y4)
        {
            quad[0] = x1;
            quad[1] = y1;
            quad[2] = x2;
            quad[3] = y2;
            quad[4] = x3;
            quad[5] = y3;
            quad[6] = x4;
            quad[7] = y4;
        }

        private static Role RoleOf(SonolusParticleStyle style, string name)
        {
            switch (style.Kind)
            {
                case SonolusParticleKind.Circular: return Role.Hit;
                case SonolusParticleKind.Linear: return Role.Standing;
                case SonolusParticleKind.Tick: return Has(name, "Trace") ? Role.Trace : Role.Tick;
                case SonolusParticleKind.Lane: return style.Plain ? Role.EmptyLane : Role.NoteLane;
                case SonolusParticleKind.HoldLinear: return Role.HoldLoop;
                case SonolusParticleKind.HoldCircular: return Role.HoldGlow;
                default: return Role.Ignored;
            }
        }

        // The live's NextRUSH style: 0 for the note's own colours, 1 neutral, then the named colours.
        private static byte StyleOf(string name)
        {
            int cut = name.LastIndexOf(' ');
            string last = cut >= 0 ? name.Substring(cut + 1) : name;
            switch (last)
            {
                case "Neutral": return 1;
                case "Red": return 2;
                case "Green": return 3;
                case "Blue": return 4;
                case "Yellow": return 5;
                case "Purple": return 6;
                case "Cyan": return 7;
                case "Black": return 8;
                default: return 0;
            }
        }

        private static bool TryCategoryOf(string archetype, out NoteCategory category)
        {
            bool trace = Has(archetype, "Trace"), flick = Has(archetype, "Flick");
            if (trace && flick) category = NoteCategory.FrictionFlick;
            else if (trace) category = NoteCategory.Friction;
            else if (flick) category = NoteCategory.Flick;
            else if (Has(archetype, "TickNote")) category = NoteCategory.Connection;
            else if (Has(archetype, "Head") || Has(archetype, "Tail") || Has(archetype, "Release")) category = NoteCategory.Long;
            else if (Has(archetype, "TapNote")) category = NoteCategory.Normal;
            else
            {
                category = NoteCategory.Normal;
                return false;
            }

            return true;
        }

        private static bool Has(string name, string word) => name.IndexOf(word, StringComparison.Ordinal) >= 0;
    }
}
