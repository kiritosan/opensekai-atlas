using System;
using System.Collections.Generic;
using System.IO;
using OpenSekai.Shared.Localization;

namespace OpenSekai.NextSekai
{
    /// <summary>One touch as the engine sees it in a frame, in Sonolus screen units and seconds.</summary>
    public struct SonolusTouch
    {
        public int Id;
        public bool Started;
        public bool Ended;
        public double Time;
        public double StartTime;
        public double X;
        public double Y;
        public double StartX;
        public double StartY;
        public double DeltaX;
        public double DeltaY;
        public double VelocityX;
        public double VelocityY;
        public double Speed;
        public double Angle;
    }

    /// <summary>
    /// Runs one level through a compiled engine's play mode: the Sonolus play lifecycle over the engine's own node
    /// graph, with drawing, sound and particles handed to an <see cref="ISonolusPlayHost"/>.
    /// </summary>
    /// <remarks>
    /// The lifecycle follows the Sonolus play specification. Where it leaves an order open (entities whose
    /// callbacks have the same order), entities run in level order and entities created by Spawn come after level
    /// entities. Tools/next-sekai-baseline/sonolus_play.py implements the same lifecycle; the golden tests compare
    /// the two. After the first frames have sized the memory blocks, a step allocates nothing.
    /// </remarks>
    public sealed partial class SonolusPlayRuntime
    {
        public const int RUNTIME_ENVIRONMENT = 1000;
        public const int RUNTIME_UPDATE = 1001;
        public const int RUNTIME_TOUCH_ARRAY = 1002;
        public const int RUNTIME_SKIN_TRANSFORM = 1003;
        public const int RUNTIME_PARTICLE_TRANSFORM = 1004;
        public const int RUNTIME_BACKGROUND = 1005;
        public const int RUNTIME_UI = 1006;
        public const int RUNTIME_UI_CONFIGURATION = 1007;
        public const int LEVEL_MEMORY = 2000;
        public const int LEVEL_DATA = 2001;
        public const int LEVEL_OPTION = 2002;
        public const int LEVEL_BUCKET = 2003;
        public const int LEVEL_SCORE = 2004;
        public const int LEVEL_LIFE = 2005;
        public const int ENGINE_ROM = 3000;
        public const int ENTITY_MEMORY = 4000;
        public const int ENTITY_DATA = 4001;
        public const int ENTITY_SHARED_MEMORY = 4002;
        public const int ENTITY_INFO = 4003;
        public const int ENTITY_DESPAWN = 4004;
        public const int ENTITY_INPUT = 4005;
        public const int ENTITY_DATA_ARRAY = 4101;
        public const int ENTITY_SHARED_MEMORY_ARRAY = 4102;
        public const int ENTITY_INFO_ARRAY = 4103;
        public const int ARCHETYPE_LIFE = 5000;
        public const int ARCHETYPE_SCORE = 5001;
        public const int TEMPORARY_MEMORY = 10000;

        public const int TOUCH_STRIDE = 15;
        public const int ENTITY_INPUT_LENGTH = 5;
        public const int STATE_WAITING = 0;
        public const int STATE_ACTIVE = 1;
        public const int STATE_DESPAWNED = 2;

        /// <summary>Entity data indices of input_interval and unadjusted_input_interval on BaseNote in the pinned engine.</summary>
        public const int NOTE_INPUT_INTERVAL_START = 33;
        public const int NOTE_INPUT_INTERVAL_END = 34;
        public const int NOTE_UNADJUSTED_INPUT_INTERVAL_START = 35;
        public const int NOTE_UNADJUSTED_INPUT_INTERVAL_END = 36;

        private const int BLOCK_SLOTS = 18;
        private const int UI_CONFIGURATION_SIZE = 64;
        private const int ENVIRONMENT_INPUT_OFFSET = 3;
        private const string BPM_CHANGE = "#BPM_CHANGE";
        private static string NoteLayoutMismatch => L.T("Next SEKAI 引擎的音符数据布局与本播放器不一致（判定时间、判定区间或判定框不在约定位置），无法游玩。");
        // Loop iterations one callback may run. Upstream walks chains at most a few entities long per step; a level
        // whose references form a cycle would loop forever, and this turns that into a load or play error.
        private const int LOOP_BUDGET = 1 << 24;

        private readonly SonolusEngine _engine;
        private readonly ISonolusPlayHost _host;
        private ISonolusPlayHost _activeHost;
        private readonly double _timeScale;
        private readonly double _inputOffsetSeconds;
        private readonly int _dataLength;
        private readonly int _memoryLength;
        private readonly int _sharedLength;

