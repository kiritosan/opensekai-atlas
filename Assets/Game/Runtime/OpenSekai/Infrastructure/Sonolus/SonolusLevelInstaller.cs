using OpenSekai.Shared.Storage;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenSekai.App.Playback;
using OpenSekai.Charts;
using OpenSekai.Infrastructure.Charts;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Packages;
using Sekai;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.Infrastructure.Sonolus
{
    /// <summary>Where a level stands against the local library.</summary>
    public enum SonolusInstallState
    {
        /// <summary>Not in the library.</summary>
        Missing,

        /// <summary>In the library, with the same chart, music and cover the server has now.</summary>
        Installed,

        /// <summary>In the library, but the server's assets have changed since.</summary>
        Outdated
    }

    /// <summary>A downloaded file whose SHA-1 differs from the one the server declared.</summary>
    public readonly struct SonolusHashMismatch
    {
        public SonolusHashMismatch(string item, string expected, string actual, bool optional)
        {
            Item = item;
            Expected = expected;
            Actual = actual;
            Optional = optional;
        }

        /// <summary>What the file is, as the player reads it: 谱面, 音乐 or 封面.</summary>
        public string Item { get; }

        public string Expected { get; }

        public string Actual { get; }

        /// <summary>Declining drops this file (the cover) instead of stopping the download.</summary>
        public bool Optional { get; }
    }

    /// <summary>
    /// Asks whether to keep a file that failed its SHA-1 check; true keeps the downloaded bytes.
    /// Without one, a mismatch stops the download.
    /// </summary>
    public delegate UniTask<bool> SonolusHashMismatchPrompt(SonolusHashMismatch mismatch, CancellationToken cancellationToken);

    /// <summary>
    /// Turns a Sonolus level into a native NextRUSH package in the library: downloads the chart
    /// data, music and cover, checks each against its SHA-1 when the server gives one, checks the
    /// chart parses, writes manifest.json and sonolus-source.json into a staging folder and hands
    /// it to <see cref="SongPackageManager.ImportFolder"/>. Nothing reaches the library unless every
    /// step passed. A small index (server + level name → package folder) answers "已下载" and
    /// "可更新" without scanning the library.
    /// </summary>
    public sealed class SonolusLevelInstaller
    {
        /// <summary>Sonolus engine identifier for NextRUSH+.</summary>
        public const string SUPPORTED_ENGINE = "NextRUSH_P";
        internal const string NEXT_SEKAI_ENGINE = "coconut-next-sekai-1";

        public const string SOURCE_FILE_NAME = "sonolus-source.json";
        public const string DATA_FILE_NAME = "level-data.json.gz";
        private const string INDEX_FILE_NAME = "sonolus-downloads.json";
        private const string UPDATE_MARKER_PREFIX = ".sonolus-update-";
        private const int IMPORTER_VERSION = 1;

        private const long MAX_DATA_BYTES = 32L * 1024 * 1024;
        private const long MAX_AUDIO_BYTES = 256L * 1024 * 1024;
        private const long MAX_COVER_BYTES = 16L * 1024 * 1024;

        private static readonly string[] _difficultyNames = { "easy", "normal", "hard", "expert", "master", "append" };
        private static SonolusLevelInstaller _shared;
        private const long TEMPORARY_PACKAGE_BUDGET = 128L * 1024 * 1024;
        private const int TEMPORARY_PACKAGE_LIMIT = 3;
        private static readonly LinkedList<(string Key, SonolusLevel Level, TemporarySongPackage Package)> _temporaryPackages =
            new LinkedList<(string, SonolusLevel, TemporarySongPackage)>();

        private readonly SongPackageManager _packages;
        internal SongPackageManager Packages => _packages;
        private readonly string _indexPath;
        private readonly string _stagingRoot;
        private Dictionary<string, IndexEntry> _index;

        public SonolusLevelInstaller(SongPackageManager packages, string indexDirectory, string stagingRoot)
        {
            _packages = packages ?? throw new ArgumentNullException(nameof(packages));
            _indexPath = Path.Combine(indexDirectory, INDEX_FILE_NAME);
            _stagingRoot = stagingRoot;
            TryRecoverPublication();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearTemporaryPackages()
        {
            foreach (var entry in _temporaryPackages)
                if (entry.Package.Audio != null) UnityEngine.Object.Destroy(entry.Package.Audio);
            _temporaryPackages.Clear();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RecoverOnStartup() => _ = Shared;

        /// <summary>Where the server pages keep downloaded covers; an install takes its cover from there when it can.</summary>
        internal string CoverCacheDirectory { get; set; } = SonolusCoverCache.DefaultDirectory;

        public static SonolusLevelInstaller Shared => _shared ?? (_shared = new SonolusLevelInstaller(
            SongPackageManager.Shared, Application.persistentDataPath, Path.Combine(Application.temporaryCachePath, "SonolusStaging")));

        /// <summary>Whether the game can load this level's chart; false explains why in <paramref name="reason"/>.</summary>
        public static bool IsSupported(SonolusLevel level, out string reason)
        {
            reason = null;
            if (level == null)
            {
                reason = "谱面信息缺失。";
                return false;
            }

            if (level.EngineName != SUPPORTED_ENGINE && level.EngineName != "next-rush" && level.EngineName != NEXT_SEKAI_ENGINE)
            {
                reason = "暂不支持 " + (level.EngineTitle ?? level.EngineName ?? "未知") + " 引擎的谱面。可读取 Next SEKAI、Next RUSH 和 NextRUSH+ 谱面。";
                return false;
            }

            if (level.Data == null || level.Bgm == null)
            {
                reason = "服务器没有提供谱面数据或音乐。";
                return false;
            }

            return true;
        }

        /// <summary>The library folder holding this level, or null when it is not downloaded (or was deleted since).</summary>
        public string FindInstalled(SonolusServerAddress server, string levelName)
        {
            return TryGetEntry(server, levelName, out IndexEntry entry) ? entry.Directory : null;
        }

        // A manifest can outlive a deleted score or audio file. Keep the index entry so publication
        // can replace the broken package, but treat it as a miss for actual playback and download.
        internal SongPackage FindPlayableInstalled(SonolusServerAddress server, string levelName)
        {
            var entry = SongPackageStorage.LoadEntry(FindInstalled(server, levelName));
            return entry != null && File.Exists(entry.ScorePath) && File.Exists(entry.AudioPath) ? entry : null;
        }

        /// <summary>
        /// <see cref="StateOf"/>, with a copy whose score or music was deleted since read as
        /// <see cref="SonolusInstallState.Missing"/>: nothing to play or keep, so a download fetches it
        /// again and replaces it (X-G2). Reads the package folder; for one level's page, not a list.
        /// </summary>
        internal SonolusInstallState PlayableStateOf(SonolusServerAddress server, SonolusLevel level)
        {
            SonolusInstallState state = StateOf(server, level);
            return state != SonolusInstallState.Missing && FindPlayableInstalled(server, level.Name) == null
                ? SonolusInstallState.Missing : state;
        }

        public SonolusInstallState StateOf(SonolusServerAddress server, SonolusLevel level)
        {
            if (level == null || !TryGetEntry(server, level.Name, out IndexEntry entry))
            {
                return SonolusInstallState.Missing;
            }

            bool sameVersion = entry.Version == level.Version;
            bool same = MatchesResource(entry.Data, level.Data, sameVersion)
                && MatchesResource(entry.Bgm, level.Bgm, sameVersion)
                && MatchesResource(entry.Cover, level.Cover, sameVersion);
            return same ? SonolusInstallState.Installed : SonolusInstallState.Outdated;
        }

        private static bool MatchesResource(SonolusSrl installed, SonolusSrl remote, bool sameVersion)
        {
            if (installed == null || remote == null) return installed == remote;
            if (!string.IsNullOrEmpty(installed.Hash) || !string.IsNullOrEmpty(remote.Hash))
                return string.Equals(installed.Hash, remote.Hash, StringComparison.OrdinalIgnoreCase);
            return sameVersion && string.Equals(installed.Url, remote.Url, StringComparison.Ordinal);
        }

        /// <summary>
        /// Downloads the level and adds it to the library. An outdated copy is replaced once the
        /// new one is in; an up-to-date copy is returned as is.
        /// </summary>
        /// <param name="progress">Overall progress 0–1 and what is happening, for the UI.</param>
        /// <param name="confirmMismatch">
        /// Asked when a file fails its SHA-1 check; null stops the download instead. A chart kept
        /// this way is never recorded as Ranked.
        /// </param>
        /// <returns>The package now in the library.</returns>
        public async UniTask<SongPackage> InstallAsync(SonolusClient client, SonolusLevelDetails details, Action<float, string> progress,
            CancellationToken cancellationToken, SonolusHashMismatchPrompt confirmMismatch = null)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));
            SonolusLevel level = details?.Level ?? throw new ArgumentNullException(nameof(details));
            if (!IsSupported(level, out string reason))
            {
                throw new SonolusException(reason);
            }

            SonolusServerAddress server = client.Address;
            SongPackage current = FindCurrentPackage(server, level);
            if (current != null)
            {
                await ObserveRankAsync(server, level, cancellationToken);
                progress?.Invoke(1f, "曲包已在曲库中");
                return current;
            }

            var cached = FindTemporary(server, level);
            // Bytes the player kept despite a mismatch are reused only by a caller that would have asked too.
            if (cached != null && (!cached.KeptMismatch || confirmMismatch != null))
            {
                SongPackage installed = await SaveDownloadedAsync(server, details, cached.ChartData, cached.AudioData,
                    cached.CoverData, !cached.ChartMismatch, progress, cancellationToken);
                ForgetTemporary(cached);
                return installed;
            }

            // Weights roughly follow typical sizes: the music dominates.
            progress?.Invoke(0f, "正在下载谱面…");
            byte[] data = await client.DownloadAsync(level.Data, MAX_DATA_BYTES,
                value => progress?.Invoke(0.1f * Known(value), "正在下载谱面…"), cancellationToken);
            bool chartVerified = await VerifyAsync(data, level.Data.Hash, "谱面", false, confirmMismatch, cancellationToken);
            await ReadDownloadedChartAsync(data, level, cancellationToken);

            progress?.Invoke(0.1f, "正在下载音乐…");
            byte[] audio = await client.DownloadAsync(level.Bgm, MAX_AUDIO_BYTES,
                value => progress?.Invoke(0.1f + 0.75f * Known(value), "正在下载音乐…"), cancellationToken);
            await VerifyAsync(audio, level.Bgm.Hash, "音乐", false, confirmMismatch, cancellationToken);
            if (AudioExtension(audio) == null) throw new SonolusException("音乐格式无法识别（仅支持 MP3 / OGG / WAV）。");

            (byte[] cover, _) = await DownloadCoverAsync(client, level, progress, confirmMismatch, cancellationToken);
            return await SaveDownloadedAsync(server, details, data, audio, cover, chartVerified, progress, cancellationToken);
        }

        /// <returns>The cover, or null when there is none to use; and whether it passed its SHA-1 check.</returns>
        private async UniTask<(byte[] Cover, bool Verified)> DownloadCoverAsync(SonolusClient client, SonolusLevel level,
            Action<float, string> progress, SonolusHashMismatchPrompt confirmMismatch, CancellationToken token)
        {
            if (level.Cover == null) return (null, true);
            try
            {
                string cacheDirectory = CoverCacheDirectory;
                byte[] cover = await UniTask.RunOnThreadPool(() => ReadCachedCover(cacheDirectory, client.Address, level.Cover), cancellationToken: token)
                    ?? await client.DownloadAsync(level.Cover, MAX_COVER_BYTES,
                        value => progress?.Invoke(0.85f + 0.1f * Known(value), "正在下载封面…"), token);
                bool verified = await VerifyAsync(cover, level.Cover.Hash, "封面", true, confirmMismatch, token);
                return (ImageExtension(cover) != null ? cover : null, verified);
            }
            catch (SonolusException exception)
            {
                Debug.LogWarning("[Sonolus] Cover skipped: " + exception.Message);
                return (null, true);
            }
        }

        internal async UniTask RestoreSbugaRankAsync(SonolusServerAddress server, string name, SongPackage package)
        {
            if (!ChartRankCache.IsSbuga(server) || !TryGetEntry(server, name, out var original)
                || original.Directory != package.RootDirectory || string.IsNullOrEmpty(original.Data?.Hash)) return;
            var level = SongPackageSource.ReadSavedLevel(package);
            if (level?.Name != name || !string.Equals(level.Data?.Hash, original.Data.Hash, StringComparison.OrdinalIgnoreCase)) return;
            await ObserveRankAsync(server, level, CancellationToken.None);
        }

        // Reuse the detail response when visiting an installed chart, including a withdrawn Staff Pick.
        internal async UniTask ObserveRankAsync(SonolusServerAddress server, SonolusLevel level, CancellationToken token)
        {
            string key = ChartRankCache.SonolusKey(server, level.Name);
            if (key == null) return;
            var installed = FindPlayableInstalled(server, level.Name);
            if (installed == null) return;
            var prior = ChartRankCache.Read(key);
            string hash = prior?.ScoreKey;
            bool ranked = ChartRankCache.IsRankedLevel(server, level);
            if (ranked && (hash == null || prior.DataHash != level.Data?.Hash))
            {
                try { hash = await ChartRankLookup.VerifyLocalAsync(installed, level); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { hash = null; }
            }
            token.ThrowIfCancellationRequested();
            if (ReferenceEquals(ChartRankCache.Read(key), prior))
                ChartRankCache.Save(key, ChartRankCache.FromLevel(server, level, ranked ? hash : null));
        }

        private async UniTask<SongPackage> SaveDownloadedAsync(SonolusServerAddress server, SonolusLevelDetails details,
            byte[] data, byte[] audio, byte[] cover, bool chartVerified, Action<float, string> progress, CancellationToken token)
        {
            string audioExtension = AudioExtension(audio);
            string coverExtension = cover == null ? null : ImageExtension(cover);
            progress?.Invoke(0.95f, "正在保存曲包…");
            string manifestJson = BuildManifest(details, audioExtension, coverExtension);
            string sourceJson = BuildSource(server, details);
            var installed = await StageAndPublishAsync(server, details.Level, staging =>
            {
                string chartPath = Path.Combine(staging, DATA_FILE_NAME);
                File.WriteAllBytes(chartPath, data);
                File.WriteAllBytes(Path.Combine(staging, "audio" + audioExtension), audio);
                if (coverExtension != null)
                    File.WriteAllBytes(Path.Combine(staging, "jacket" + coverExtension), cover);
                File.WriteAllText(Path.Combine(staging, SongPackageStorage.MANIFEST_FILE_NAME), manifestJson, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(staging, SOURCE_FILE_NAME), sourceJson, new UTF8Encoding(false));
            }, progress, token);
            string rankKey = ChartRankCache.SonolusKey(server, details.Level.Name);
            // A chart kept despite its SHA-1 is not the one the server ranked: no score key, so it reads Unranked.
            // ObserveRankAsync and the library's check compare the file with the server's hash again and agree.
            if (rankKey != null)
                ChartRankCache.Save(rankKey, ChartRankCache.FromLevel(server, details.Level, chartVerified ? _packages.ScoreKeyOf(installed) : null));
            return installed;
        }

        private static void ForgetTemporary(TemporarySongPackage package)
        {
            for (var node = _temporaryPackages.First; node != null; node = node.Next)
            {
                if (node.Value.Package != package) continue;
                _temporaryPackages.Remove(node);
                if (package.Audio != null) UnityEngine.Object.Destroy(package.Audio);
                return;
            }
        }

        internal static TemporarySongPackage FindTemporary(SonolusServerAddress server, SonolusLevel level)
        {
            string key = KeyOf(server, level.Name);
            for (var node = _temporaryPackages.Last; node != null; node = node.Previous)
            {
                var cached = node.Value;
                if (cached.Key != key || cached.Level.EngineName != level.EngineName || cached.Package.Audio == null) continue;
                bool sameVersion = cached.Level.Version == level.Version;
                if (!MatchesResource(cached.Level.Data, level.Data, sameVersion)
                    || !MatchesResource(cached.Level.Bgm, level.Bgm, sameVersion)
                    || !MatchesResource(cached.Level.Cover, level.Cover, sameVersion)) continue;

                _temporaryPackages.Remove(node);
                _temporaryPackages.AddLast(node);
                return cached.Package;
            }

            return null;
        }

        internal async UniTask<TemporarySongPackage> LoadTemporaryAsync(SonolusClient client, SonolusLevelDetails details,
            Action<float, string> progress, CancellationToken token, SonolusHashMismatchPrompt confirmMismatch = null)
        {
            SonolusLevel level = details?.Level;
            if (!IsSupported(level, out string reason)) throw new SonolusException(reason);
            token.ThrowIfCancellationRequested();

            var cached = FindTemporary(client.Address, level);
            bool ranked = ChartRankCache.IsRankedLevel(client.Address, level);
            if (cached != null && (!cached.KeptMismatch || confirmMismatch != null))
            {
                cached.Ranked = ranked && !cached.ChartMismatch && cached.Metadata.Manifest.playLevel == (int)Math.Round(level.Rating);
                return cached;
            }

            progress?.Invoke(0f, "正在加载谱面…");
            byte[] data = await client.DownloadAsync(level.Data, MAX_DATA_BYTES,
                value => progress?.Invoke(0.2f * Known(value), "正在加载谱面…"), token);
            bool chartVerified = await VerifyAsync(data, level.Data.Hash, "谱面", false, confirmMismatch, token);
            var chart = await ReadDownloadedChartAsync(data, level, token);

            progress?.Invoke(0.2f, "正在加载音乐…");
            var audio = await client.DownloadAudioAsync(level.Bgm, MAX_AUDIO_BYTES,
                value => progress?.Invoke(0.2f + 0.65f * Known(value), "正在加载音乐…"), token);
            try
            {
                bool audioVerified = await VerifyAsync(audio.Data, level.Bgm.Hash, "音乐", false, confirmMismatch, token);
                (byte[] cover, bool coverVerified) = await DownloadCoverAsync(client, level, progress, confirmMismatch, token);
                token.ThrowIfCancellationRequested();
                string extension = AudioExtension(audio.Data);
                var metadata = new SongPackage(null, CreateManifest(details, extension, null));
                using var sha = SHA256.Create();
                string chartHash = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
                var package = new TemporarySongPackage(metadata, chart, chartHash, audio.Clip, data, audio.Data, cover)
                {
                    Ranked = ranked && chartVerified,
                    ChartMismatch = !chartVerified,
                    KeptMismatch = !(chartVerified && audioVerified && coverVerified)
                };
                RememberTemporary(client.Address, level, package);
                return package;
            }
            catch
            {
                UnityEngine.Object.Destroy(audio.Clip);
                throw;
            }
        }

        // The caller checks the SHA-1 first.
        private static async UniTask<NextRushChart> ReadDownloadedChartAsync(byte[] data, SonolusLevel level, CancellationToken token)
        {
            bool checkGameplay = level.EngineName == NEXT_SEKAI_ENGINE;
            var settings = checkGameplay ? new ChartConversionSettings(ResourceCatalog.LiveBundleConfig.Load()) : default;
            return await UniTask.RunOnThreadPool(() =>
            {
                using var stream = new MemoryStream(data, writable: false);
                try
                {
                    var chart = NextRushChartLoader.Read(stream);
                    var report = NextRushCompatibility.Analyze(chart);
                    // A dynamic-stage chart is played by its own engine, which runs the upstream play mode as is;
                    // the original engine's compiler would only reject it.
                    if (checkGameplay && !NextSekaiEngineSwitch.Plays(report))
                    {
                        RuntimeChartDefinition compiled;
                        try
                        {
                            // Use the play compiler: entity preflight alone misses elevated notes and invalid connector graphs.
                            compiled = NextRushChartLoader.Load(chart, settings, showPair: true, isMirror: false);
                        }
                        catch (Exception e) when (e is not OperationCanceledException && NextSekaiEngineSwitch.TakesRefused(report))
                        {
                            // The Next SEKAI engine plays what the original engine refuses (PlayService.PrepareChart).
                            return chart;
                        }

                        if (!compiled.HasPlayableNotes && compiled.Score?.HasVisualNotes != true)
                            throw new SonolusException("这张谱面没有可游玩的音符。");
                    }
                    return chart;
                }
                catch (Exception e) when (e is InvalidDataException or IOException or JsonException or DecoderFallbackException)
                {
                    throw new SonolusException(e.Message);
                }
            }, cancellationToken: token);
        }

        internal static void RememberTemporary(SonolusServerAddress server, SonolusLevel level, TemporarySongPackage package)
        {
            _temporaryPackages.AddLast((KeyOf(server, level.Name), level, package));

            long retainedBytes = 0;
            foreach (var entry in _temporaryPackages)
                retainedBytes += entry.Package.RetainedBytes;

            while (_temporaryPackages.Count > TEMPORARY_PACKAGE_LIMIT
                || (_temporaryPackages.Count > 1 && retainedBytes > TEMPORARY_PACKAGE_BUDGET))
            {
                var oldest = _temporaryPackages.First.Value.Package;
                _temporaryPackages.RemoveFirst();
                retainedBytes -= oldest.RetainedBytes;
                if (oldest.Audio != null) UnityEngine.Object.Destroy(oldest.Audio);
            }
        }

        internal async UniTask<SongPackage> StageAndPublishAsync(SonolusServerAddress server, SonolusLevel level,
            Action<string> writePackage, Action<float, string> progress, CancellationToken cancellationToken)
        {
            string staging = Path.Combine(_stagingRoot, Guid.NewGuid().ToString("N"));
            try
            {
                try
                {
                    await UniTask.RunOnThreadPool(() =>
                    {
                        Directory.CreateDirectory(staging);
                        writePackage(staging);
                    }, cancellationToken: cancellationToken);
                }
                catch (Exception exception) when (!(exception is OperationCanceledException) && !(exception is SonolusException))
                {
                    throw new SonolusException("谱面数据无效：" + exception.Message);
                }
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Invoke(0.98f, "正在将曲包加入曲库…");
                cancellationToken.ThrowIfCancellationRequested();
                SongPackage installed = FindCurrentPackage(server, level) ?? PublishPackage(staging, server, level, ownsDownloadStage: true);
                progress?.Invoke(1f, "曲包已加入曲库");
                return installed;
            }
            finally
            {
                TryDelete(staging);
            }
        }

        private SongPackage FindCurrentPackage(SonolusServerAddress server, SonolusLevel level)
        {
            return StateOf(server, level) == SonolusInstallState.Installed
                ? FindPlayableInstalled(server, level.Name) : null;
        }

        internal SongPackage PublishPackage(string staging, SonolusServerAddress server, SonolusLevel level, bool ownsDownloadStage = false)
        {
            SongPackage installed;
            try
            {
                installed = PreparePublish(staging, server, level, ownsDownloadStage);
                CommitPublication(server, level, installed);
            }
            catch (Exception exception)
            {
                TryRecoverPublication();
                throw new SonolusException("无法保存下载记录：" + exception.Message);
            }

            TryRecoverPublication();
            return installed;
        }

        private string PendingPath => _indexPath + ".pending";

        // Phase one publishes the files while the durable index still selects the old edition.
        internal SongPackage PreparePublish(string staging, SonolusServerAddress server, SonolusLevel level, bool ownsDownloadStage = false)
        {
            RecoverPublication();
            if (File.Exists(_indexPath)) _index = ReadIndexFile(repair: true);
            string previous = FindInstalled(server, level.Name);
            if (previous != null) previous = _packages.RequirePackageDirectory(previous);
            string key = KeyOf(server, level.Name);
            if (previous == null && LoadIndex().ContainsKey(key))
            {
                // A package removed from the library has no recoverable old edition.
                var remaining = new Dictionary<string, IndexEntry>(_index, StringComparer.Ordinal);
                remaining.Remove(key);
                SaveIndex(remaining);
                _index = remaining;
            }
            SongPackage planned = _packages.PlanFolderImport(staging) ?? throw new SonolusException("无法加入曲库。");
            Guid operation = Guid.NewGuid();
            var pending = new Publication
            {
                Id = operation.ToString("N"),
                Key = key,
                Previous = previous == null ? null : Path.GetFileName(previous),
                Incoming = Path.GetFileName(planned.RootDirectory)
            };
            if (ownsDownloadStage) pending.DownloadStage = Path.GetFileName(staging);
            AtomicFile.WriteAllText(PendingPath, JsonConvert.SerializeObject(pending));
            if (previous != null) Stamp(previous, pending.Id);
            return _packages.PublishFolder(staging, planned, operation, copy => Stamp(copy, pending.Id));
        }

        private static void Stamp(string directory, string id)
        {
            string marker = Path.Combine(directory, UPDATE_MARKER_PREFIX + id);
            SongPackageStorage.RejectReparsePoint(marker);
            AtomicFile.WriteAllText(marker, id);
        }

        private static bool HasStamp(string directory, string id)
        {
            if (directory == null) return false;
            string marker = Path.Combine(directory, UPDATE_MARKER_PREFIX + id);
            SongPackageStorage.RejectReparsePoint(marker);
            return File.Exists(marker) && File.ReadAllText(marker) == id;
        }

        private void TryRecoverPublication()
        {
            try
            {
                RecoverPublication();
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Sonolus] Update cleanup will be retried: " + exception.Message);
            }
        }

        private string PackagePath(string name)
        {
            SongPackageStorage.ValidatePathComponent(name, nameof(name));
            return _packages.RequirePackageDirectory(Path.Combine(_packages.RootDirectory, name));
        }

        private void RecoverPublication()
        {
            if (!File.Exists(PendingPath)) return;
            var pending = JsonConvert.DeserializeObject<Publication>(File.ReadAllText(PendingPath));
            if (pending == null || !Guid.TryParseExact(pending.Id, "N", out Guid operation) || string.IsNullOrEmpty(pending.Key))
                throw new InvalidDataException("更新记录无效。");
            string incoming = PackagePath(pending.Incoming);
            string previous = pending.Previous == null ? null : PackagePath(pending.Previous);
            if (previous != null && _packages.PathsEqual(previous, incoming))
                throw new InvalidDataException("更新记录中的曲包目录重复。");

            // Read strictly from disk. A corrupt or unavailable index cannot authorize deletion.
            var index = ReadIndexFile();
            string active = index.TryGetValue(pending.Key, out var selected) ? selected.Directory : null;
            bool committed = active != null && _packages.PathsEqual(active, incoming);
            bool previousSelected = active == null ? previous == null : previous != null && _packages.PathsEqual(active, previous);
            if (!committed && !previousSelected)
                throw new InvalidDataException("下载索引与更新记录不一致。");
            string keep = committed ? incoming : previous;
            string discard = committed ? previous : incoming;
            if (keep != null && SongPackageStorage.LoadEntry(keep) == null)
                throw new InvalidDataException("索引指向的曲包无法读取。");

            string retired = _packages.ImportStagingPath(operation);
            if (discard != null && HasStamp(discard, pending.Id))
            {
                foreach (var record in index.Values)
                {
                    if (_packages.PathsEqual(record.Directory, discard))
                        throw new InvalidDataException("待清理曲包仍被下载索引引用。");
                }
                // Rename first so interruption during recursive cleanup never loses ownership evidence.
                Directory.Move(discard, retired);
            }
            SongPackageManager.DeleteOwnedTree(retired);
            if (discard != null) _packages.RefreshCachedDirectory(discard);
            if (keep != null) _packages.RefreshCachedDirectory(keep);
            if (HasStamp(keep, pending.Id)) File.Delete(Path.Combine(keep, UPDATE_MARKER_PREFIX + pending.Id));
            if (pending.DownloadStage != null)
            {
                if (!Guid.TryParseExact(pending.DownloadStage, "N", out _)) throw new InvalidDataException("无效的暂存目录。");
                SongPackageStorage.RejectReparsePoint(_stagingRoot);
                SongPackageManager.DeleteOwnedTree(Path.Combine(_stagingRoot, pending.DownloadStage));
            }
            File.Delete(PendingPath);
            _index = index;
        }

        private sealed class Publication
        {
            public string Id, Key, Previous, Incoming, DownloadStage;
        }

        /// <summary>The manifest of the package, mapped from the level's fields.</summary>
        internal static string BuildManifest(SonolusLevelDetails details, string audioExtension, string coverExtension) =>
            JsonConvert.SerializeObject(CreateManifest(details, audioExtension, coverExtension), Formatting.Indented);

        private static SongPackageManifest CreateManifest(SonolusLevelDetails details, string audioExtension, string coverExtension)
        {
            SonolusLevel level = details.Level;
            var manifest = new SongPackageManifest
            {
                formatVersion = 1,
                id = SongPackageStorage.GenerateShortId(),
                chartFormat = NextRushChartLoader.FORMAT,
                title = level.Title,
                scoreTitle = level.Title,
                composer = level.Artists,
                userName = level.Author,
                description = SonolusText.Localize(details.Description),
                playLevel = (int)Math.Round(level.Rating),
                musicDifficultyType = DifficultyOf(level),
                audioFileName = "audio" + audioExtension,
                jacketFileName = coverExtension != null ? "jacket" + coverExtension : string.Empty,
                scoreFileName = DATA_FILE_NAME,
                videoFileName = string.Empty,
                fillerSec = 0f,
                secForMusicScoreMaker = 0
            };
            manifest.Normalize();
            if (coverExtension == null)
            {
                manifest.jacketFileName = string.Empty;
            }

            return manifest;
        }

        /// <summary>
        /// The difficulty class a tag names (a text constant such as <c>#EXPERT</c>, or plain
        /// "Master" as Sbuga writes it); master when no tag names one, since the protocol has no
        /// such field.
        /// </summary>
        internal static string DifficultyOf(SonolusLevel level)
        {
            if (level?.Tags != null)
            {
                foreach (SonolusTag tag in level.Tags)
                {
                    string name = DifficultyNamed(tag.Title);
                    if (name != null)
                    {
                        return name;
                    }
                }
            }

            return "master";
        }

        /// <summary>The difficulty class a tag title names, in lower case, or null.</summary>
        internal static string DifficultyNamed(string tagTitle)
        {
            string title = tagTitle?.Trim();
            if (title != null && title.Length > 1 && title[0] == '#')
            {
                title = title.Substring(1);
            }

            foreach (string name in _difficultyNames)
            {
                if (string.Equals(title, name, StringComparison.OrdinalIgnoreCase))
                {
                    return name;
                }
            }

            return null;
        }

        private static string BuildSource(SonolusServerAddress server, SonolusLevelDetails details)
        {
            SonolusLevel level = details.Level;
            var source = new JObject
            {
                ["server"] = server.BaseUrl,
                ["name"] = level.Name,
                ["version"] = level.Version,
                ["engine"] = level.EngineName,
                ["engineVersion"] = level.EngineVersion,
                ["dataHash"] = level.Data?.Hash,
                ["bgmHash"] = level.Bgm?.Hash,
                ["coverHash"] = level.Cover?.Hash,
                ["importer"] = "OpenSekaiAtlas/" + IMPORTER_VERSION,
                ["downloadedAtUtc"] = DateTimeOffset.UtcNow.ToString("o"),
                ["details"] = details.Raw
            };
            return source.ToString(Formatting.Indented);
        }

        internal static string AudioExtension(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 12) return null;
            if (bytes[0] == (byte)'I' && bytes[1] == (byte)'D' && bytes[2] == (byte)'3') return ".mp3";
            if (bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0) return ".mp3";
            if (bytes[0] == (byte)'O' && bytes[1] == (byte)'g' && bytes[2] == (byte)'g' && bytes[3] == (byte)'S') return ".ogg";
            if (bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'
                && bytes[8] == (byte)'W' && bytes[9] == (byte)'A' && bytes[10] == (byte)'V' && bytes[11] == (byte)'E') return ".wav";
            return null;
        }

        internal static string ImageExtension(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 8) return null;
            if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return ".png";
            if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return ".jpg";
            return null;
        }

        internal static string Sha1Hex(byte[] bytes)
        {
            using (SHA1 sha = SHA1.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var text = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash)
                {
                    text.Append(b.ToString("x2"));
                }

                return text.ToString();
            }
        }

        /// <summary>
        /// Checks <paramref name="bytes"/> against the server's SHA-1. On a mismatch the player is
        /// asked through <paramref name="confirmMismatch"/>; without one, or when they decline, it throws.
        /// </summary>
        /// <returns>True when the bytes match (or the server gave no hash); false when they were kept despite a mismatch.</returns>
        // A cover the server pages kept, unless its bytes are not the ones the level names (then it is downloaded again).
        private static byte[] ReadCachedCover(string directory, SonolusServerAddress server, SonolusSrl cover)
        {
            byte[] bytes = SonolusCoverCache.TryRead(directory, server, cover);
            if (bytes == null || ImageExtension(bytes) == null)
            {
                return null;
            }

            return string.IsNullOrEmpty(cover.Hash) || string.Equals(Sha1Hex(bytes), cover.Hash, StringComparison.OrdinalIgnoreCase)
                ? bytes
                : null;
        }

        private static async UniTask<bool> VerifyAsync(byte[] bytes, string expected, string what, bool optional,
            SonolusHashMismatchPrompt confirmMismatch, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(expected))
            {
                return true;
            }

            string actual = await UniTask.RunOnThreadPool(() => Sha1Hex(bytes), cancellationToken: cancellationToken);
            if (string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var failure = new SonolusException(what + "校验失败（SHA-1 不一致），请重试。");
            if (confirmMismatch == null || !await confirmMismatch(new SonolusHashMismatch(what, expected, actual, optional), cancellationToken))
            {
                throw failure;
            }

            cancellationToken.ThrowIfCancellationRequested();
            Debug.LogWarning("[Sonolus] Kept " + what + " despite SHA-1 mismatch: expected " + expected + ", got " + actual);
            return false;
        }

        private static float Known(float value) => value < 0f ? 0f : value;

        private static void TryDelete(string directory)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Sonolus] Could not clean up " + directory + ": " + exception.Message);
            }
        }

        // ---------------------------------------------------------------- index

        private static string KeyOf(SonolusServerAddress server, string levelName) => server.Key + "|" + levelName;

        private bool TryGetEntry(SonolusServerAddress server, string levelName, out IndexEntry entry)
        {
            entry = null;
            if (server == null || string.IsNullOrEmpty(levelName))
            {
                return false;
            }

            Dictionary<string, IndexEntry> index = LoadIndex();
            if (!index.TryGetValue(KeyOf(server, levelName), out entry) || entry == null || string.IsNullOrEmpty(entry.Directory))
            {
                return false;
            }

            // The package may have been deleted from the library. The next successful install replaces this entry.
            if (!File.Exists(Path.Combine(entry.Directory, SongPackageStorage.MANIFEST_FILE_NAME)))
            {
                entry = null;
                return false;
            }

            return true;
        }

        internal void CommitPublication(SonolusServerAddress server, SonolusLevel level, SongPackage installed)
        {
            var updated = new Dictionary<string, IndexEntry>(ReadIndexFile(), StringComparer.Ordinal)
            {
                [KeyOf(server, level.Name)] = new IndexEntry
                {
                    Directory = installed.RootDirectory,
                    Data = level.Data,
                    Bgm = level.Bgm,
                    Cover = File.Exists(installed.JacketPath) ? level.Cover : null,
                    Version = level.Version
                }
            };
            SaveIndex(updated);
            _index = updated;
        }

        private Dictionary<string, IndexEntry> LoadIndex()
        {
            if (_index != null)
            {
                return _index;
            }

            try
            {
                _index = ReadIndexFile();
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Sonolus] Download index unreadable: " + exception.Message);
                return new Dictionary<string, IndexEntry>(StringComparer.Ordinal);
            }

            return _index;
        }

        private Dictionary<string, IndexEntry> ReadIndexFile(bool repair = false)
        {
            var entries = new Dictionary<string, IndexEntry>(StringComparer.Ordinal);
            string json;
            try { json = File.ReadAllText(_indexPath); }
            catch (FileNotFoundException) { return entries; }
            catch (DirectoryNotFoundException) { return entries; }
            JObject root;
            bool damaged = false;
            try { root = JObject.Parse(json); }
            catch (JsonReaderException) when (repair)
            {
                root = new JObject();
                damaged = true;
            }
            foreach (var pair in root.Properties())
            {
                if (pair.Value is not JObject value || string.IsNullOrEmpty(Json.String(value, "directory")))
                {
                    if (!repair) throw new InvalidDataException("下载索引包含无效的曲包记录。");
                    damaged = true;
                    continue;
                }
                entries[pair.Name] = new IndexEntry
                {
                    Directory = Json.String(value, "directory"),
                    Data = SonolusSrl.From(value["data"]),
                    Bgm = SonolusSrl.From(value["bgm"]),
                    Cover = SonolusSrl.From(value["cover"]),
                    Version = (int)Json.Number(value, "version")
                };
            }
            if (damaged)
            {
                string backup = _indexPath + "." + Guid.NewGuid().ToString("N") + ".bak";
                File.Copy(_indexPath, backup);
                SaveIndex(entries);
                Debug.LogWarning("[Sonolus] 已保留受损下载索引 " + backup + "，已恢复有效记录 " + entries.Count);
            }
            return entries;
        }

        private void SaveIndex(Dictionary<string, IndexEntry> index)
        {
            var json = new JObject();
            foreach (KeyValuePair<string, IndexEntry> pair in index)
            {
                json[pair.Key] = new JObject
                {
                    ["directory"] = pair.Value.Directory,
                    ["data"] = ResourceJson(pair.Value.Data),
                    ["bgm"] = ResourceJson(pair.Value.Bgm),
                    ["cover"] = ResourceJson(pair.Value.Cover),
                    ["version"] = pair.Value.Version
                };
            }
            AtomicFile.WriteAllText(_indexPath, json.ToString(Formatting.Indented));
        }

        private static JObject ResourceJson(SonolusSrl resource) => resource == null ? null
            : new JObject { ["hash"] = resource.Hash, ["url"] = resource.Url };

        private sealed class IndexEntry
        {
            internal string Directory;
            internal SonolusSrl Data;
            internal SonolusSrl Bgm;
            internal SonolusSrl Cover;
            internal int Version;
        }
    }
}
