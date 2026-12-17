using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenSekai.Shared.Localization;

namespace OpenSekai.Charts
{
    /// <summary>NextRUSH LevelData, retaining named entities and their native fields.</summary>
    public sealed class NextRushChart
    {
        public const int MAX_JSON_CHARACTERS = 32 * 1024 * 1024;
        public const int MAX_ENTITIES = 100000;
        public const double MAX_ABSOLUTE_TIME_SECONDS = 1000000;
        public double BgmOffset { get; }
        public IReadOnlyList<NextRushEntity> Entities { get; }
        public IReadOnlyDictionary<string, NextRushEntity> NamedEntities { get; }

        private NextRushChart(double offset, List<NextRushEntity> entities, Dictionary<string, NextRushEntity> named)
        {
            BgmOffset = offset;
            Entities = entities.AsReadOnly();
            NamedEntities = new System.Collections.ObjectModel.ReadOnlyDictionary<string, NextRushEntity>(named);
        }

        /// <summary>
        /// Reads LevelData the way the upstream engine imports it (sonolus.py <c>parse_level_data</c>): a later entity
        /// or field with the same name wins, a reference that names no entity means "none", and data values outside
        /// the range an enum or flag takes fall back to what upstream reads them as. Only malformed JSON, a missing
        /// archetype or entity list, and the size limits are refused.
        /// </summary>
        public static NextRushChart Parse(string json)
        {
            if (json == null || json.Length > MAX_JSON_CHARACTERS)
                throw new InvalidDataException(L.T("NextRUSH+ 谱面为空或超过大小限制。"));
            using var input = new StringReader(json);
            using var reader = new JsonTextReader(input) { MaxDepth = 32, DateParseHandling = DateParseHandling.None };
            var root = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Replace });
            if (reader.Read()) throw new InvalidDataException(L.T("NextRUSH+ 谱面包含多余的 JSON 内容。"));
            double offset = root["bgmOffset"] == null ? 0 : NextRushEntity.ReadNumber(root["bgmOffset"], "bgmOffset");
            if (!(root["entities"] is JArray array) || array.Count > MAX_ENTITIES)
                throw new InvalidDataException(L.T("NextRUSH+ entities 无效或数量超过限制。"));
            var entities = new List<NextRushEntity>(array.Count);
            var named = new Dictionary<string, NextRushEntity>(StringComparer.Ordinal);
            foreach (var token in array)
            {
                if (!(token is JObject entity)) throw new InvalidDataException(L.T("NextRUSH+ 实体必须为对象。"));
                var parsed = new NextRushEntity(entity);
                entities.Add(parsed);
                if (parsed.Name != null) named[parsed.Name] = parsed;
            }

