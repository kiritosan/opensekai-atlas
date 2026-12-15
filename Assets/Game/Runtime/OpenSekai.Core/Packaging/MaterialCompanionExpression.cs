using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenSekai.Shared.Localization;

namespace OpenSekai.MaterialPacks
{
    public sealed class MaterialCompanionExpression
    {
        public sealed class Parameter
        {
            public string Id { get; }
            private readonly string _blend;
            private readonly float _value;

            internal Parameter(string id, string blend, float value)
            {
                Id = id;
                _blend = blend;
                _value = value;
            }

            public float Apply(float basis, float weight, float minimum, float maximum)
            {
                double target = _blend switch
                {
                    "Overwrite" => _value,
                    "Multiply" => (double)basis * _value,
                    _ => (double)basis + _value
                };
                return (float)Math.Clamp(basis + (target - basis) * Math.Clamp(weight, 0f, 1f), minimum, maximum);
            }
        }

        private readonly List<Parameter> _parameters = new();
        public IReadOnlyList<Parameter> Parameters => _parameters;
        public float FadeIn { get; private set; }

        public static MaterialCompanionExpression Decode(string json)
        {
            try
            {
                var source = JObject.Parse(json, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if (source["Parameters"] is not JArray parameters || parameters.Count > 1024)
                    throw new InvalidDataException(L.T("无效的 Cubism 表情参数列表"));
                var result = new MaterialCompanionExpression { FadeIn = source["FadeInTime"] == null ? 1 : Number(source["FadeInTime"]) };
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var token in parameters)
                {
                    if (token is not JObject item || item["Id"]?.Type != JTokenType.String ||
                        string.IsNullOrWhiteSpace((string)item["Id"]) || !seen.Add((string)item["Id"]))
                        throw new InvalidDataException(L.T("Cubism 表情参数缺少 ID 或 ID 重复"));
                    string blend = (string)item["Blend"] ?? "Add";
                    if (blend is not ("Add" or "Multiply" or "Overwrite"))
                        throw new InvalidDataException(L.T("未知的 Cubism 表情混合类型"));
                    result._parameters.Add(new Parameter((string)item["Id"], blend, Number(item["Value"])));
                }
                return result;
            }
            catch (Exception error) when (error is JsonException or ArgumentException or OverflowException or FormatException)
            {
                throw new InvalidDataException(L.T("无法读取 Cubism 表情"), error);
            }
        }

        private static float Number(JToken value)
        {
            if (value?.Type is not (JTokenType.Float or JTokenType.Integer) || !float.IsFinite((float)value))
                throw new InvalidDataException(L.T("表情参数需要有限数值"));
            return (float)value;
        }
    }
}