        // Global blocks by slot (see Slot); reads past the end are 0, writes grow the block.
        private readonly double[][] _blocks = new double[BLOCK_SLOTS][];
        private double[] _temporaryBlock;
        private double[] _levelMemoryBlock;
        private double[] _levelDataBlock;
        private double[] _runtimeUpdateBlock;
        private int _temporaryUsed;
        private int _touchUsed;

        // Prepared snapshot for fast practice seeking without re-running Preprocess / SpawnOrder.
        private bool _hasPreparedSnapshot;
        private double[] _preparedData;
        private double[] _preparedMemory;
        private double[] _preparedShared;
        private int[] _preparedSpawnQueue;
        private double[][] _preparedBlocks;

        // Entities, flat: entity e's data is _data[e * _dataLength ..], and so on.
        private int _entityCount;
        private int _levelEntityCount;
        private double[] _data;
        private double[] _memory;
        private double[] _shared;
        private double[] _input;
        private double[] _despawn;
        private int[] _archetypes;
        private byte[] _states;
        private double[] _spawnOrders;
        private int[] _activeEntities;
        private int _activeCount;
        private int _current = -1;
        private int _currentDataBase;
        private int _currentMemoryBase;
        private int _currentSharedBase;
        private int _currentInputBase;
        private int _loopBudget = LOOP_BUDGET;

        private int[] _spawnQueue;
        private int _spawnHead;
        private readonly List<int> _functionSpawns = new List<int>();
        private readonly List<int> _spawned = new List<int>();
        private readonly int[][] _callbackOrders = new int[SonolusArchetype.CALLBACK_COUNT][];
        private readonly int[][] _callbackRoots = new int[SonolusArchetype.CALLBACK_COUNT][];
        private readonly int[][] _callbackArchetypeOrders = new int[SonolusArchetype.CALLBACK_COUNT][];

        private readonly double[] _bpmBeats;
        private readonly double[] _bpmValues;
        private readonly Random _random = new Random(0);

        public SonolusEngine Engine => _engine;
        public int EntityCount => _entityCount;
        public int LevelEntityCount => _levelEntityCount;
        public double Time { get; private set; }
        public double TimeScale => _timeScale;

        /// <summary>The entity whose callback is running, or -1 between callbacks: the one a host call comes from.</summary>
        public int CurrentEntity => _current;

        /// <param name="aspectRatio">Screen width over height; the engine lays the stage out for it.</param>
        /// <param name="options">Level option values by name; unnamed options keep their defaults.</param>
        /// <param name="timeScale">
        /// Scales chart beats-to-seconds and BPM (time / timeScale, bpm * timeScale) so fixed-duration upstream
        /// judgment windows match wall-clock duration at variable playback rates.
        /// </param>
        /// <param name="inputOffsetSeconds">Seconds the engine's draw clock leads its judge clock, in engine units.</param>
        public SonolusPlayRuntime(SonolusEngine engine, SonolusLevel level, ISonolusPlayHost host, double aspectRatio,
            IReadOnlyDictionary<string, double> options = null, double timeScale = 1.0, double inputOffsetSeconds = 0.0)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _activeHost = _host;
            if (level == null) throw new ArgumentNullException(nameof(level));
            if (!(timeScale > 0.0) || double.IsInfinity(timeScale) || double.IsNaN(timeScale))
                throw new ArgumentOutOfRangeException(nameof(timeScale), "Time scale must be finite and positive.");
            _timeScale = timeScale;
            _inputOffsetSeconds = inputOffsetSeconds;
            _dataLength = engine.EntityDataLength;
            _memoryLength = engine.EntityMemoryLength;
            _sharedLength = engine.EntitySharedMemoryLength;
            _ops = engine.Ops;
            _values = engine.Values;
            _argumentStarts = engine.ArgumentStarts;
            _argumentCounts = engine.ArgumentCounts;
            _arguments = engine.Arguments;
            _fastOps = engine.FastOps;
            _fastA = engine.FastA;
            _fastB = engine.FastB;

            InitBlocks(aspectRatio, options);
            LoadLevel(level, out _bpmBeats, out _bpmValues);
            int archetypeCount = engine.Archetypes.Count;
            for (int i = 0; i < SonolusArchetype.CALLBACK_COUNT; i++)
            {
                var callback = (SonolusCallback)i;
                _callbackOrders[i] = DistinctOrders(callback);
                var roots = new int[archetypeCount];
                var orders = new int[archetypeCount];
                for (int a = 0; a < archetypeCount; a++)
                {
                    var archetype = engine.Archetypes[a];
                    roots[a] = archetype.Root(callback);
                    orders[a] = archetype.Order(callback);
                }

                _callbackRoots[i] = roots;
                _callbackArchetypeOrders[i] = orders;
            }
        }

