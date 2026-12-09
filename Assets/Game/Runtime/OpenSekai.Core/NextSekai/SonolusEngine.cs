using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OpenSekai.NextSekai
{
    /// <summary>The play-mode callbacks an archetype can define, in the order the Sonolus lifecycle runs them.</summary>
    public enum SonolusCallback
    {
        Preprocess,
        SpawnOrder,
        ShouldSpawn,
        Initialize,
        UpdateSequential,
        Touch,
        UpdateParallel,
        Terminate,
    }

    /// <summary>One entity type of a compiled engine: its callbacks and the level data fields it imports.</summary>
    public sealed class SonolusArchetype
    {
        public const int CALLBACK_COUNT = 8;

        private static readonly string[] _callbackKeys =
        {
            "preprocess", "spawnOrder", "shouldSpawn", "initialize", "updateSequential", "touch", "updateParallel",
            "terminate",
        };

        private readonly int[] _roots = new int[CALLBACK_COUNT];
        private readonly int[] _orders = new int[CALLBACK_COUNT];
        private readonly Dictionary<string, int> _importIndices = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<KeyValuePair<int, double>> _importDefaults = new List<KeyValuePair<int, double>>();

        public string Name { get; }
        public bool HasInput { get; }

        /// <summary>Data indices of imported fields that have a default value, with that value.</summary>
        public IReadOnlyList<KeyValuePair<int, double>> ImportDefaults => _importDefaults;

        internal SonolusArchetype(JObject source)
        {
            Name = (string)source["name"];
            HasInput = source.Value<bool?>("hasInput") ?? false;
            if (source["imports"] is JArray imports)
            {
                foreach (var token in imports)
                {
                    int index = (int)token["index"];
                    _importIndices[(string)token["name"]] = index;
                    if (token["def"] is JValue def && def.Type != JTokenType.Null) _importDefaults.Add(new KeyValuePair<int, double>(index, (double)def));
                }
            }

            for (int i = 0; i < CALLBACK_COUNT; i++)
            {
                _roots[i] = -1;
                if (!(source[_callbackKeys[i]] is JObject callback)) continue;
                _roots[i] = (int)callback["index"];
                _orders[i] = callback.Value<int?>("order") ?? 0;
            }
        }

        /// <summary>The node that runs <paramref name="callback"/>, or -1 when the archetype does not define it.</summary>
        public int Root(SonolusCallback callback) => _roots[(int)callback];

        public int Order(SonolusCallback callback) => _orders[(int)callback];

        public bool Has(SonolusCallback callback) => _roots[(int)callback] >= 0;

        /// <summary>The entity data index of an imported field, or -1.</summary>
        public int ImportIndex(string name) => _importIndices.TryGetValue(name, out int index) ? index : -1;

        /// <summary>All imported fields mapped to their entity data indices.</summary>
        public IReadOnlyDictionary<string, int> Imports => _importIndices;
    }

    /// <summary>
    /// Pre-decoded fast paths for high-frequency AST nodes (constant-block Get/Set, binary arithmetic/comparison).
    /// Built once when <see cref="SonolusEngine"/> loads; keeps control flow and rare ops in the generic evaluator.
    /// </summary>
    internal enum SonolusFastOp : byte
    {
        Generic = 0,
        Value = 1,
        GetTemp = 2,
        GetEntityMemory = 3,
        GetEntityData = 4,
        GetEntityShared = 5,
        GetLevelMemory = 6,
        GetLevelData = 7,
        GetRuntimeUpdate = 8,
        GetGlobalBlock = 9,
        SetTemp = 10,
        SetEntityMemory = 11,
        SetEntityData = 12,
        SetEntityShared = 13,
        SetLevelMemory = 14,
        Add2 = 15,
        Sub2 = 16,
        Mul2 = 17,
        Div2 = 18,
        Equal2 = 19,
        NotEqual2 = 20,
        Greater2 = 21,
        GreaterOr2 = 22,
        Less2 = 23,
        LessOr2 = 24,
    }

    /// <summary>
    /// A compiled Sonolus engine's play mode: the node graph, archetypes, skin, effect and particle names, and the
    /// option defaults and ROM it runs with. Built once and shared by every run of the engine.
    /// </summary>
    /// <remarks>
    /// Nodes are stored flat: <see cref="Ops"/> holds each node's function (or <see cref="SonolusOp.Value"/>),
    /// <see cref="Values"/> a constant node's value, and a function node's arguments are
    /// <c>Arguments[ArgumentStarts[n] .. ArgumentStarts[n] + ArgumentCounts[n]]</c>.
    /// </remarks>
    public sealed class SonolusEngine
    {
        private readonly Dictionary<string, int> _archetypeIds = new Dictionary<string, int>(StringComparer.Ordinal);

        public SonolusOp[] Ops { get; }
        public double[] Values { get; }
        public int[] ArgumentStarts { get; }
        public int[] ArgumentCounts { get; }
        public int[] Arguments { get; }
        internal SonolusFastOp[] FastOps { get; }
        internal int[] FastA { get; }
        internal int[] FastB { get; }
        public IReadOnlyList<SonolusArchetype> Archetypes { get; }
        public int EntityDataLength { get; }
        public int EntityMemoryLength { get; }
        public int EntitySharedMemoryLength { get; }
        public IReadOnlyList<string> SpriteNames { get; }
        public IReadOnlyList<string> EffectClipNames { get; }
        public IReadOnlyList<string> ParticleEffectNames { get; }
        public IReadOnlyList<string> OptionNames { get; }
        public IReadOnlyList<double> OptionDefaults { get; }
        public float[] Rom { get; }

        private SonolusEngine(NodeGraph graph, JObject play, JObject configuration, float[] rom)
        {
            Ops = graph.Ops.ToArray();
            Values = graph.Values.ToArray();
            ArgumentStarts = graph.Starts.ToArray();
            ArgumentCounts = graph.Counts.ToArray();
            Arguments = graph.Arguments.ToArray();
            EntityDataLength = (int)play["entityDataLength"];
            EntityMemoryLength = (int)play["entityMemoryLength"];
            EntitySharedMemoryLength = (int)play["entitySharedMemoryLength"];

            var archetypes = new List<SonolusArchetype>();
            foreach (var token in (JArray)play["archetypes"])
            {
                var archetype = new SonolusArchetype((JObject)token);
                _archetypeIds[archetype.Name] = archetypes.Count;
                archetypes.Add(archetype);
            }

            Archetypes = archetypes;
            SpriteNames = ReadNames(play["skin"]?["sprites"]);
            EffectClipNames = ReadNames(play["effect"]?["clips"]);
            ParticleEffectNames = ReadNames(play["particle"]?["effects"]);

            var optionNames = new List<string>();
            var optionDefaults = new List<double>();
            if (configuration?["options"] is JArray options)
            {
                foreach (var option in options)
                {
                    optionNames.Add((string)option["name"]);
                    optionDefaults.Add(option.Value<double?>("def") ?? 0.0);
                }
            }

            OptionNames = optionNames;
            OptionDefaults = optionDefaults;
            Rom = rom;
            SonolusGraphCheck.Verify(this);
            BuildFastNodes(out var fastOps, out var fastA, out var fastB);
            FastOps = fastOps;
            FastA = fastA;
            FastB = fastB;
        }

        private void BuildFastNodes(out SonolusFastOp[] fastOps, out int[] fastA, out int[] fastB)
        {
            int length = Ops.Length;
            fastOps = new SonolusFastOp[length];
            fastA = new int[length];
            fastB = new int[length];
            for (int node = 0; node < length; node++)
            {
                SonolusOp op = Ops[node];
                if (op == SonolusOp.Value)
                {
                    fastOps[node] = SonolusFastOp.Value;
                    continue;
                }

                int s = ArgumentStarts[node];
                int n = ArgumentCounts[node];
                switch (op)
                {
                    case SonolusOp.Get:
                        if (n == 2 && TryConstInt(Arguments[s], out int getBlock) && TryConstNonNegativeInt(Arguments[s + 1], out int getIndex))
                        {
                            ClassifyFastGet(getBlock, getIndex, out fastOps[node], out fastA[node], out fastB[node]);
                        }

                        break;
                    case SonolusOp.Set:
                        if (n == 3 && TryConstInt(Arguments[s], out int setBlock) && TryConstNonNegativeInt(Arguments[s + 1], out int setIndex))
                        {
                            ClassifyFastSet(setBlock, setIndex, Arguments[s + 2], out fastOps[node], out fastA[node], out fastB[node]);
                        }

                        break;
                    case SonolusOp.Add:
                        if (n == 2) SetBinary(node, SonolusFastOp.Add2, s, fastOps, fastA, fastB);
                        break;
                    case SonolusOp.Subtract:
                        if (n == 2) SetBinary(node, SonolusFastOp.Sub2, s, fastOps, fastA, fastB);
                        break;
                    case SonolusOp.Multiply:
                        if (n == 2) SetBinary(node, SonolusFastOp.Mul2, s, fastOps, fastA, fastB);
                        break;
                    case SonolusOp.Divide:
                        if (n == 2) SetBinary(node, SonolusFastOp.Div2, s, fastOps, fastA, fastB);
                        break;
                    case SonolusOp.Equal:
                        if (n == 2) SetBinary(node, SonolusFastOp.Equal2, s, fastOps, fastA, fastB);
                        break;
                    case SonolusOp.NotEqual:
                        if (n == 2) SetBinary(node, SonolusFastOp.NotEqual2, s, fastOps, fastA, fastB);
                        break;
                    case SonolusOp.Greater:
                        if (n == 2) SetBinary(node, SonolusFastOp.Greater2, s, fastOps, fastA, fastB);
                        break;
                    case SonolusOp.GreaterOr:
                        if (n == 2) SetBinary(node, SonolusFastOp.GreaterOr2, s, fastOps, fastA, fastB);
                        break;
                    case SonolusOp.Less:
                        if (n == 2) SetBinary(node, SonolusFastOp.Less2, s, fastOps, fastA, fastB);
                        break;
                    case SonolusOp.LessOr:
                        if (n == 2) SetBinary(node, SonolusFastOp.LessOr2, s, fastOps, fastA, fastB);
                        break;
                }
            }
        }

        private bool TryConstInt(int node, out int value)
        {
            if (Ops[node] == SonolusOp.Value)
            {
                double raw = Values[node];
                if (raw >= int.MinValue && raw <= int.MaxValue)
                {
                    value = (int)raw;
                    return true;
                }
            }

            value = 0;
            return false;
        }

        private bool TryConstNonNegativeInt(int node, out int value)
        {
            if (TryConstInt(node, out value) && value >= 0) return true;
            value = 0;
            return false;
        }

        private void SetBinary(int node, SonolusFastOp fastOp, int argStart, SonolusFastOp[] fastOps, int[] fastA, int[] fastB)
        {
            fastOps[node] = fastOp;
            fastA[node] = Arguments[argStart];
            fastB[node] = Arguments[argStart + 1];
        }

        private void ClassifyFastGet(int block, int index, out SonolusFastOp fastOp, out int a, out int b)
        {
            a = index;
            b = 0;
            switch (block)
            {
                case SonolusPlayRuntime.TEMPORARY_MEMORY:
                    fastOp = SonolusFastOp.GetTemp;
                    return;
                case SonolusPlayRuntime.ENTITY_MEMORY:
                    fastOp = index < EntityMemoryLength ? SonolusFastOp.GetEntityMemory : SonolusFastOp.Generic;
                    return;
                case SonolusPlayRuntime.ENTITY_DATA:
                    fastOp = index < EntityDataLength ? SonolusFastOp.GetEntityData : SonolusFastOp.Generic;
                    return;
                case SonolusPlayRuntime.ENTITY_SHARED_MEMORY:
                    fastOp = index < EntitySharedMemoryLength ? SonolusFastOp.GetEntityShared : SonolusFastOp.Generic;
                    return;
                case SonolusPlayRuntime.LEVEL_MEMORY:
                    fastOp = SonolusFastOp.GetLevelMemory;
                    return;
                case SonolusPlayRuntime.LEVEL_DATA:
                    fastOp = SonolusFastOp.GetLevelData;
                    return;
                case SonolusPlayRuntime.RUNTIME_UPDATE:
                    fastOp = SonolusFastOp.GetRuntimeUpdate;
                    return;
                default:
                    int slot = SonolusPlayRuntime.GlobalBlockSlot(block);
                    if (slot >= 0)
                    {
                        fastOp = SonolusFastOp.GetGlobalBlock;
                        a = slot;
                        b = index;
                    }
                    else
                    {
                        fastOp = SonolusFastOp.Generic;
                    }

                    return;
            }
        }

        private void ClassifyFastSet(int block, int index, int exprNode, out SonolusFastOp fastOp, out int a, out int b)
        {
            a = index;
            b = exprNode;
            switch (block)
            {
                case SonolusPlayRuntime.TEMPORARY_MEMORY:
                    fastOp = SonolusFastOp.SetTemp;
                    return;
                case SonolusPlayRuntime.ENTITY_MEMORY:
                    fastOp = index < EntityMemoryLength ? SonolusFastOp.SetEntityMemory : SonolusFastOp.Generic;
                    return;
                case SonolusPlayRuntime.ENTITY_DATA:
                    fastOp = index < EntityDataLength ? SonolusFastOp.SetEntityData : SonolusFastOp.Generic;
                    return;
                case SonolusPlayRuntime.ENTITY_SHARED_MEMORY:
                    fastOp = index < EntitySharedMemoryLength ? SonolusFastOp.SetEntityShared : SonolusFastOp.Generic;
                    return;
                case SonolusPlayRuntime.LEVEL_MEMORY:
                    fastOp = SonolusFastOp.SetLevelMemory;
                    return;
                default:
                    fastOp = SonolusFastOp.Generic;
                    return;
            }
        }

        /// <summary>The archetype id for <paramref name="name"/>, or -1.</summary>
        public int ArchetypeId(string name) => _archetypeIds.TryGetValue(name, out int id) ? id : -1;

        /// <summary>
        /// Loads an engine from its play data JSON, configuration JSON and ROM (little-endian 32-bit floats).
        /// The JSON streams may be gzip-compressed.
        /// </summary>
        public static SonolusEngine Load(Stream playData, Stream configuration, byte[] rom)
        {
            if (playData == null) throw new ArgumentNullException(nameof(playData));
            JObject config = configuration == null ? null : SonolusEngineFile.ReadObject(configuration);
            using (var reader = SonolusEngineFile.OpenJson(playData))
            {
                var graph = new NodeGraph();
                var play = new JObject();
                Expect(reader, JsonToken.StartObject);
                while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
                {
                    string name = (string)reader.Value;
                    reader.Read();
                    if (name == "nodes") graph.Read(reader);
                    else play[name] = JToken.ReadFrom(reader);
                }

                if (graph.Ops.Count == 0) throw new InvalidDataException("The play data has no nodes.");
                return new SonolusEngine(graph, play, config, ReadRom(rom));
            }
        }

        private static float[] ReadRom(byte[] rom)
        {
            if (rom == null || rom.Length == 0) return Array.Empty<float>();
            if (rom.Length % 4 != 0) throw new InvalidDataException("The ROM length is not a multiple of four bytes.");
            var values = new float[rom.Length / 4];
            if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("The ROM is little-endian.");
            for (int i = 0; i < values.Length; i++) values[i] = BitConverter.ToSingle(rom, i * 4);

            return values;
        }

        private static IReadOnlyList<string> ReadNames(JToken items)
        {
            var names = new List<string>();
            if (!(items is JArray array)) return names;
            foreach (var item in array)
            {
                int id = (int)item["id"];
                while (names.Count <= id) names.Add(null);
                names[id] = (string)item["name"];
            }

            return names;
        }

        private static void Expect(JsonReader reader, JsonToken token)
        {
            if (!reader.Read() || reader.TokenType != token)
            {
                throw new InvalidDataException($"Expected {token} at {reader.Path}, found {reader.TokenType}.");
            }
        }

        private sealed class NodeGraph
        {
            public readonly List<SonolusOp> Ops = new List<SonolusOp>();
            public readonly List<double> Values = new List<double>();
            public readonly List<int> Starts = new List<int>();
            public readonly List<int> Counts = new List<int>();
            public readonly List<int> Arguments = new List<int>();

            public void Read(JsonTextReader reader)
            {
                if (reader.TokenType != JsonToken.StartArray) throw new InvalidDataException("nodes is not an array.");
                while (reader.Read() && reader.TokenType == JsonToken.StartObject) ReadNode(reader);
            }

            private void ReadNode(JsonTextReader reader)
            {
                int node = Ops.Count;
                var op = SonolusOp.Value;
                double value = 0;
                int start = Arguments.Count;
                bool hasFunction = false;
                while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
                {
                    string name = (string)reader.Value;
                    reader.Read();
                    switch (name)
                    {
                        case "value":
                            // Python writes large integers (the engine uses ±1e20 as infinity) without an exponent.
                            value = reader.Value is BigInteger big
                                ? (double)big
                                : Convert.ToDouble(reader.Value, System.Globalization.CultureInfo.InvariantCulture);
                            break;
                        case "func":
                            string function = (string)reader.Value;
                            if (!Enum.TryParse(function, false, out op) || op == SonolusOp.Value)
                            {
                                throw new NotSupportedException($"Node {node} calls unknown function {function}.");
                            }

                            hasFunction = true;
                            break;
                        case "args":
                            while (reader.Read() && reader.TokenType != JsonToken.EndArray)
                            {
                                int argument = Convert.ToInt32(reader.Value, System.Globalization.CultureInfo.InvariantCulture);
                                // Compiled engines list children before parents; evaluation relies on it only for
                                // the depth check, but a forward reference means the data is not what we expect.
                                if (argument >= node) throw new InvalidDataException($"Node {node} refers forward.");
                                Arguments.Add(argument);
                            }

                            break;
                        default:
                            reader.Skip();
                            break;
                    }
                }

                if (!hasFunction) op = SonolusOp.Value;
                Ops.Add(op);
                Values.Add(value);
                Starts.Add(start);
                Counts.Add(Arguments.Count - start);
            }
        }
    }

    /// <summary>Reading the JSON files Sonolus uses, which are often gzip-compressed.</summary>
    public static class SonolusEngineFile
    {
        public static JsonTextReader OpenJson(Stream stream)
        {
            var reader = new JsonTextReader(new StreamReader(Decompress(stream), Encoding.UTF8))
            {
                FloatParseHandling = FloatParseHandling.Double,
                DateParseHandling = DateParseHandling.None,
            };
            return reader;
        }

        public static JObject ReadObject(Stream stream)
        {
            using (var reader = OpenJson(stream))
            {
                return JObject.Load(reader);
            }
        }

        /// <summary>Wraps <paramref name="stream"/> in a gzip reader when it starts with the gzip magic bytes.</summary>
        public static Stream Decompress(Stream stream)
        {
            if (!stream.CanSeek)
            {
                var copy = new MemoryStream();
                stream.CopyTo(copy);
                copy.Position = 0;
                stream = copy;
            }

            long start = stream.Position;
            int first = stream.ReadByte();
            int second = stream.ReadByte();
            stream.Position = start;
            return first == 0x1f && second == 0x8b ? new GZipStream(stream, CompressionMode.Decompress) : stream;
        }
    }
}
