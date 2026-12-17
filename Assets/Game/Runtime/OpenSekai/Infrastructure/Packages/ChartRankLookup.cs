using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Packages;

namespace OpenSekai.Infrastructure.Packages
{
    internal enum RankCheckOutcome
    {
        /// <summary>A verdict is on record, or the source has none to give.</summary>
        Known,
        /// <summary>The server could not be reached or refused for now; the same check may work later.</summary>
        RetryLater,
        /// <summary>The local chart could not be read.</summary>
        Unreadable
    }

    internal readonly struct RankCheck
    {
        internal static readonly RankCheck Known = new(RankCheckOutcome.Known, null);

        internal RankCheck(RankCheckOutcome outcome, string reason)
        {
            Outcome = outcome;
            Reason = reason;
        }

        internal RankCheckOutcome Outcome { get; }

        /// <summary>Why no verdict came back, worded for the player; null when <see cref="Outcome"/> is Known.</summary>
        internal string Reason { get; }
    }

    internal static class ChartRankLookup
    {
        internal const string RANKED = "Ranked";
        internal const string UNRANKED = "Unranked";
        internal const string PENDING = "待确认"; // l10n-ignore: a key; LibraryModel shows it through L.T
        private static readonly HashSet<string> _active = new();
        private static readonly Dictionary<string, DateTime> _refreshAfter = new();

        /// <param name="hash">The chart file's score key when the caller has just worked it out, so it is not worked out again.</param>
        internal static async UniTask<ChartRankCache.Verdict> ReadInstalledAsync(SongPackageSource source, SongPackage package, string hash = null)
        {
            string key = ChartRankCache.Key(source);
            var known = ChartRankCache.Read(key);
            if (known != null || !ChartRankCache.IsEveryLevelKey(key)) return known;
            if (SonolusServerAddress.TryParse(source.SonolusLevelUrl, out var server, out var name, out _))
                await SonolusLevelInstaller.Shared.RestoreServerRankAsync(server, name, package, hash);
            return ChartRankCache.Read(key);
        }

        // The library calls this only when the player chooses 检查 Ranked 状态.
        internal static UniTask<RankCheck> CheckAsync(SongPackageSource source, SongPackage package, string hash)
        {
            string key = ChartRankCache.Key(source);
            if (key == null) return UniTask.FromResult(RankCheck.Known);
            if (string.IsNullOrEmpty(hash))
                return UniTask.FromResult(new RankCheck(RankCheckOutcome.Unreadable, L.T("缺少谱面文件，无法核验")));
            // opensekai.com is not asked from the game; what its labels said at download stays on record.
            if (key.StartsWith("os-", StringComparison.Ordinal))
                return UniTask.FromResult(new RankCheck(RankCheckOutcome.RetryLater, L.T("opensekai.com 的谱面暂不支持在游戏内核验")));
            return CheckRemoteAsync(key, hash, package.Manifest.playLevel, known => FetchVerdictAsync(key, source, package, hash, known));
        }

