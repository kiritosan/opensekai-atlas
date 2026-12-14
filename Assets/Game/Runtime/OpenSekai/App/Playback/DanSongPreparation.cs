using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using OpenSekai.Charts;
using OpenSekai.Infrastructure.Charts;
using OpenSekai.NextSekai;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Audio;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Packages;
using Sekai;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.App.Playback
{
    internal sealed class PreparedDanSong
    {
        public string Directory { get; }
        public string Title { get; }
        public string ScoreKey { get; }

        public bool Ranked { get; }
        public int PlayLevel { get; }

        internal PreparedDanSong(string directory, string title, string scoreKey, bool ranked = false, int playLevel = 0)
            => (Directory, Title, ScoreKey, Ranked, PlayLevel) = (directory, title, scoreKey, ranked, playLevel);
    }

    // Pin files, not decoded music clips. Only one song needs to occupy audio memory at a time.
    internal sealed class DanSongPreparation : IDisposable
    {
        private readonly string _directory;
        private readonly Dictionary<string, PreparedDanSong> _prepared = new();
        private readonly ChartConversionSettings _config;

        private readonly SonolusLevelInstaller _installer;

        internal DanSongPreparation(SonolusLevelInstaller installer, string root)
        {
            var config = ResourceCatalog.LiveBundleConfig.Load();
            if (config == null) throw new InvalidOperationException(L.T("打歌配置尚未就绪。"));
            _config = new ChartConversionSettings(config);
            _installer = installer;
            Directory.CreateDirectory(root);
            SongPackageStorage.RejectReparsePoint(root);
            // The service owns at most one preparation. Reclaim copies left by a killed process.
            foreach (string previous in Directory.GetDirectories(root))
                if (Guid.TryParseExact(Path.GetFileName(previous), "N", out _)) SongPackageManager.DeleteOwnedTree(previous);
            _directory = Path.Combine(root, Guid.NewGuid().ToString("N"));
        }

        internal async UniTask<PreparedDanSong> PrepareAsync(string link, CancellationToken token,
            SonolusHashMismatchPrompt confirmMismatch = null)
        {
            token.ThrowIfCancellationRequested();
            if (_prepared.TryGetValue(link, out var previous)) return previous;
            string local;
            string fallbackTitle;
            if (DanLibrarySong.TryParse(link, out var librarySong))
            {
                local = librarySong.FindInstalled(_installer.Packages)?.Entry.RootDirectory
                    ?? throw new InvalidDataException(librarySong.PageUrl != null
                        ? L.T("请打开来源网页下载对应版本，导入后重试。")
                        : L.T("请先将对应版本的曲包导入曲库。"));
                fallbackTitle = librarySong.Title;
            }
            else
            {
                if (!SonolusServerAddress.TryParse(link, out var address, out var level, out var error))
                    throw new InvalidDataException(error);
                local = _installer.FindPlayableInstalled(address, level)?.RootDirectory;
                if (local == null)
                {
                    var client = new SonolusClient(address);
                    var details = await client.GetLevelAsync(level, token);
                    var installed = await _installer.InstallAsync(client, details, null, token, confirmMismatch);
                    local = installed.RootDirectory;
                }
                fallbackTitle = level;
            }

            string pinned = Path.Combine(_directory, _prepared.Count.ToString(CultureInfo.InvariantCulture));
            var (copy, hash) = await Task.Run(() => Pin(local, pinned, librarySong, token), token);
            // Opened as a stream only to see that the music reads: the full decode ran on Unity's thread
            // for every song before the first could start, and was thrown away at once (X-D4).
            var clip = await PackageAudio.LoadClipAsync(copy, token, stream: true);
            if (clip == null) throw new InvalidDataException(L.T("无法读取曲目的音乐文件。"));
            UnityEngine.Object.Destroy(clip);
            string title = copy.Manifest.scoreTitle;
            var original = SongPackageStorage.LoadEntry(local);
            var verdict = await ChartRankLookup.ReadInstalledAsync(SongPackageSource.Read(original), original, hash);
            int playLevel = copy.Manifest.playLevel;
            var song = new PreparedDanSong(pinned, string.IsNullOrWhiteSpace(title) ? fallbackTitle : title,
                hash, verdict?.Matches(hash, playLevel) == true, playLevel);
            _prepared.Add(link, song);
            return song;
        }

        private (SongPackage, string) Pin(string source, string pinned, DanLibrarySong reference, CancellationToken token)
        {
            var package = SongPackageStorage.LoadEntry(source) ?? throw new InvalidDataException(L.T("曲包信息无效。"));
            Directory.CreateDirectory(pinned);
            var copy = new SongPackage(pinned, package.Manifest);
            File.Copy(package.ManifestPath, copy.ManifestPath);
            File.Copy(package.ScorePath, copy.ScorePath);
            File.Copy(package.AudioPath, copy.AudioPath);
            if (File.Exists(package.JacketPath)) File.Copy(package.JacketPath, copy.JacketPath);
            if (File.Exists(package.VideoPath)) File.Copy(package.VideoPath, copy.VideoPath);
            token.ThrowIfCancellationRequested();
            if (!HasPlayableNotes(copy))
                throw new InvalidDataException(L.T("该谱面没有可手动演奏的音符。"));
            string hash = SongPackageHash.Compute(copy.ScorePath);
            if (string.IsNullOrEmpty(hash)) throw new IOException(L.T("无法确认谱面版本。"));
            if (reference != null && (hash != reference.ScoreKey || !reference.MatchesAudio(copy.AudioPath)))
                throw new InvalidDataException(L.T("曲包内容已变化，请导入对应版本后重试。"));
            return (copy, hash);
        }

        internal bool HasPlayableNotes(SongPackage package)
        {
            if (!RuntimeChartLoader.IsNextRushChart(package))
                return RuntimeChartLoader.Load(package, _config, true, false).HasPlayableNotes;

            NextRushChart nextRush = NextRushChartLoader.ReadFile(package.ScorePath);
            NextRushCompatibilityReport report = NextRushCompatibility.Analyze(nextRush);
            if (NextSekaiEngineSwitch.Plays(report))
                return LoadStageScoredNotes(package.ScorePath);

            try
            {
                return NextRushChartLoader.Load(nextRush, _config, true, false).HasPlayableNotes;
            }
            catch (Exception e) when (NextSekaiEngineSwitch.TakesRefused(report))
            {
                Debug.Log("[Dan] The original engine refused the chart, so the Next SEKAI engine checks it: "
                    + e.GetType().Name + ": " + e.Message);
                return LoadStageScoredNotes(package.ScorePath);
            }
        }

        private static bool LoadStageScoredNotes(string scorePath)
        {
            using FileStream stream = File.OpenRead(scorePath);
            return OpenSekai.NextSekai.SonolusLevel.Load(stream).HasScoredNotes;
        }

        public void Dispose()
        {
            try { SongPackageManager.DeleteOwnedTree(_directory); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { Debug.LogWarning("[Dan] 临时曲包清理失败：" + e.Message); }
        }
    }
}
