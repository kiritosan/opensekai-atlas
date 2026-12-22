using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace OpenSekai.MaterialPacks
{
    public static partial class MaterialPackManifest
    {
        // Resolve logical asset names at import. Installed metadata stores only verified pack paths.
        private static JObject ExpandCrew(JObject spec)
        {
            Fields(spec, "file", "files", "crew");
            if (spec["crew"] is not JObject crew) throw CrewError(spec);
            Fields(crew, "version", "assets", "stages", "clock", "live", "performances", "triggers", "resultsOnly");
            if (Integer(crew["version"]) != 8 || Required(crew, "clock") is not ("song" or "automatic") ||
                crew["assets"] is not JObject assets || assets.Count is < 1 or > 64 ||
                crew["stages"] is not JArray stages || stages.Count is < 1 or > 9 ||
                crew["live"] is not JObject live || live["idle"] != null ||
                spec["files"] is not JArray files) throw CrewError(crew);
            foreach (var asset in assets.Properties())
                if (!_id.IsMatch(asset.Name) || asset.Name.Length > MAX_ID_LENGTH ||
                    !files.Any(f => f.Type == JTokenType.String && (string)f == Required(assets, asset.Name)))
                    throw CrewError(asset);

            JObject Resolve(JToken source)
            {
                if (source is not JObject bindings) throw CrewError(source);
                var resolved = new JObject();
                foreach (var binding in bindings.Properties())
                    resolved[binding.Name] = Required(assets, Id(bindings, binding.Name));
                return resolved;
            }

            var motions = new JObject();
            foreach (var action in live.Properties()) motions[action.Name] = Resolve(action.Value);
            var extra = new JArray();
            var scenes = new JArray();
            var voices = new JArray();
            foreach (var item in stages)
            {
                if (item is not JObject stage || stage["home"] is not JObject home || stage["result"] is not JObject result)
                    throw CrewError(item);
                Fields(stage, "idle", "home", "result", "voiceBank");
                var idle = Resolve(stage["idle"]);
                if (idle["loop"] == null) throw CrewError(stage);
                if (scenes.Count == 0) motions["idle"] = idle;
                else extra.Add(idle);
                var actions = new JObject();
                foreach (var pose in home.Properties().Concat(result.Properties()))
                {
                    bool award = pose.Name is "clear" or "fullCombo" or "allPerfect" or "failure";
                    if (award != (pose.Parent == result)) throw CrewError(pose);
                    actions[pose.Name] = Resolve(pose.Value);
                }
                scenes.Add(actions);
                if (stage["voiceBank"] != null) voices.Add(Required(stage, "voiceBank"));
            }
            var expanded = new JObject
            {
                ["file"] = Required(spec, "file"), ["files"] = files, ["motions"] = motions,
                ["idleStages"] = extra, ["sceneMotions"] = scenes,
                ["resultsOnly"] = crew["resultsOnly"] ?? new JValue(true),
                ["continuousIdle"] = crew["triggers"] is JArray rules && rules.Count > 0
            };
            if (voices.Count != 0)
            {
                if (voices.Count != stages.Count) throw CrewError(crew);
                expanded["speech"] = voices;
            }
            return expanded;
        }

        private static CompanionTrigger[] ParseTriggers(JObject crew)
        {
            if (crew["performances"] is not JObject sequences || sequences.Count > 32 ||
                crew["triggers"] is not JArray rules || rules.Count > 32) throw CrewError(crew);
            var performances = new Dictionary<string, CompanionStep[]>();
            foreach (var sequence in sequences.Properties())
            {
                if (sequence.Value is not JArray steps || steps.Count is < 1 or > 16) throw CrewError(sequence);
                performances.Add(sequence.Name, steps.Select(item =>
                {
                    if (item is not JObject step) throw CrewError(item);
                    Fields(step, "motion", "offset", "loops", "voice", "voiceDelay");
                    return new CompanionStep
                    {
                        Motion = Required((JObject)crew["assets"], Id(step, "motion")),
                        Offset = step["offset"] == null ? 0 : Number(step["offset"]),
                        Loops = step["loops"] == null ? 1 : Integer(step["loops"]),
                        Voice = step["voice"] == null ? null : Required(step, "voice"),
                        VoiceDelay = step["voiceDelay"] == null ? 0 : Number(step["voiceDelay"])
                    };
                }).ToArray());
            }
            var used = new HashSet<string>();
            var triggers = rules.Select(item =>
            {
                if (item is not JObject rule) throw CrewError(item);
                Fields(rule, "stage", "when", "value", "play", "maxPlays", "priority");
                string name = Id(rule, "play");
                if (!performances.TryGetValue(name, out var steps)) throw CrewError(item);
                used.Add(name);
                return new CompanionTrigger
                {
                    Stage = Integer(rule["stage"]), When = Required(rule, "when"), Steps = steps,
                    Value = rule["value"] == null ? 0 : Number(rule["value"]),
                    MaxPlays = rule["maxPlays"] == null ? 1 : Integer(rule["maxPlays"]),
                    Priority = rule["priority"] == null ? 0 : Integer(rule["priority"])
                };
            }).ToArray();
            if (used.Count != performances.Count) throw CrewError(crew);
            return triggers;
        }
    }
}
