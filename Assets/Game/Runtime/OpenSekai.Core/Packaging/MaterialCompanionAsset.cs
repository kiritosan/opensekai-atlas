using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenSekai.MaterialPacks
{
    public sealed class CompanionSpeech
    {
        public string Id { get; set; }
        public string CharacterId { get; set; }
        public CompanionVoice[] Clips { get; set; }
    }

    public sealed class MaterialCompanionAsset
    {
        internal const int MAX_FILES = 64;

        public string File { get; set; }
        public Dictionary<string, string> Files { get; set; } = new(StringComparer.Ordinal);

        /// <summary>Decoded RGBA32 bytes of the textures the model references, summed once per file.</summary>
        public long TextureBytes { get; set; }
        public Dictionary<string, MaterialCompanionMotion> Motions { get; set; } = new(StringComparer.Ordinal);

        public MaterialCompanionMotion[] IdleStages { get; set; } = Array.Empty<MaterialCompanionMotion>();

        // One shared set or one per gameplay stage, including stage zero.
        public Dictionary<string, MaterialCompanionMotion>[] SceneMotions { get; set; } =
            Array.Empty<Dictionary<string, MaterialCompanionMotion>>();

        public CompanionTrigger[] Triggers { get; set; } = Array.Empty<CompanionTrigger>();
        public bool SongStages { get; set; }

        public MaterialCompanionAsset ForScene(int stage)
        {
            if (SceneMotions.Length == 0 || (uint)stage > IdleStages.Length) return this;
            var scene = (MaterialCompanionAsset)MemberwiseClone();
            scene.Motions = SceneMotions[SceneMotions.Length == 1 ? 0 : stage];
            scene.IdleStages = Array.Empty<MaterialCompanionMotion>();
            scene.SceneMotions = Array.Empty<Dictionary<string, MaterialCompanionMotion>>();
            scene.Triggers = Array.Empty<CompanionTrigger>();
            scene.ContinuousIdle = false;
            scene.Speech = Speech.Length == 0 ? Speech : new[] { SpeechAt(stage) };
            return scene;
        }

        public bool ResultsOnly { get; set; }
        public bool ContinuousIdle { get; set; }
        public CompanionSpeech[] Speech { get; set; } = Array.Empty<CompanionSpeech>();

        public CompanionSpeech SpeechAt(int stage) =>
            (uint)stage > IdleStages.Length || Speech.Length == 0 ? null : Speech[Speech.Length == 1 ? 0 : stage];

        internal bool IsValid()
        {
            if (File == null || !File.EndsWith(".model3.json", StringComparison.OrdinalIgnoreCase)
                || Files == null || Files.Count is < 2 or > MAX_FILES || !Files.ContainsKey(File) || Motions == null)
                return false;
            foreach (var item in Files)
            {
                MaterialPackManifest.CheckPath(item.Key);
                if ((!IsCubismFile(item.Key) && !item.Key.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    || item.Value?.Length != 64 || !item.Value.All(Uri.IsHexDigit))
                    return false;
            }
            if (IdleStages == null || IdleStages.Length > 8 || IdleStages.Any(stage => stage?.Loop == null ||
                !IsMotion(stage.Exit) || !IsMotion(stage.Entry) || !IsMotion(stage.Loop) || stage.Expression != null)) return false;
            if (Triggers == null || Triggers.Length > 32 || Triggers.Any(t => t?.Valid(this) != true)) return false;
            if (Speech == null || Speech.Length > 1 && Speech.Length != IdleStages.Length + 1 ||
                Speech.Any(bank => string.IsNullOrWhiteSpace(bank?.Id) || bank.Clips == null ||
                    bank.Clips.Length is < 1 or > 255 || bank.Clips.Any(c => c?.Valid() != true))) return false;
            if (SceneMotions == null || SceneMotions.Length > 1 && SceneMotions.Length != IdleStages.Length + 1 ||
                SceneMotions.Any(set => set == null || !set.TryGetValue("idle", out var idle) || idle?.Loop == null))
                return false;
            return Motions.Concat(SceneMotions.SelectMany(set => set)).All(item => MaterialHudSlots.IsCompanion("hud.companion." + item.Key)
                && item.Value != null && (item.Value.Exit == null || item.Key == "idle" && IsMotion(item.Value.Exit))
                && IsMotion(item.Value.Entry) && IsMotion(item.Value.Loop)
                && (item.Value.Expression == null || item.Value.Expression.EndsWith(".exp3.json", StringComparison.OrdinalIgnoreCase)
                    && Files.ContainsKey(item.Value.Expression))
                && (item.Value.Entry != null || item.Value.Loop != null || item.Value.Expression != null));
        }

        private static readonly string[] _extensions =
        {
            ".moc3", ".model3.json", ".motion3.json", ".physics3.json", ".pose3.json", ".userdata3.json",
            ".cdi3.json", ".exp3.json"
        };

        internal static bool IsCubismFile(string path) =>
            _extensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

        private bool IsMotion(string path) => path == null
            || path.EndsWith(".motion3.json", StringComparison.OrdinalIgnoreCase) && Files.ContainsKey(path);
    }

    public sealed class MaterialCompanionMotion
    {
        public string Exit { get; set; }
        public string Entry { get; set; }
        public string Loop { get; set; }
        public string Expression { get; set; }
    }
}
