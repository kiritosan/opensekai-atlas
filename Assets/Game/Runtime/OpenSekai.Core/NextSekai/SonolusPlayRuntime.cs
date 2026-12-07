using System;
using System.Collections.Generic;
using System.IO;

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

        private const int BLOCK_SLOTS = 18;
        private const int UI_CONFIGURATION_SIZE = 64;
        private const string BPM_CHANGE = "#BPM_CHANGE";
        // Loop iterations one callback may run. Upstream walks chains at most a few entities long per step; a level
        // whose references form a cycle would loop forever, and this turns that into a load or play error.
        private const int LOOP_BUDGET = 1 << 24;

        private readonly SonolusEngine _engine;
        private readonly ISonolusPlayHost _host;
        private readonly int _dataLength;
        private readonly int _memoryLength;
        private readonly int _sharedLength;

        // Global blocks by slot (see Slot); reads past the end are 0, writes grow the block.
        private readonly double[][] _blocks = new double[BLOCK_SLOTS][];
        private int _temporaryUsed;
        private int _touchUsed;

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
        private int _current = -1;
        private int _loopBudget = LOOP_BUDGET;

        private int[] _spawnQueue;
        private int _spawnHead;
        private readonly List<int> _functionSpawns = new List<int>();
        private readonly List<int> _spawned = new List<int>();
        private readonly int[][] _callbackOrders = new int[SonolusArchetype.CALLBACK_COUNT][];

        private readonly double[] _bpmBeats;
        private readonly double[] _bpmValues;
        private readonly Random _random = new Random(0);

        public SonolusEngine Engine => _engine;
        public int EntityCount => _entityCount;
        public int LevelEntityCount => _levelEntityCount;
        public double Time { get; private set; }

        /// <summary>The entity whose callback is running, or -1 between callbacks: the one a host call comes from.</summary>
        public int CurrentEntity => _current;

        /// <param name="aspectRatio">Screen width over height; the engine lays the stage out for it.</param>
        /// <param name="options">Level option values by name; unnamed options keep their defaults.</param>
        public SonolusPlayRuntime(SonolusEngine engine, SonolusLevel level, ISonolusPlayHost host, double aspectRatio,
            IReadOnlyDictionary<string, double> options = null)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
            _host = host ?? throw new ArgumentNullException(nameof(host));
            if (level == null) throw new ArgumentNullException(nameof(level));
            _dataLength = engine.EntityDataLength;
            _memoryLength = engine.EntityMemoryLength;
            _sharedLength = engine.EntitySharedMemoryLength;
            _ops = engine.Ops;
            _values = engine.Values;
            _argumentStarts = engine.ArgumentStarts;
            _argumentCounts = engine.ArgumentCounts;
            _arguments = engine.Arguments;

            InitBlocks(aspectRatio, options);
            LoadLevel(level, out _bpmBeats, out _bpmValues);
            for (int i = 0; i < SonolusArchetype.CALLBACK_COUNT; i++) _callbackOrders[i] = DistinctOrders((SonolusCallback)i);
        }

        // Setup -----------------------------------------------------------------------------------------------------

        private void InitBlocks(double aspectRatio, IReadOnlyDictionary<string, double> options)
        {
            for (int i = 0; i < BLOCK_SLOTS; i++) _blocks[i] = new double[16];
            _blocks[Slot(RUNTIME_ENVIRONMENT)] = new[]
            {
                0.0, aspectRatio, 0.0, 0.0, 0.0, -aspectRatio, aspectRatio, -1.0, 1.0,
            };
            _blocks[Slot(RUNTIME_TOUCH_ARRAY)] = new double[TOUCH_STRIDE * 16];
            var configuration = new double[UI_CONFIGURATION_SIZE];
            for (int i = 0; i < configuration.Length; i++) configuration[i] = 1.0;
            _blocks[Slot(RUNTIME_UI_CONFIGURATION)] = configuration;
            _blocks[Slot(LEVEL_MEMORY)] = new double[4096];
            _blocks[Slot(LEVEL_DATA)] = new double[4096];
            _blocks[Slot(TEMPORARY_MEMORY)] = new double[4096];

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
            StableSort(bpmChanges);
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

        private static void StableSort(List<KeyValuePair<double, double>> changes)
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

        /// <summary>Runs preprocess and spawnOrder for the level's entities. Call once before the first step.</summary>
        public void Prepare()
        {
            RunOrdered(SonolusCallback.Preprocess, _levelEntityCount, false);
            RunOrdered(SonolusCallback.SpawnOrder, _levelEntityCount, false);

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

        /// <summary>Advances one frame: spawns, initializes, updates, feeds touches and despawns.</summary>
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
            while (_spawnHead < _spawnQueue.Length)
            {
                int head = _spawnQueue[_spawnHead];
                if (_engine.Archetypes[_archetypes[head]].Has(SonolusCallback.ShouldSpawn)
                    && Callback(head, SonolusCallback.ShouldSpawn, 1.0) == 0.0)
                {
                    break;
                }

                _spawnHead++;
                _spawned.Add(head);
            }

            _spawned.AddRange(_functionSpawns);
            _functionSpawns.Clear();
            foreach (int entity in _spawned) _states[entity] = STATE_ACTIVE;
            foreach (int entity in _spawned) Callback(entity, SonolusCallback.Initialize, 0.0);

            int count = _entityCount;
            RunOrdered(SonolusCallback.UpdateSequential, count, true);
            if (touches.Length > 0) RunOrdered(SonolusCallback.Touch, count, true);
            for (int e = 0; e < count; e++)
            {
                if (_states[e] == STATE_ACTIVE) Callback(e, SonolusCallback.UpdateParallel, 0.0);
            }

            for (int e = 0; e < count; e++)
            {
                if (_states[e] != STATE_ACTIVE || _despawn[e] == 0.0) continue;
                Callback(e, SonolusCallback.Terminate, 0.0);
                _states[e] = STATE_DESPAWNED;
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
            int root = _engine.Archetypes[_archetypes[entity]].Root(callback);
            if (root < 0) return missing;
            if (_temporaryUsed > 0)
            {
                Array.Clear(_blocks[Slot(TEMPORARY_MEMORY)], 0, _temporaryUsed);
                _temporaryUsed = 0;
            }

            int previous = _current;
            int previousBudget = _loopBudget;
            _current = entity;
            _loopBudget = LOOP_BUDGET;
            _breakLevels = 0;
            try
            {
                return Evaluate(root);
            }
            finally
            {
                _current = previous;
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
    }
}