        internal static async UniTask<RankCheck> CheckRemoteAsync(
            string key, string hash, int level, Func<ChartRankCache.Verdict, UniTask<ChartRankCache.Verdict>> fetchVerdict)
        {
            var now = DateTime.UtcNow;
            if (_refreshAfter.TryGetValue(key, out var next) && now < next)
                return new RankCheck(RankCheckOutcome.RetryLater, L.N("刚收到服务器响应，请 {0} 分钟后再试", "刚收到服务器响应，请 {0} 分钟后再试",
                    (long)Math.Ceiling((next - now).TotalMinutes)));
            if (!_active.Add(key))
                return new RankCheck(RankCheckOutcome.RetryLater, L.T("正在核验 Ranked 状态…"));
            _refreshAfter.Remove(key);
            // Only an answer from the server starts the wait; a local file that could not be read, or a
            // network that failed, can be retried at once, and the message says which it was (X-C9).
            bool answered = false;
            try
            {
                var known = ChartRankCache.Read(key);
                ChartRankCache.Verdict verdict;
                try { verdict = await fetchVerdict(known); }
                catch (Exception e) when (e is InvalidDataException or JsonException or FormatException or InvalidOperationException
                    or CryptographicException or SonolusException { IsInvalidResponse: true })
                {
                    verdict = ChartRankCache.FromUnreadableResponse(hash, level);
                }
                answered = true;
                if (ReferenceEquals(known, ChartRankCache.Read(key))) ChartRankCache.Save(key, verdict);
                return RankCheck.Known;
            }
            catch (SonolusException e)
            {
                // Refused here while the host's pause runs (P2-17): unsent, so it starts no wait of its own.
                answered = !e.IsNetworkFailure && !e.IsLocalRefusal;
                return new RankCheck(RankCheckOutcome.RetryLater, e.Message.TrimEnd('。'));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return new RankCheck(RankCheckOutcome.Unreadable, L.T("无法读取本地谱面文件"));
            }
            finally
            {
                if (answered)
                {
                    DateTime at = DateTime.UtcNow;
                    // Past waits are dropped, so the table holds only the charts checked in the last ten minutes.
                    foreach (string expired in _refreshAfter.Where(pair => pair.Value <= at).Select(pair => pair.Key).ToList())
                        _refreshAfter.Remove(expired);
                    _refreshAfter[key] = at.AddMinutes(10);
                }
                _active.Remove(key);
            }
        }

        private static async UniTask<ChartRankCache.Verdict> FetchVerdictAsync(
            string key, SongPackageSource source, SongPackage package, string hash, ChartRankCache.Verdict known)
        {
            bool readingDetails = true;
            try
            {
                if (!SonolusServerAddress.TryParse(source.SonolusLevelUrl, out var address, out var name, out _))
                    throw new InvalidDataException(L.T("无法识别 Sonolus 谱面链接"));
                var client = new SonolusClient(address);
                var details = await client.ReadLevelDetailsAsync(name, CancellationToken.None);
                readingDetails = false;
                string verified = await VerifyLocalAsync(package, details.Level);
                if (verified == null && known?.DataHash != null && known.DataHash == details.Level.Data?.Hash)
                    verified = known.ScoreKey;
                var verdict = ChartRankCache.FromLevel(address, details.Level, verified);
                SameChart.Learn(address, name, verdict, replace: true);
                return verdict;
            }
            catch (SonolusException e) when (readingDetails && (e.Status == 404 || e.Status == 410))
            {
                return new ChartRankCache.Verdict { ScoreKey = hash };
            }
        }

        internal static string Label(ChartRankCache.Verdict verdict, string hash, int level) =>
            verdict == null ? PENDING : verdict.Matches(hash, level) ? RANKED : UNRANKED;

        internal static string CachedLabel(SongPackageItem item) => item.RankKey == null ? UNRANKED
            : Label(ChartRankCache.Read(item.RankKey), item.ScoreKey, item.Entry.Manifest.playLevel);

        /// <summary>
        /// The installed chart's score key when it is the chart the server names; null when it is not. A level that
        /// declares no SHA-1 (none, or a value that is not one) is taken as it is, as installing it was: there is nothing
        /// to check it against, and a new and an old copy of it must not read differently (Ranked against Unranked).
        /// </summary>
        /// <param name="scoreKey">The file's score key when it is already known; worked out otherwise.</param>
        internal static async UniTask<string> VerifyLocalAsync(SongPackage package, SonolusLevel level, string scoreKey = null)
        {
            if (level.Data == null) return null;
            string expected = level.Data.Sha1;
            if (expected == null && !string.IsNullOrEmpty(scoreKey)) return scoreKey;
            return await UniTask.RunOnThreadPool(() =>
            {
                using var file = File.OpenRead(package.ScorePath);
                if (expected != null)
                {
                    using var sha = SHA1.Create();
                    string actual = Hex(sha.ComputeHash(file));
                    if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) return null;
                    if (!string.IsNullOrEmpty(scoreKey)) return scoreKey;
                    file.Position = 0;
                }

                using var sha256 = SHA256.Create();
                return Hex(sha256.ComputeHash(file));
            });
        }

        private static string Hex(byte[] digest) => BitConverter.ToString(digest).Replace("-", "").ToLowerInvariant();
    }
}