            foreach (var entity in entities) entity.Normalize(named);
            return new NextRushChart(offset, entities, named);
        }
    }

    public sealed class NextRushEntity
    {
        private static readonly string[] _flags =
        {
            "isAttached", "isSeparator", "segmentThroughJudgeLine", "legacyHiddenPop", "hideNotes",
        };

        // Fields upstream imports as entity references. A plain number there is an index, and the 0 that
        // exporters write means "none".
        private static readonly string[] _references =
        {
            "next", "prev", "activeHead", "activeTail", "attachHead", "attachTail", "head", "tail", "segmentHead",
            "segmentTail", "left", "right", "first", "#TIMESCALE_GROUP", "firstCamera",
        };

        private readonly Dictionary<string, JObject> _data = new Dictionary<string, JObject>(StringComparer.Ordinal);
        public string Name { get; }
        public string Archetype { get; }
        public IEnumerable<string> Fields => _data.Keys;

        internal NextRushEntity(JObject entity)
        {
            if (entity["archetype"]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)entity["archetype"]))
                throw new InvalidDataException(L.T("NextRUSH+ 实体缺少 archetype。"));
            Archetype = (string)entity["archetype"];
            // Upstream keys entities by any string name; anything else leaves the entity unnamed.
            Name = entity["name"]?.Type == JTokenType.String ? (string)entity["name"] : null;
            if (!(entity["data"] is JArray data)) return;
            foreach (var token in data)
            {
                if (!(token is JObject field) || field["name"]?.Type != JTokenType.String) continue;
                string key = (string)field["name"];
                if (string.IsNullOrEmpty(key)) continue;
                // As upstream: a string ref makes the field a reference, otherwise its value (0 when absent) counts.
                if (field["ref"]?.Type == JTokenType.String)
                    _data[key] = new JObject { ["name"] = key, ["ref"] = field["ref"] };
                else
                    _data[key] = new JObject { ["name"] = key, ["value"] = field["value"] == null ? 0 : ReadNumber(field["value"], key) };
            }
        }

        /// <summary>The upstream import's reading of data that names nothing or falls outside its type.</summary>
        internal void Normalize(IReadOnlyDictionary<string, NextRushEntity> named)
        {
            foreach (var key in new List<string>(_data.Keys))
            {
                if (_data[key]["ref"] is JToken reference && !named.ContainsKey((string)reference)) _data.Remove(key);
            }

            foreach (var reference in _references)
            {
                if (_data.TryGetValue(reference, out var field) && field["ref"] == null) _data.Remove(reference);
            }

            // Flags import as booleans: any non-zero value is true.
            foreach (var flag in _flags)
            {
                if (_data.ContainsKey(flag)) SetValue(flag, Number(flag) != 0 ? 1 : 0);
            }

            ClampEnum("style", 8);
            ClampEnum("effectKind", 10);
            ClampEnum("direction", 5);
            ClampEnum("segmentLayer", 3);
            ClampEnum("segmentPresentation", 1);
            // An unknown curve keeps the default curve.
            if (_data.ContainsKey("connectorEase") && !IsInteger(Number("connectorEase"), 41)) _data.Remove("connectorEase");
            if (_data.ContainsKey("segmentAlpha")) SetValue("segmentAlpha", Math.Clamp(Number("segmentAlpha"), 0, float.MaxValue));
            // Upstream reads the attachment references only on attached notes.
            if (Number("isAttached") == 0)
            {
                _data.Remove("attachHead");
                _data.Remove("attachTail");
            }
        }

        private void ClampEnum(string field, int max)
        {
            if (_data.ContainsKey(field) && !IsInteger(Number(field), max)) SetValue(field, 0);
        }

        private static bool IsInteger(double value, int max) => value >= 0 && value <= max && value % 1 == 0;

        private void SetValue(string field, double value) => _data[field] = new JObject { ["name"] = field, ["value"] = value };

        public bool Has(string field) => _data.ContainsKey(field);
        /// <summary>The field's value; a reference reads as 0, an absent field as <paramref name="fallback"/>.</summary>
        public double Number(string field, double fallback = 0)
        {
            if (!_data.TryGetValue(field, out var data)) return fallback;
            return data["value"] == null ? 0 : ReadNumber(data["value"], field);
        }
        /// <summary>The named entity, or null when the field is absent or holds a value instead of a reference.</summary>
        public string Reference(string field)
        {
            // Upstream reads a plain value where it expects a reference as an entity index; 0 and the values our
            // exporters write mean "none".
            return _data.TryGetValue(field, out var data) && data["ref"]?.Type == JTokenType.String ? (string)data["ref"] : null;
        }
        internal static double ReadNumber(JToken token, string field)
        {
            if (token?.Type == JTokenType.Boolean) return (bool)token ? 1 : 0;
            if (token == null || (token.Type != JTokenType.Integer && token.Type != JTokenType.Float))
                throw new InvalidDataException(L.T("NextRUSH+ 字段需要数值：{0}", field));
            double result = (double)token;
            if (double.IsNaN(result) || double.IsInfinity(result)) throw new InvalidDataException(L.T("NextRUSH+ 数值必须有限：{0}", field));
            return result;
        }
    }
}