        // Setup -----------------------------------------------------------------------------------------------------

        private void InitBlocks(double aspectRatio, IReadOnlyDictionary<string, double> options)
        {
            for (int i = 0; i < BLOCK_SLOTS; i++) _blocks[i] = new double[16];
            _blocks[Slot(RUNTIME_ENVIRONMENT)] = new[]
            {
                0.0, aspectRatio, 0.0, 0.0, 0.0, -aspectRatio, aspectRatio, -1.0, 1.0,
            };
            _blocks[Slot(RUNTIME_ENVIRONMENT)][ENVIRONMENT_INPUT_OFFSET] = _inputOffsetSeconds;
            _blocks[Slot(RUNTIME_TOUCH_ARRAY)] = new double[TOUCH_STRIDE * 16];
            var configuration = new double[UI_CONFIGURATION_SIZE];
            for (int i = 0; i < configuration.Length; i++) configuration[i] = 1.0;
            _blocks[Slot(RUNTIME_UI_CONFIGURATION)] = configuration;
            _blocks[Slot(LEVEL_MEMORY)] = new double[4096];
            _blocks[Slot(LEVEL_DATA)] = new double[4096];
            _blocks[Slot(TEMPORARY_MEMORY)] = new double[4096];
            _runtimeUpdateBlock = _blocks[Slot(RUNTIME_UPDATE)];
            _levelMemoryBlock = _blocks[Slot(LEVEL_MEMORY)];
            _levelDataBlock = _blocks[Slot(LEVEL_DATA)];
            _temporaryBlock = _blocks[Slot(TEMPORARY_MEMORY)];

            var names = _engine.OptionNames;
            var values = new double[Math.Max(1, names.Count)];
            for (int i = 0; i < names.Count; i++) values[i] = _engine.OptionDefaults[i];
            if (options != null)
            {
                foreach (var pair in options)
                {
                    int index = IndexOf(names, pair.Key);
                    if (index < 0) throw new ArgumentException($"The engine has no option {pair.Key}.", nameof(options));
                    values[index] = pair.Value;
                }
            }

            _blocks[Slot(LEVEL_OPTION)] = values;
            var rom = new double[Math.Max(1, _engine.Rom.Length)];
            for (int i = 0; i < _engine.Rom.Length; i++) rom[i] = _engine.Rom[i];
            _blocks[Slot(ENGINE_ROM)] = rom;
        }

        private void LoadLevel(SonolusLevel level, out double[] bpmBeats, out double[] bpmValues)
        {
            var entities = level.Entities;
            var names = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < entities.Count; i++)
            {
                if (entities[i].Name != null) names[entities[i].Name] = i;
            }

            Reserve(Math.Max(16, entities.Count * 2));
            var bpmChanges = new List<KeyValuePair<double, double>>();
            for (int i = 0; i < entities.Count; i++)
            {
                var source = entities[i];
                int archetypeId = _engine.ArchetypeId(source.Archetype);
                if (archetypeId < 0)
                {
                    throw new InvalidDataException($"Entity {i} uses archetype {source.Archetype}, which the engine does not define.");
                }

                var archetype = _engine.Archetypes[archetypeId];
                int entity = AddEntity(archetypeId);
                int dataBase = entity * _dataLength;
                foreach (var pair in archetype.ImportDefaults) _data[dataBase + pair.Key] = pair.Value;

                double beat = 0.0;
                double bpm = 60.0;
                // Later entries with the same name win, as they do in a dictionary built in order.
                foreach (var value in source.Data)
                {
                    double number = value.Value;
                    if (value.Reference != null)
                    {
                        // As sonolus.py's parse_level_data: a reference that names no entity reads as 0. The Next
                        // SEKAI editor writes display names (editorName) as references to nothing.
                        number = names.TryGetValue(value.Reference, out int target) ? target : 0.0;
                    }

                    if (value.Name == "#BEAT") beat = number;
                    if (value.Name == "#BPM") bpm = number;
                    int index = archetype.ImportIndex(value.Name);
                    if (index >= 0) _data[dataBase + index] = number;
                }

                if (source.Archetype == BPM_CHANGE) bpmChanges.Add(new KeyValuePair<double, double>(beat, bpm));
            }

