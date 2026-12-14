using System;
using System.IO;
using OpenSekai.Charts;
using OpenSekai.Charts.Serialization;
using OpenSekai.Shared.Localization;
using Sekai;
using Sekai.Live;
using UnityEngine;
using OpenSekai.Shared.Conversion;
using OpenSekai.Shared.Packages;
using OpenSekai.Live.Conversion;

namespace OpenSekai.Infrastructure.Charts
{
    public static class ChartFileReader
    {
        public static ChartDocument Read(SongPackage package) => Read(package, null);

        internal static ChartDocument Read(SongPackage package, ChartConversionSettings? settings)
        {
            if (package == null || !File.Exists(package.ScorePath)) return null;
            return ReadFile(package.ScorePath, package.MusicId, settings);
        }

        public static ChartDocument ReadFile(string path, int musicId) => ReadFile(path, musicId, null);

        private static ChartDocument ReadFile(string path, int musicId, ChartConversionSettings? settings)
        {
            string text = File.ReadAllText(path);
            string extension = Path.GetExtension(path);
            if (string.Equals(extension, ".json", StringComparison.OrdinalIgnoreCase)) return ChartJson.Read(text, musicId);
            if (!string.Equals(extension, ".sus", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(extension, ".txt", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T("不支持的谱面格式：{0}", extension));

            // Match the old import: never bake mirror or generated hold-combo notes into source JSON.
            var config = settings ?? new ChartConversionSettings(ResourceCatalog.LiveBundleConfig.Load());
            var score = new SusRuntimeConverter().Convert(text, config, isNeedCombo: false, _isMirror: false);
            if (score == null || LiveUtility.CalculateTotalComboCount(score) == 0)
                throw new InvalidDataException(L.T("SUS 谱面没有可游玩的音符。"));
            var document = RuntimeChartImporter.FromMusicScore(score);
            document.MusicId = musicId;
            return document;
        }

        public static void Write(SongPackage package, ChartDocument document)
        {
            if (package == null || document == null) return;
            var copy = document.Copy();
            copy.MusicId = package.MusicId;
            Directory.CreateDirectory(package.RootDirectory);
            File.WriteAllText(package.ScorePath, ChartJson.Write(copy));
        }
    }
}
