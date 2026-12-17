using OpenSekai.Shared.Storage;
using System;
using System.Collections.Generic;
using System.Globalization;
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
using OpenSekai.Shared.Localization;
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

        /// <summary>In the library, matching the server's current resource declarations.</summary>
        Installed,

        /// <summary>In the library, but the server's assets have changed since.</summary>
        Outdated,

        /// <summary>The user accepted bytes that did not match a download's SHA-1.</summary>
        NeedsRepair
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
        /// <summary>The same upstream Next SEKAI engine under its repository name, as sonolus.sekai.best serves it.</summary>
        internal const string NEXT_SEKAI_ENGINE_UPSTREAM = "next-sekai";

        public const string SOURCE_FILE_NAME = "sonolus-source.json";
        public const string DATA_FILE_NAME = "level-data.json.gz";
        private const string INDEX_FILE_NAME = "sonolus-downloads.json";
        private const string DOWNLOAD_DIRECTORY = "downloads";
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
                reason = L.T("谱面信息缺失。");
                return false;
            }

            if (level.EngineName != SUPPORTED_ENGINE && level.EngineName != "next-rush" && !IsNextSekaiEngine(level.EngineName))
            {
                reason = L.T("暂不支持 {0} 引擎的谱面。可读取 Next SEKAI、Next RUSH 和 NextRUSH+ 谱面。", level.EngineTitle ?? level.EngineName ?? L.T("未知"));
                return false;
            }

            if (level.Data == null || level.Bgm == null)
            {
                reason = L.T("服务器没有提供谱面数据或音乐。");
                return false;
            }

            return true;
        }

        private static bool IsNextSekaiEngine(string engineName) =>
            engineName == NEXT_SEKAI_ENGINE || engineName == NEXT_SEKAI_ENGINE_UPSTREAM;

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
                && (!entry.CoverObserved && entry.Cover == null || MatchesResource(entry.Cover, level.Cover, sameVersion));
            if (!same) return SonolusInstallState.Outdated;
            return entry.NeedsRepair == true ? SonolusInstallState.NeedsRepair : SonolusInstallState.Installed;
        }

        /// <summary>
        /// Checks a copy installed before the index recorded repairs: a score or music file that is not the one the
        /// server declares needs repair. The cover is optional and never does. The result is saved, so each copy is
        /// hashed once.
        /// </summary>
        internal async UniTask CheckLegacyInstallationAsync(SonolusServerAddress server, SonolusLevel level, CancellationToken token)
        {
            if (StateOf(server, level) != SonolusInstallState.Installed
                || !TryGetEntry(server, level.Name, out IndexEntry entry) || entry.NeedsRepair.HasValue) return;

            var package = FindPlayableInstalled(server, level.Name);
            if (package == null) return;
            string directory = entry.Directory;
            bool mismatch = await UniTask.RunOnThreadPool(() =>
                HasDifferentHash(package.ScorePath, level.Data?.Sha1)
                || HasDifferentHash(package.AudioPath, level.Bgm?.Sha1),
                cancellationToken: token);
            token.ThrowIfCancellationRequested();
            RecordRepairCheck(server, level.Name, directory, mismatch);
        }

        // Written on the entry as it is now: the index may have been read again or replaced while the files were hashed.
        private void RecordRepairCheck(SonolusServerAddress server, string levelName, string directory, bool mismatch)
        {
            try
            {
                var updated = new Dictionary<string, IndexEntry>(ReadIndexFile(), StringComparer.Ordinal);
                if (!updated.TryGetValue(KeyOf(server, levelName), out IndexEntry entry) || entry == null
                    || entry.Directory != directory || entry.NeedsRepair.HasValue) return;
                entry.NeedsRepair = mismatch;
                SaveIndex(updated);
                _index = updated;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is InvalidDataException || exception is JsonException)
            {
                Debug.LogWarning("[Sonolus] Could not record the repair check: " + exception.Message);
            }
        }

        private static bool HasDifferentHash(string path, string expected)
        {
            if (string.IsNullOrEmpty(expected)) return false;
            try
            {
                using var stream = File.OpenRead(path);
                using var sha = SHA1.Create();
                return !string.Equals(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", ""), expected,
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return true;
            }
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

            // Before any request: an update record that cannot be finished would otherwise fail this install only after
            // everything was downloaded, every time (P2-5).
            RecoverOrQuarantinePublication();
            SonolusServerAddress server = client.Address;
            await CheckLegacyInstallationAsync(server, level, cancellationToken);
            SongPackage current = FindCurrentPackage(server, level);
            if (current != null)
            {
                await ObserveRankAsync(server, level, cancellationToken);
                progress?.Invoke(1f, L.T("曲包已在曲库中"));
                return current;
            }

            var cached = FindTemporary(server, level);
            if (cached != null && !cached.KeptMismatch)
            {
                MusicFile cachedMusic = await MusicFile.FromBytesAsync(NewDownloadPath(), cached.AudioData, cancellationToken);
                try
                {
                    SongPackage installed = await SaveDownloadedAsync(server, details, cached.ChartData, cachedMusic,
                        cached.CoverData, chartVerified: true, progress, cancellationToken, needsRepair: false);
                    ForgetTemporary(cached);
                    return installed;
                }
                finally
                {
                    cachedMusic.Discard();
                }
            }

            // A repair, an update, a copy missing a file, or one kept for play despite a mismatch: each part on hand is
            // reused when it is still the one the server names, and only the others are asked of the server again.
            // A part the index holds under the same declaration (or a temporary copy, which matched it) is trusted as
            // before; one installed under another declaration is reused only when it matches a declared SHA-1 (P2-4).
            TryGetEntry(server, level.Name, out IndexEntry previous);
            SongPackage previousPackage = previous != null ? SongPackageStorage.LoadEntry(previous.Directory) : null;
            bool sameVersion = previous != null && previous.Version == level.Version;
            string installedScore = previousPackage != null && File.Exists(previousPackage.ScorePath) ? previousPackage.ScorePath : null;
            string installedAudio = previousPackage != null && File.Exists(previousPackage.AudioPath) ? previousPackage.AudioPath : null;
            bool chartDeclared = installedScore == null || MatchesResource(previous.Data, level.Data, sameVersion);
            bool musicDeclared = installedAudio == null || MatchesResource(previous.Bgm, level.Bgm, sameVersion);
            byte[] keptChart = await UniTask.RunOnThreadPool(() => ReadKept(installedScore) ?? cached?.ChartData,
                cancellationToken: cancellationToken);
            // The music stays on disk throughout: the installed copy is read where it is, a temporary one is written out.
            MusicFile keptAudio = installedAudio != null ? new MusicFile(installedAudio, owned: false)
                : cached?.AudioData != null ? await MusicFile.FromBytesAsync(NewDownloadPath(), cached.AudioData, cancellationToken)
                : null;
            KeptMusic music = default;
            try
            {
                // Weights roughly follow typical sizes: the music dominates.
                progress?.Invoke(0f, L.T("正在下载谱面…"));
                KeptOrDownloaded chart = await KeepOrDownloadAsync(client, level.Data, MAX_DATA_BYTES, keptChart, chartDeclared, L.T("谱面"),
                    value => progress?.Invoke(0.1f * Known(value), L.T("正在下载谱面…")), confirmMismatch, cancellationToken);
                byte[] data = chart.Bytes;
                await ReadDownloadedChartAsync(data, level, cancellationToken);

                progress?.Invoke(0.1f, L.T("正在下载音乐…"));
                music = await KeepOrDownloadMusicAsync(client, level.Bgm, keptAudio, musicDeclared, NewDownloadPath(),
                    value => progress?.Invoke(0.1f + 0.75f * Known(value), L.T("正在下载音乐…")), confirmMismatch, cancellationToken);
                if (await UniTask.RunOnThreadPool(() => music.File.Extension, cancellationToken: cancellationToken) == null)
                    throw new SonolusException(L.T("音乐格式无法识别（仅支持 MP3 / OGG / WAV）。"));

                // The cover is optional: a kept mismatch is the player's choice and never asks for a repair.
                string previousJacket = JacketPathOf(previousPackage);
                (byte[] cover, _) = await DownloadCoverAsync(client, level, previousJacket, progress, confirmMismatch, cancellationToken);
                if (cover == null && level.Cover != null)
                {
                    // The cover could not be had this time: a repair or an update keeps the jacket the copy has rather than none.
                    cover = await UniTask.RunOnThreadPool(() => ReadKeptImage(previousJacket), cancellationToken: cancellationToken);
                }

                bool needsRepair = !chart.Settled || !music.Settled;
                return await SaveDownloadedAsync(server, details, data, music.File, cover, chart.Verified, progress, cancellationToken, needsRepair);
            }
            finally
            {
                keptAudio?.Discard();
                music.File?.Discard();
            }
        }

        private readonly struct KeptOrDownloaded
        {
            internal KeptOrDownloaded(byte[] bytes, bool verified, bool settled)
            {
                Bytes = bytes;
                Verified = verified;
                Settled = settled;
            }

            internal byte[] Bytes { get; }

            /// <summary>Whether the bytes match the declared SHA-1 (or none was declared).</summary>
            internal bool Verified { get; }

            /// <summary>
            /// Whether another download could not give better bytes: they match, or the server served the very bytes
            /// kept before, so its declaration, not the transfer, is wrong.
            /// </summary>
            internal bool Settled { get; }
        }

        /// <summary>
        /// Kept bytes that match <paramref name="resource"/>'s SHA-1, else a download. A download identical to the kept
        /// bytes was accepted before: it is not asked about again and does not need repair.
        /// </summary>
        /// <param name="keptDeclared">
        /// Whether the kept bytes were taken under this very declaration. Without a SHA-1 they are then still the
        /// resource; bytes kept under another one (an update) are reused only when a declared SHA-1 says so.
        /// </param>
        private static async UniTask<KeptOrDownloaded> KeepOrDownloadAsync(SonolusClient client, SonolusSrl resource, long maxBytes,
            byte[] kept, bool keptDeclared, string what, Action<float> progress, SonolusHashMismatchPrompt confirmMismatch,
            CancellationToken token)
        {
            // A declaration that is not a SHA-1 cannot be checked: it counts as none.
            string expected = resource.Sha1;
            // Bytes nothing can vouch for are not even hashed.
            string keptHash = kept == null || expected == null && !keptDeclared ? null
                : await UniTask.RunOnThreadPool(() => Sha1Hex(kept), cancellationToken: token);
            if (keptHash != null && (expected == null ? keptDeclared : string.Equals(keptHash, expected, StringComparison.Ordinal)))
            {
                return new KeptOrDownloaded(kept, true, true);
            }

            byte[] bytes = await client.DownloadAsync(resource, maxBytes, progress, token);
            if (keptDeclared && keptHash != null && string.Equals(await UniTask.RunOnThreadPool(() => Sha1Hex(bytes), cancellationToken: token), keptHash,
                    StringComparison.Ordinal))
            {
                Debug.LogWarning("[Sonolus] The server serves the same " + what + " again; its declared SHA-1 " + expected + " is stale.");
                return new KeptOrDownloaded(bytes, false, true);
            }

            bool verified = await VerifyAsync(bytes, expected, what, false, confirmMismatch, token);
            return new KeptOrDownloaded(bytes, verified, verified);
        }

        private readonly struct KeptMusic
        {
            internal KeptMusic(MusicFile file, bool verified, bool settled)
            {
                File = file;
                Verified = verified;
                Settled = settled;
            }

            internal MusicFile File { get; }
            internal bool Verified { get; }
            internal bool Settled { get; }
        }

        /// <summary>
        /// <see cref="KeepOrDownloadAsync"/> for the music, which is never held in memory: the kept copy is hashed where
        /// it lies and a download goes straight to <paramref name="downloadPath"/>, in one request.
        /// </summary>
        private static async UniTask<KeptMusic> KeepOrDownloadMusicAsync(SonolusClient client, SonolusSrl resource, MusicFile kept,
            bool keptDeclared, string downloadPath, Action<float> progress, SonolusHashMismatchPrompt confirmMismatch,
            CancellationToken token)
        {
            string expected = resource.Sha1;
            string keptHash = kept == null || expected == null && !keptDeclared ? null
                : await UniTask.RunOnThreadPool(() => kept.Sha1(), cancellationToken: token);
            if (keptHash != null && (expected == null ? keptDeclared : string.Equals(keptHash, expected, StringComparison.Ordinal)))
            {
                return new KeptMusic(kept, true, true);
            }

            await client.DownloadToFileAsync(resource, downloadPath, MAX_AUDIO_BYTES, progress, token);
            var downloaded = new MusicFile(downloadPath, owned: true);
            try
            {
                string actual = await UniTask.RunOnThreadPool(() => downloaded.Sha1(), cancellationToken: token);
                if (keptDeclared && keptHash != null && string.Equals(actual, keptHash, StringComparison.Ordinal))
                {
                    Debug.LogWarning("[Sonolus] The server serves the same 音乐 again; its declared SHA-1 " + expected + " is stale.");
                    return new KeptMusic(downloaded, false, true);
                }

                bool verified = await VerifyHashAsync(actual, expected, L.T("音乐"), false, confirmMismatch, token);
                return new KeptMusic(downloaded, verified, verified);
            }
            catch
            {
                downloaded.Discard();
                throw;
            }
        }

        /// <summary>A file name for a download in progress; files a stopped run left behind for a day are cleared first.</summary>
        private string NewDownloadPath()
        {
            string directory = Path.Combine(_stagingRoot, DOWNLOAD_DIRECTORY);
            Directory.CreateDirectory(directory);
            foreach (string stale in Directory.GetFiles(directory))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(stale) < DateTime.UtcNow.AddDays(-1)) File.Delete(stale);
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                }
            }

            return Path.Combine(directory, Guid.NewGuid().ToString("N"));
        }

        /// <summary>
        /// Music on disk: the installed copy (read, copied into a new package) or a file of ours (moved into it, or
        /// deleted when it is not used).
        /// </summary>
        private sealed class MusicFile
        {
            internal MusicFile(string path, bool owned)
            {
                Path = path;
                Owned = owned;
            }

            internal string Path { get; }
            internal bool Owned { get; }

            /// <summary>The extension its header names; null when it is not MP3, OGG or WAV. Reads the file.</summary>
            internal string Extension
            {
                get
                {
                    var header = new byte[12];
                    using var stream = File.OpenRead(Path);
                    int read = 0;
                    while (read < header.Length)
                    {
                        int count = stream.Read(header, read, header.Length - read);
                        if (count == 0) return null;
                        read += count;
                    }

                    return AudioExtension(header);
                }
            }

            internal static async UniTask<MusicFile> FromBytesAsync(string path, byte[] bytes, CancellationToken token)
            {
                try
                {
                    // Not cancelled half-way: the write finishes, then the file is removed, so nothing is left behind
                    // for up to a day (up to 256 MiB) with no owner.
                    await UniTask.RunOnThreadPool(() => File.WriteAllBytes(path, bytes));
                    token.ThrowIfCancellationRequested();
                }
                catch
                {
                    try
                    {
                        File.Delete(path);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                    }

                    throw;
                }

                return new MusicFile(path, owned: true);
            }

            /// <summary>The lowercase SHA-1 of the file. Reads it.</summary>
            internal string Sha1()
            {
                using var stream = File.OpenRead(Path);
                using var sha = SHA1.Create();
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            }

            internal void PlaceAt(string target)
            {
                if (Owned) File.Move(Path, target);
                else File.Copy(Path, target);
            }

            internal void Discard()
            {
                if (!Owned) return;
                try
                {
                    if (File.Exists(Path)) File.Delete(Path);
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                }
            }
        }

        private static string JacketPathOf(SongPackage package)
        {
            try
            {
                return string.IsNullOrEmpty(package?.Manifest?.jacketFileName) ? null : package.JacketPath;
            }
            catch (Exception exception) when (exception is ArgumentException || exception is IOException)
            {
                return null;
            }
        }

        // Only a declared SHA-1 says a jacket installed under another declaration is still this cover.
        private static byte[] ReadVerifiedImage(string path, SonolusSrl cover)
        {
            if (cover.Sha1 == null) return null;
            byte[] bytes = ReadKeptImage(path);
            return bytes != null && cover.IsVerifiedBy(bytes) ? bytes : null;
        }

        private static byte[] ReadKeptImage(string path)
        {
            byte[] bytes = ReadKept(path);
            return ImageExtension(bytes) != null ? bytes : null;
        }

        private static byte[] ReadKept(string path)
        {
            if (path == null) return null;
            try
            {
                return File.Exists(path) ? File.ReadAllBytes(path) : null;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <returns>The cover, or null when there is none to use; and whether it passed its SHA-1 check.</returns>
        /// <param name="installedJacket">The jacket of the copy being replaced, reused when it is the declared SHA-1.</param>
        private async UniTask<(byte[] Cover, bool Verified)> DownloadCoverAsync(SonolusClient client, SonolusLevel level,
            string installedJacket, Action<float, string> progress, SonolusHashMismatchPrompt confirmMismatch, CancellationToken token)
        {
            if (level.Cover == null) return (null, true);
            try
            {
                string cacheDirectory = CoverCacheDirectory;
                byte[] cover = await UniTask.RunOnThreadPool(() => ReadCachedCover(cacheDirectory, client.Address, level.Cover)
                        ?? ReadVerifiedImage(installedJacket, level.Cover), cancellationToken: token)
                    ?? await client.DownloadAsync(level.Cover, MAX_COVER_BYTES,
                        value => progress?.Invoke(0.85f + 0.1f * Known(value), L.T("正在下载封面…")), token);
                bool verified = await VerifyAsync(cover, level.Cover.Sha1, L.T("封面"), true, confirmMismatch, token);
                return (ImageExtension(cover) != null ? cover : null, verified);
            }
            catch (SonolusException exception)
            {
                Debug.LogWarning("[Sonolus] Cover skipped: " + exception.Message);
                return (null, true);
            }
        }

        /// <summary>
        /// Gives a copy from a server that ranks every level (Sbuga, sonolus.sekai.best) its verdict from the level saved
        /// beside it, when that is still the level this copy was installed from: by its data's hash, or by its data's
        /// address where the server declares no hash (sekai.best, whose address carries its engine's version).
        /// </summary>
        /// <param name="scoreKey">The chart file's score key when the caller already has it.</param>
        internal async UniTask RestoreServerRankAsync(SonolusServerAddress server, string name, SongPackage package, string scoreKey = null)
        {
            if (!ChartRankCache.RanksEveryLevel(server) || !TryGetEntry(server, name, out var original)
                || original.Directory != package.RootDirectory || original.Data == null) return;
            var level = SongPackageSource.ReadSavedLevel(package);
            if (level?.Name != name || level.Data == null) return;
            bool same = !string.IsNullOrEmpty(original.Data.Hash)
                ? string.Equals(level.Data.Hash, original.Data.Hash, StringComparison.OrdinalIgnoreCase)
                : !string.IsNullOrEmpty(original.Data.Url) && string.IsNullOrEmpty(level.Data.Hash) && level.Data.Url == original.Data.Url;
            if (!same) return;
            await ObserveRankAsync(server, level, scoreKey, answered: false, CancellationToken.None);
        }

        // Reuse the detail response when visiting an installed chart, including a withdrawn Staff Pick.
        internal UniTask ObserveRankAsync(SonolusServerAddress server, SonolusLevel level, CancellationToken token) =>
            ObserveRankAsync(server, level, null, answered: true, token);

        /// <param name="answered">The level is the server's answer just now, rather than the one saved at the download.</param>
        private async UniTask ObserveRankAsync(SonolusServerAddress server, SonolusLevel level, string scoreKey, bool answered, CancellationToken token)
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
                try { hash = await ChartRankLookup.VerifyLocalAsync(installed, level, scoreKey); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { hash = null; }
            }
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(ChartRankCache.Read(key), prior)) return;
            var verdict = ChartRankCache.FromLevel(server, level, ranked ? hash : null);
            ChartRankCache.Save(key, verdict);
            SameChart.Learn(server, level.Name, verdict, replace: answered);
        }

        private async UniTask<SongPackage> SaveDownloadedAsync(SonolusServerAddress server, SonolusLevelDetails details,
            byte[] data, MusicFile audio, byte[] cover, bool chartVerified, Action<float, string> progress, CancellationToken token,
            bool needsRepair)
        {
            string audioExtension = await UniTask.RunOnThreadPool(() => audio.Extension, cancellationToken: token);
            string coverExtension = cover == null ? null : ImageExtension(cover);
            progress?.Invoke(0.95f, L.T("正在保存曲包…"));
            string manifestJson = BuildManifest(details, audioExtension, coverExtension);
            string sourceJson = BuildSource(server, details);
            var installed = await StageAndPublishAsync(server, details.Level, staging =>
            {
                string chartPath = Path.Combine(staging, DATA_FILE_NAME);
                File.WriteAllBytes(chartPath, data);
                audio.PlaceAt(Path.Combine(staging, "audio" + audioExtension));
                if (coverExtension != null)
                    File.WriteAllBytes(Path.Combine(staging, "jacket" + coverExtension), cover);
                File.WriteAllText(Path.Combine(staging, SongPackageStorage.MANIFEST_FILE_NAME), manifestJson, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(staging, SOURCE_FILE_NAME), sourceJson, new UTF8Encoding(false));
            }, progress, token, needsRepair);
            string rankKey = ChartRankCache.SonolusKey(server, details.Level.Name);
            // A chart kept despite its SHA-1 is not the one the server ranked: no score key, so it reads Unranked.
            // ObserveRankAsync and the library's check compare the file with the server's hash again and agree.
            if (rankKey != null)
            {
                var verdict = ChartRankCache.FromLevel(server, details.Level, chartVerified ? _packages.ScoreKeyOf(installed) : null);
                ChartRankCache.Save(rankKey, verdict);
                SameChart.Learn(server, details.Level.Name, verdict, replace: true);
            }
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

            progress?.Invoke(0f, L.T("正在加载谱面…"));
            byte[] data = await client.DownloadAsync(level.Data, MAX_DATA_BYTES,
                value => progress?.Invoke(0.2f * Known(value), L.T("正在加载谱面…")), token);
            bool chartVerified = await VerifyAsync(data, level.Data.Sha1, L.T("谱面"), false, confirmMismatch, token);
            var chart = await ReadDownloadedChartAsync(data, level, token);

            progress?.Invoke(0.2f, L.T("正在加载音乐…"));
            var audio = await client.DownloadAudioAsync(level.Bgm, NewDownloadPath(), MAX_AUDIO_BYTES,
                value => progress?.Invoke(0.2f + 0.65f * Known(value), L.T("正在加载音乐…")), token);
            try
            {
                bool audioVerified = await VerifyAsync(audio.Data, level.Bgm.Sha1, L.T("音乐"), false, confirmMismatch, token);
                (byte[] cover, _) = await DownloadCoverAsync(client, level, null, progress, confirmMismatch, token);
                token.ThrowIfCancellationRequested();
                string extension = AudioExtension(audio.Data);
                var metadata = new SongPackage(null, CreateManifest(details, extension, null));
                using var sha = SHA256.Create();
                string chartHash = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
                var package = new TemporarySongPackage(metadata, chart, chartHash, audio.Clip, data, audio.Data, cover)
                {
                    Ranked = ranked && chartVerified,
                    ChartGroup = SameChart.KeyOf(client.Address, level.Name),
                    ChartMismatch = !chartVerified,
                    // The cover is optional: keeping one that does not match is no reason to download the level again.
                    KeptMismatch = !chartVerified || !audioVerified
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
            bool checkGameplay = IsNextSekaiEngine(level.EngineName);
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
                            throw new SonolusException(L.T("这张谱面没有可游玩的音符。"));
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
            Action<string> writePackage, Action<float, string> progress, CancellationToken cancellationToken, bool needsRepair = false)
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
                    throw new SonolusException(L.T("谱面数据无效：{0}", exception.Message));
                }
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Invoke(0.98f, L.T("正在将曲包加入曲库…"));
                cancellationToken.ThrowIfCancellationRequested();
                SongPackage installed = FindCurrentPackage(server, level)
                    ?? PublishPackage(staging, server, level, ownsDownloadStage: true, needsRepair: needsRepair);
                progress?.Invoke(1f, L.T("曲包已加入曲库"));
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

        internal SongPackage PublishPackage(string staging, SonolusServerAddress server, SonolusLevel level,
            bool ownsDownloadStage = false, bool needsRepair = false)
        {
            SongPackage installed;
            try
            {
                installed = PreparePublish(staging, server, level, ownsDownloadStage);
                CommitPublication(server, level, installed, needsRepair);
            }
            catch (Exception exception)
            {
                TryRecoverPublication();
                throw new SonolusException(L.T("无法保存下载记录：{0}", exception.Message));
            }

            TryRecoverPublication();
            return installed;
        }

        private string PendingPath => _indexPath + ".pending";

        // Phase one publishes the files while the durable index still selects the old edition.
        internal SongPackage PreparePublish(string staging, SonolusServerAddress server, SonolusLevel level, bool ownsDownloadStage = false)
        {
            RecoverOrQuarantinePublication();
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
            SongPackage planned = _packages.PlanFolderImport(staging) ?? throw new SonolusException(L.T("无法加入曲库。"));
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

        /// <summary>
        /// Finishes an interrupted update. A record that can never be finished (unreadable, invalid names, an index that
        /// disagrees with it, a package it selects that cannot be read) is set aside as <c>.broken-&lt;time&gt;</c> with
        /// the directories it owns removed, so it stops failing every later install. A disk that cannot be read or
        /// written now is not the record's fault: that fails this install and leaves the record for next time.
        /// </summary>
        internal void RecoverOrQuarantinePublication()
        {
            try
            {
                RecoverPublication();
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                throw new SonolusException(L.T("无法完成上次更新的清理：{0}", exception.Message));
            }
            catch (Exception exception) when (exception is JsonException || exception is InvalidDataException
                || exception is InvalidOperationException || exception is ArgumentException || exception is NotSupportedException)
            {
                QuarantinePublication(exception);
            }
        }

        private void QuarantinePublication(Exception reason)
        {
            string text;
            try
            {
                text = File.ReadAllText(PendingPath);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                throw new SonolusException(L.T("无法完成上次更新的清理：{0}", exception.Message));
            }

            Publication pending = null;
            try
            {
                pending = JsonConvert.DeserializeObject<Publication>(text);
            }
            catch (JsonException)
            {
            }

            // Set aside first: an interruption while deleting must not leave the record to fail the next install again.
            string broken = PendingPath + ".broken-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
                + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            File.Move(PendingPath, broken);
            Debug.LogWarning("[Sonolus] Set aside an update record that cannot be finished (" + reason.Message + ") as " + broken
                + "; it read: " + text);
            DeleteDownloadStageOf(pending);
            DeleteIncomingOf(pending);
        }

        private void DeleteDownloadStageOf(Publication pending)
        {
            if (pending?.DownloadStage == null) return;
            string stage = Path.Combine(_stagingRoot, pending.DownloadStage);
            try
            {
                if (!Guid.TryParseExact(pending.DownloadStage, "N", out _)) throw new InvalidDataException(L.T("无效的暂存目录。"));
                SongPackageStorage.RejectReparsePoint(_stagingRoot);
                SongPackageManager.DeleteOwnedTree(stage);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Sonolus] Left the download stage " + stage + " of a set-aside update: " + exception.Message);
            }
        }

        // The new edition is the update's own only while it carries the update's stamp and no index row selects it.
        private void DeleteIncomingOf(Publication pending)
        {
            if (pending?.Incoming == null) return;
            string incoming = pending.Incoming;
            try
            {
                if (!Guid.TryParseExact(pending.Id, "N", out Guid operation)) throw new InvalidDataException(L.T("更新记录无效。"));
                incoming = PackagePath(pending.Incoming);
                if (!HasStamp(incoming, pending.Id)) throw new InvalidDataException(L.T("目录没有本次更新的标记。"));
                foreach (var record in ReadIndexFile().Values)
                {
                    if (_packages.PathsEqual(record.Directory, incoming)) throw new InvalidDataException(L.T("下载索引仍在使用它。"));
                }

                string retired = _packages.ImportStagingPath(operation);
                Directory.Move(incoming, retired);
                SongPackageManager.DeleteOwnedTree(retired);
                _packages.RefreshCachedDirectory(incoming);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Sonolus] Left the package " + incoming + " of a set-aside update: " + exception.Message);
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
                throw new InvalidDataException(L.T("更新记录无效。"));
            string incoming = PackagePath(pending.Incoming);
            string previous = pending.Previous == null ? null : PackagePath(pending.Previous);
            if (previous != null && _packages.PathsEqual(previous, incoming))
                throw new InvalidDataException(L.T("更新记录中的曲包目录重复。"));

            // Read strictly from disk. A corrupt or unavailable index cannot authorize deletion.
            var index = ReadIndexFile();
            string active = index.TryGetValue(pending.Key, out var selected) ? selected.Directory : null;
            bool committed = active != null && _packages.PathsEqual(active, incoming);
            bool previousSelected = active == null ? previous == null : previous != null && _packages.PathsEqual(active, previous);
            if (!committed && !previousSelected)
                throw new InvalidDataException(L.T("下载索引与更新记录不一致。"));
            string keep = committed ? incoming : previous;
            string discard = committed ? previous : incoming;
            if (keep != null && SongPackageStorage.LoadEntry(keep) == null)
                throw new InvalidDataException(L.T("索引指向的曲包无法读取。"));

            string retired = _packages.ImportStagingPath(operation);
            if (discard != null && HasStamp(discard, pending.Id))
            {
                foreach (var record in index.Values)
                {
                    if (_packages.PathsEqual(record.Directory, discard))
                        throw new InvalidDataException(L.T("待清理曲包仍被下载索引引用。"));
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
                if (!Guid.TryParseExact(pending.DownloadStage, "N", out _)) throw new InvalidDataException(L.T("无效的暂存目录。"));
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

            // A declaration that is not a SHA-1 cannot be checked: any kept image of this cover will do.
            return cover.Sha1 == null || cover.IsVerifiedBy(bytes) ? bytes : null;
        }

        private static async UniTask<bool> VerifyAsync(byte[] bytes, string expected, string what, bool optional,
            SonolusHashMismatchPrompt confirmMismatch, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(expected))
            {
                return true;
            }

            string actual = await UniTask.RunOnThreadPool(() => Sha1Hex(bytes), cancellationToken: cancellationToken);
            return await VerifyHashAsync(actual, expected, what, optional, confirmMismatch, cancellationToken);
        }

        private static async UniTask<bool> VerifyHashAsync(string actual, string expected, string what, bool optional,
            SonolusHashMismatchPrompt confirmMismatch, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(expected))
            {
                return true;
            }

            if (string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var failure = new SonolusException(L.T("{0}校验失败（SHA-1 不一致），请重试。", what));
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

        internal void CommitPublication(SonolusServerAddress server, SonolusLevel level, SongPackage installed, bool needsRepair = false)
        {
            var updated = new Dictionary<string, IndexEntry>(ReadIndexFile(), StringComparer.Ordinal)
            {
                [KeyOf(server, level.Name)] = new IndexEntry
                {
                    Directory = installed.RootDirectory,
                    Data = level.Data,
                    Bgm = level.Bgm,
                    Cover = level.Cover,
                    CoverObserved = true,
                    NeedsRepair = needsRepair,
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
                    if (!repair) throw new InvalidDataException(L.T("下载索引包含无效的曲包记录。"));
                    damaged = true;
                    continue;
                }
                entries[pair.Name] = new IndexEntry
                {
                    Directory = Json.String(value, "directory"),
                    Data = SonolusSrl.From(value["data"]),
                    Bgm = SonolusSrl.From(value["bgm"]),
                    Cover = SonolusSrl.From(value["cover"]),
                    CoverObserved = value.Value<bool?>("coverObserved") ?? false,
                    NeedsRepair = value.Value<bool?>("needsRepair"),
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
                    ["coverObserved"] = pair.Value.CoverObserved,
                    ["needsRepair"] = pair.Value.NeedsRepair,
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
            internal bool CoverObserved;
            internal bool? NeedsRepair;
            internal int Version;
        }
    }
}