            _levelEntityCount = _entityCount;
            StableSortBpmChanges(bpmChanges);
            if (bpmChanges.Count == 0) bpmChanges.Add(new KeyValuePair<double, double>(0.0, 60.0));
            else if (bpmChanges[0].Key != 0.0) bpmChanges.Insert(0, new KeyValuePair<double, double>(0.0, bpmChanges[0].Value));
            bpmBeats = new double[bpmChanges.Count];
            bpmValues = new double[bpmChanges.Count];
            for (int i = 0; i < bpmChanges.Count; i++)
            {
                bpmBeats[i] = bpmChanges[i].Key;
                bpmValues[i] = bpmChanges[i].Value;
            }
        }

        internal static void StableSortBpmChanges(List<KeyValuePair<double, double>> changes)
        {
            // Insertion sort keeps equal beats in level order, like Python's sorted.
            for (int i = 1; i < changes.Count; i++)
            {
                var item = changes[i];
                int j = i - 1;
                while (j >= 0 && changes[j].Key > item.Key)
                {
                    changes[j + 1] = changes[j];
                    j--;
                }

                changes[j + 1] = item;
            }
        }

        private static int IndexOf(IReadOnlyList<string> names, string name)
        {
            for (int i = 0; i < names.Count; i++)
            {
                if (names[i] == name) return i;
            }

            return -1;
        }

        private int[] DistinctOrders(SonolusCallback callback)
        {
            var orders = new SortedSet<int>();
            foreach (var archetype in _engine.Archetypes)
            {
                if (archetype.Has(callback)) orders.Add(archetype.Order(callback));
            }

            var result = new int[orders.Count];
            orders.CopyTo(result);
            return result;
        }

        private void Reserve(int capacity)
        {
            if (_archetypes != null && _archetypes.Length >= capacity) return;
            Array.Resize(ref _data, capacity * _dataLength);
            Array.Resize(ref _memory, capacity * _memoryLength);
            Array.Resize(ref _shared, capacity * _sharedLength);
            Array.Resize(ref _input, capacity * ENTITY_INPUT_LENGTH);
            Array.Resize(ref _despawn, capacity);
            Array.Resize(ref _archetypes, capacity);
            Array.Resize(ref _states, capacity);
            Array.Resize(ref _spawnOrders, capacity);
            Array.Resize(ref _activeEntities, capacity);
        }

        private int AddEntity(int archetypeId)
        {
            if (_entityCount == _archetypes.Length) Reserve(_entityCount * 2);
            int entity = _entityCount++;
            _archetypes[entity] = archetypeId;
            _states[entity] = STATE_WAITING;
            return entity;
        }

        // Lifecycle -------------------------------------------------------------------------------------------------

        /// <summary>
        /// Runs preprocess and spawnOrder for the level's entities. Call once before the first step. Throws
        /// <see cref="InvalidDataException"/> when the engine keeps a note's judgment time, input window or
        /// hitbox somewhere other than the fixed indices this player reads (see <see cref="VerifyNoteLayout"/>).
        /// </summary>
        public void Prepare()
        {
            RunOrdered(SonolusCallback.Preprocess, _levelEntityCount, false);
            RunOrdered(SonolusCallback.SpawnOrder, _levelEntityCount, false);
            VerifyNoteLayout();

            _spawnQueue = new int[_levelEntityCount];
            for (int e = 0; e < _levelEntityCount; e++) _spawnQueue[e] = e;
            // Stable by spawn order: ties keep level order.
            Array.Sort(_spawnQueue, (a, b) =>
            {
                int byOrder = _spawnOrders[a].CompareTo(_spawnOrders[b]);
                return byOrder != 0 ? byOrder : a.CompareTo(b);
            });
            _spawnHead = 0;
        }

        /// <summary>
        /// The player reads a scored note's judgment time (<see cref="SonolusAutoplay.NOTE_TARGET_TIME"/>), input
        /// windows (<see cref="NOTE_INPUT_INTERVAL_START"/> and the rest) and hitbox
        /// (<see cref="SonolusAutoplay.NOTE_HITBOX_BOUNDS"/>) at the pinned engine's fixed indices: autoplay plans with
        /// them, seeking clips them, the tally and the timeline end at them. An engine build whose entity layout moved
        /// would leave all of that silently wrong, so after preprocess this checks the layout once and fails the load
        /// instead: the blocks must be long enough, no scored archetype may import level data into those indices,
        /// and at least one scored note must hold a finite judgment time inside its own unadjusted input
        /// window, an adjusted window shifted by the same amount at both ends, and a finite hitbox with area. One such
        /// note is enough, so a level with a few notes the engine cannot time still loads; a moved layout breaks
        /// every note at once. Upstream fixtures and the tests' levels all pass for every note.
        /// </summary>
        private void VerifyNoteLayout()
        {
            bool[] checkedArchetypes = null;
            bool hasScored = false;
            for (int e = 0; e < _levelEntityCount; e++)
            {
                int archetypeId = _archetypes[e];
                var archetype = _engine.Archetypes[archetypeId];
                if (!archetype.HasInput) continue;
                if (!hasScored)
                {
                    hasScored = true;
                    if (_dataLength <= Math.Max(SonolusAutoplay.NOTE_TARGET_TIME, NOTE_UNADJUSTED_INPUT_INTERVAL_END)
                        || _sharedLength < SonolusAutoplay.NOTE_HITBOX_BOUNDS + 8)
                    {
                        // L10N: {0} is the sentence above, saying the engine's note data is laid out differently.
                        throw new InvalidDataException(L.T("{0}（entityDataLength {1}、entitySharedMemoryLength {2}）", NoteLayoutMismatch, _dataLength, _sharedLength));
                    }

                    checkedArchetypes = new bool[_engine.Archetypes.Count];
                }

                if (checkedArchetypes[archetypeId]) continue;
                checkedArchetypes[archetypeId] = true;
                foreach (var import in archetype.Imports)
                {
                    int index = import.Value;
                    if (index == SonolusAutoplay.NOTE_TARGET_TIME
                        || index >= NOTE_INPUT_INTERVAL_START && index <= NOTE_UNADJUSTED_INPUT_INTERVAL_END)
                    {
                        // L10N: {0} is the sentence above; {1} is an archetype of the engine, {2} the value it imports, {3} where it puts it.
                    throw new InvalidDataException(L.T("{0}（{1} 把 {2} 导入到第 {3} 项）", NoteLayoutMismatch, archetype.Name, import.Key, index));
                    }
                }
            }

            if (!hasScored) return;
            for (int e = 0; e < _levelEntityCount; e++)
            {
                if (_engine.Archetypes[_archetypes[e]].HasInput && HasPinnedNoteLayout(e)) return;
            }

            throw new InvalidDataException(NoteLayoutMismatch);
        }

        private bool HasPinnedNoteLayout(int entity)
        {
            int data = entity * _dataLength;
            double target = _data[data + SonolusAutoplay.NOTE_TARGET_TIME];
            double start = _data[data + NOTE_UNADJUSTED_INPUT_INTERVAL_START];
            double end = _data[data + NOTE_UNADJUSTED_INPUT_INTERVAL_END];
            if (!IsFinite(target) || !IsFinite(start) || !IsFinite(end) || target < start || target > end)
            {
                return false;
            }

            double startShift = _data[data + NOTE_INPUT_INTERVAL_START] - start;
            double endShift = _data[data + NOTE_INPUT_INTERVAL_END] - end;
            if (!IsFinite(startShift) || !(Math.Abs(startShift - endShift) <= 1e-6 * Math.Max(1.0, Math.Abs(end)))) return false;

            int hitbox = entity * _sharedLength + SonolusAutoplay.NOTE_HITBOX_BOUNDS;
            double area = 0;
            for (int corner = 0; corner < 4; corner++)
            {
                int next = (corner + 1) % 4;
                double x = _shared[hitbox + corner * 2];
                double y = _shared[hitbox + corner * 2 + 1];
                if (!IsFinite(x) || !IsFinite(y)) return false;
                area += x * _shared[hitbox + next * 2 + 1] - _shared[hitbox + next * 2] * y;
            }

            return Math.Abs(area) * 0.5 > 1e-9;
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        /// <summary>Snapshots the prepared state after <see cref="Prepare"/> so <see cref="Seek"/> can rewind without re-preprocessing.</summary>
        public void CapturePreparedSnapshot()
        {
            if (_spawnQueue == null) throw new InvalidOperationException("Call Prepare before CapturePreparedSnapshot.");
            int dataCount = _levelEntityCount * _dataLength;
            int memoryCount = _levelEntityCount * _memoryLength;
            int sharedCount = _levelEntityCount * _sharedLength;
            _preparedData = new double[dataCount];
            _preparedMemory = new double[memoryCount];
            _preparedShared = new double[sharedCount];
            Array.Copy(_data, _preparedData, dataCount);
            Array.Copy(_memory, _preparedMemory, memoryCount);
            Array.Copy(_shared, _preparedShared, sharedCount);
            _preparedSpawnQueue = new int[_spawnQueue.Length];
            Array.Copy(_spawnQueue, _preparedSpawnQueue, _spawnQueue.Length);
            _preparedBlocks = new double[BLOCK_SLOTS][];
            int tempSlot = Slot(TEMPORARY_MEMORY);
            for (int i = 0; i < BLOCK_SLOTS; i++)
            {
                if (i == tempSlot) continue;
                _preparedBlocks[i] = new double[_blocks[i].Length];
                Array.Copy(_blocks[i], _preparedBlocks[i], _blocks[i].Length);
            }

            _hasPreparedSnapshot = true;
        }

        /// <summary>Restores the runtime to its post-<see cref="Prepare"/> snapshot.</summary>
        public void ResetToPrepared()
        {
            if (!_hasPreparedSnapshot) throw new InvalidOperationException("Call CapturePreparedSnapshot after Prepare before resetting.");
            Array.Copy(_preparedData, _data, _preparedData.Length);
            Array.Copy(_preparedMemory, _memory, _preparedMemory.Length);
            Array.Copy(_preparedShared, _shared, _preparedShared.Length);
            // Runtime-spawned slots will be reused on the next step without going through level loading.
            int spawnedCount = _entityCount - _levelEntityCount;
            Array.Clear(_data, _preparedData.Length, spawnedCount * _dataLength);
            Array.Clear(_memory, _preparedMemory.Length, spawnedCount * _memoryLength);
            Array.Clear(_shared, _preparedShared.Length, spawnedCount * _sharedLength);
            Array.Copy(_preparedSpawnQueue, _spawnQueue, _preparedSpawnQueue.Length);
            Array.Clear(_input, 0, _entityCount * ENTITY_INPUT_LENGTH);
            Array.Clear(_despawn, 0, _entityCount);
            for (int i = 0; i < _levelEntityCount; i++) _states[i] = STATE_WAITING;

            int tempSlot = Slot(TEMPORARY_MEMORY);
            for (int i = 0; i < BLOCK_SLOTS; i++)
            {
                if (i == tempSlot) continue;
                double[] src = _preparedBlocks[i];
                double[] dst = _blocks[i];
                if (dst.Length < src.Length)
                {
                    Array.Resize(ref _blocks[i], src.Length);
                    dst = _blocks[i];
                }

                Array.Copy(src, dst, src.Length);
                if (dst.Length > src.Length) Array.Clear(dst, src.Length, dst.Length - src.Length);
            }

            _runtimeUpdateBlock = _blocks[Slot(RUNTIME_UPDATE)];
            _levelMemoryBlock = _blocks[Slot(LEVEL_MEMORY)];
            _levelDataBlock = _blocks[Slot(LEVEL_DATA)];
            if (_temporaryUsed > 0)
            {
                Array.Clear(_temporaryBlock, 0, _temporaryUsed);
                _temporaryUsed = 0;
            }

            _touchUsed = 0;
            _entityCount = _levelEntityCount;
            _activeCount = 0;
            _spawnHead = 0;
            _functionSpawns.Clear();
            _spawned.Clear();
            Time = 0.0;
        }

        /// <summary>
        /// Rewinds to the prepared snapshot, skips scored notes before <paramref name="seekTime"/> (or matching
        /// <paramref name="skipDespawned"/> when provided), clips input intervals at or after
        /// <paramref name="endExclusiveTime"/>, and advances silently to the draw clock for the seek point.
        /// </summary>
        public void Seek(double seekTime, double endExclusiveTime = double.PositiveInfinity,
            ISonolusPlayHost silentHost = null, bool[] skipDespawned = null, double? drawTime = null)
        {
            if (!_hasPreparedSnapshot) throw new InvalidOperationException("Call CapturePreparedSnapshot after Prepare before seeking.");
            ResetToPrepared();
            for (int e = 0; e < _levelEntityCount; e++)
            {
                if (!_engine.Archetypes[_archetypes[e]].HasInput) continue;
                double target = EntityData(e, SonolusAutoplay.NOTE_TARGET_TIME);
                bool shouldDespawn = skipDespawned != null
                    ? (e < skipDespawned.Length && skipDespawned[e])
                    : target < seekTime;
                if (shouldDespawn)
                {
                    _states[e] = STATE_DESPAWNED;
                }
                else if (target >= endExclusiveTime)
                {
                    int dataBase = e * _dataLength;
                    _data[dataBase + NOTE_INPUT_INTERVAL_START] = double.PositiveInfinity;
                    _data[dataBase + NOTE_INPUT_INTERVAL_END] = double.PositiveInfinity;
                    _data[dataBase + NOTE_UNADJUSTED_INPUT_INTERVAL_START] = double.PositiveInfinity;
                    _data[dataBase + NOTE_UNADJUSTED_INPUT_INTERVAL_END] = double.PositiveInfinity;
                }
            }

            _activeHost = silentHost ?? (_silentHost ??= new SilentPlayHost(_host));
            try
            {
                Step(drawTime ?? seekTime + _inputOffsetSeconds, 0.0, ReadOnlySpan<SonolusTouch>.Empty);
            }
            finally
            {
                _activeHost = _host;
            }
        }

        private ISonolusPlayHost _silentHost;

        private sealed class SilentPlayHost : ISonolusPlayHost
        {
            private readonly ISonolusPlayHost _inner;

            public SilentPlayHost(ISonolusPlayHost inner) => _inner = inner;

            public bool HasSprite(int spriteId) => _inner.HasSprite(spriteId);
            public bool HasEffectClip(int clipId) => _inner.HasEffectClip(clipId);
            public bool HasParticleEffect(int effectId) => _inner.HasParticleEffect(effectId);
            public void Draw(int spriteId, double x1, double y1, double x2, double y2, double x3, double y3, double x4, double y4, double z, double alpha) { }
            public void PlayEffect(int clipId, double time, double minDistance) { }
            public int PlayLoopedEffect(int clipId, double time) => 0;
            public void StopLoopedEffect(int handle, double time) { }
            public int SpawnParticleEffect(int effectId, double x1, double y1, double x2, double y2, double x3, double y3, double x4, double y4, double duration, bool loop) => 0;
            public void MoveParticleEffect(int handle, double x1, double y1, double x2, double y2, double x3, double y3, double x4, double y4) { }
            public void DestroyParticleEffect(int handle) { }
        }

        /// <summary>Advances one frame on the draw clock. Touch timestamps use the offset-adjusted judge clock.</summary>
        public void Step(double time, double deltaTime, ReadOnlySpan<SonolusTouch> touches)
        {
            if (_spawnQueue == null) throw new InvalidOperationException("Call Prepare before the first step.");
            Time = time;
            var update = _blocks[Slot(RUNTIME_UPDATE)];
            update[0] = time;
            update[1] = deltaTime;
            update[2] = time;
            update[3] = touches.Length;
            update[4] = 0.0;
            WriteTouches(touches);

            _spawned.Clear();
            int[] shouldSpawnRoots = _callbackRoots[(int)SonolusCallback.ShouldSpawn];
            while (_spawnHead < _spawnQueue.Length)
            {
                int head = _spawnQueue[_spawnHead];
                if (_states[head] == STATE_DESPAWNED)
                {
                    _spawnHead++;
                    continue;
                }

                int root = shouldSpawnRoots[_archetypes[head]];
                if (root >= 0 && CallbackRoot(head, root) == 0.0)
                {
                    break;
                }

                _spawnHead++;
                _spawned.Add(head);
            }

            for (int i = 0; i < _functionSpawns.Count; i++) _spawned.Add(_functionSpawns[i]);
            _functionSpawns.Clear();
            for (int i = 0; i < _spawned.Count; i++)
            {
                int entity = _spawned[i];
                _states[entity] = STATE_ACTIVE;
                InsertActiveEntitySorted(entity);
            }

            int[] initRoots = _callbackRoots[(int)SonolusCallback.Initialize];
            for (int i = 0; i < _spawned.Count; i++)
            {
                int entity = _spawned[i];
                int root = initRoots[_archetypes[entity]];
                if (root >= 0) CallbackRoot(entity, root);
            }

            RunOrderedActive(SonolusCallback.UpdateSequential);
            if (touches.Length > 0) RunOrderedActive(SonolusCallback.Touch);

            int[] parallelRoots = _callbackRoots[(int)SonolusCallback.UpdateParallel];
            for (int i = 0; i < _activeCount; i++)
            {
                int e = _activeEntities[i];
                int root = parallelRoots[_archetypes[e]];
                if (root >= 0) CallbackRoot(e, root);
            }

            int[] terminateRoots = _callbackRoots[(int)SonolusCallback.Terminate];
            int kept = 0;
            for (int i = 0; i < _activeCount; i++)
            {
                int e = _activeEntities[i];
                if (_despawn[e] != 0.0)
                {
                    int root = terminateRoots[_archetypes[e]];
                    if (root >= 0) CallbackRoot(e, root);
                    _states[e] = STATE_DESPAWNED;
                }
                else
                {
                    _activeEntities[kept++] = e;
                }
            }

            _activeCount = kept;
        }

        private void InsertActiveEntitySorted(int entity)
        {
            int pos = _activeCount++;
            while (pos > 0 && _activeEntities[pos - 1] > entity)
            {
                _activeEntities[pos] = _activeEntities[pos - 1];
                pos--;
            }

            _activeEntities[pos] = entity;
        }

        private void RunOrderedActive(SonolusCallback callback)
        {
            int cb = (int)callback;
            int[] orders = _callbackOrders[cb];
            int[] roots = _callbackRoots[cb];
            int[] archetypeOrders = _callbackArchetypeOrders[cb];
            for (int o = 0; o < orders.Length; o++)
            {
                int order = orders[o];
                for (int i = 0; i < _activeCount; i++)
                {
                    int e = _activeEntities[i];
                    int arch = _archetypes[e];
                    int root = roots[arch];
                    if (root < 0 || archetypeOrders[arch] != order) continue;
                    CallbackRoot(e, root);
                }
            }
        }

        private void WriteTouches(ReadOnlySpan<SonolusTouch> touches)
        {
            int slot = Slot(RUNTIME_TOUCH_ARRAY);
            int length = touches.Length * TOUCH_STRIDE;
            if (_blocks[slot].Length < length) Array.Resize(ref _blocks[slot], length);
            var array = _blocks[slot];
            if (_touchUsed > length) Array.Clear(array, length, _touchUsed - length);
            _touchUsed = length;
            for (int i = 0; i < touches.Length; i++)
            {
                var touch = touches[i];
                int o = i * TOUCH_STRIDE;
                array[o] = touch.Id;
                array[o + 1] = touch.Started ? 1.0 : 0.0;
                array[o + 2] = touch.Ended ? 1.0 : 0.0;
                array[o + 3] = touch.Time;
                array[o + 4] = touch.StartTime;
                array[o + 5] = touch.X;
                array[o + 6] = touch.Y;
                array[o + 7] = touch.StartX;
                array[o + 8] = touch.StartY;
                array[o + 9] = touch.DeltaX;
                array[o + 10] = touch.DeltaY;
                array[o + 11] = touch.VelocityX;
                array[o + 12] = touch.VelocityY;
                array[o + 13] = touch.Speed;
                array[o + 14] = touch.Angle;
            }
        }

        /// <summary>Runs a callback for the first <paramref name="count"/> entities by callback order, then index.</summary>
        private void RunOrdered(SonolusCallback callback, int count, bool activeOnly)
        {
            foreach (int order in _callbackOrders[(int)callback])
            {
                for (int e = 0; e < count; e++)
                {
                    if (activeOnly && _states[e] != STATE_ACTIVE) continue;
                    var archetype = _engine.Archetypes[_archetypes[e]];
                    if (!archetype.Has(callback) || archetype.Order(callback) != order) continue;
                    double result = Callback(e, callback, 0.0);
                    if (callback == SonolusCallback.SpawnOrder) _spawnOrders[e] = result;
                }
            }
        }

        /// <summary>Runs <paramref name="callback"/> for one entity; returns <paramref name="missing"/> when it has none.</summary>
        private double Callback(int entity, SonolusCallback callback, double missing)
        {
            int root = _callbackRoots[(int)callback][_archetypes[entity]];
            return root < 0 ? missing : CallbackRoot(entity, root);
        }

        private double CallbackRoot(int entity, int root)
        {
            if (_temporaryUsed > 0)
            {
                Array.Clear(_temporaryBlock, 0, _temporaryUsed);
                _temporaryUsed = 0;
            }

            int previous = _current;
            int previousDataBase = _currentDataBase;
            int previousMemoryBase = _currentMemoryBase;
            int previousSharedBase = _currentSharedBase;
            int previousInputBase = _currentInputBase;
            int previousBudget = _loopBudget;
            _current = entity;
            _currentDataBase = entity * _dataLength;
            _currentMemoryBase = entity * _memoryLength;
            _currentSharedBase = entity * _sharedLength;
            _currentInputBase = entity * ENTITY_INPUT_LENGTH;
            _loopBudget = LOOP_BUDGET;
            _breakLevels = 0;
            try
            {
                return Evaluate(root);
            }
            finally
            {
                _current = previous;
                _currentDataBase = previousDataBase;
                _currentMemoryBase = previousMemoryBase;
                _currentSharedBase = previousSharedBase;
                _currentInputBase = previousInputBase;
                _loopBudget = previousBudget;
            }
        }

        // Inspection ------------------------------------------------------------------------------------------------

        /// <summary>A value of a global block, as the engine would read it.</summary>
        public double ReadGlobal(int block, int index) => Read(block, index);

        public int ArchetypeOf(int entity) => _archetypes[entity];

        public int StateOf(int entity) => _states[entity];

        public double EntityData(int entity, int index) => _data[entity * _dataLength + index];

        public double EntityMemory(int entity, int index) => _memory[entity * _memoryLength + index];

        public double EntitySharedMemory(int entity, int index) => _shared[entity * _sharedLength + index];

        /// <summary>The entity's input block: judgment, accuracy, bucket index, bucket value, haptic type.</summary>
        public double EntityInput(int entity, int index) => _input[entity * ENTITY_INPUT_LENGTH + index];

        /// <summary>Converts a chart beat to chart seconds using the level's BPM table.</summary>
        public double BeatToTime(double beat) => BeatFunction(SonolusOp.BeatToTime, beat);
    }
}
