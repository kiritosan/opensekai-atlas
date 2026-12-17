using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// What has come in of a preview: the whole clip, the first part of it, or neither and why. Never changed once
    /// given out, though <see cref="Bytes"/> may be shared with a longer part.
    /// </summary>
    internal sealed class SonolusPreviewPiece
    {
        /// <summary>The whole clip's path in the cache; null while there is only a part.</summary>
        internal string Whole { get; private set; }

        /// <summary>The first <see cref="Length"/> bytes of the clip, with room after them; null for a whole clip.</summary>
        internal byte[] Bytes { get; private set; }

        internal int Length { get; private set; }
        internal string Extension { get; private set; }

        /// <summary>The whole clip's length; -1 while the server has not said.</summary>
        internal long Total { get; private set; } = -1;

        /// <summary>The address that gave the last bytes, past any redirects; null for a part from the cache.</summary>
        internal string Url { get; private set; }

        /// <summary>Why nothing more came in, for the player; null when something did.</summary>
        internal string Failure { get; private set; }

        internal static SonolusPreviewPiece WholeAt(string path) => new SonolusPreviewPiece { Whole = path };

        internal static SonolusPreviewPiece Failed(string reason) => new SonolusPreviewPiece { Failure = reason };

        internal static SonolusPreviewPiece Part(byte[] bytes, int length, string extension, long total = -1, string url = null) =>
            new SonolusPreviewPiece { Bytes = bytes, Length = length, Extension = extension, Total = total, Url = url };
    }

    /// <summary>
    /// Every request for preview clips goes through here: the first chunk, each next one, the rest of a clip, or all of
    /// it. What the cache already holds, what is already on its way and what a server has shown it will not serve
    /// properly are not asked for, and what does come in lands in the cache before anyone hears of it. A download runs
    /// to its end whoever stops waiting for it, so what was paid for is kept. Use it on the main thread.
    /// </summary>
    internal sealed class SonolusPreviewDownloads
    {
        private static string Unavailable => L.T("无法下载试听音乐。");
        private static string CutShort => L.T("服务器没有给全试听音乐。");
        private static string NotKept => L.T("无法保存试听音乐。");

        private readonly CancellationToken _lifetime;

        // Completion sources, as several plays may wait for one download (a preserved UniTask takes one waiter at a time).
        private readonly Dictionary<string, UniTaskCompletionSource<SonolusPreviewPiece>> _running =
            new Dictionary<string, UniTaskCompletionSource<SonolusPreviewPiece>>();

        /// <summary>
        /// Clips nothing more is asked for while the server part is open, by cache name, with why: asking again would
        /// get the same. What came in of them before still plays.
        /// </summary>
        private readonly Dictionary<string, string> _refused = new Dictionary<string, string>();

        /// <summary>Clips whose chunks add too little each to be asked for one at a time, by cache name.</summary>
        private readonly HashSet<string> _inOneGo = new HashSet<string>();

        /// <param name="lifetime">Ends every download.</param>
        internal SonolusPreviewDownloads(CancellationToken lifetime)
        {
            _lifetime = lifetime;
        }

        /// <summary>All of a clip in one request.</summary>
        internal UniTask<SonolusPreviewPiece> WholeAsync(SonolusPreviewCache cache, SonolusServerAddress server, SonolusSrl resource) =>
            JoinAsync("whole", cache, server, resource, null, async () =>
            {
                byte[] bytes = await new SonolusClient(server).DownloadAsync(resource, SonolusPreviewPlayer.MAX_BYTES, null, _lifetime);
                return await StoreWholeAsync(cache, server, resource, bytes);
            });

        /// <summary>
        /// The chunk after <paramref name="have"/>, or with <paramref name="rest"/> everything after it, joined to it.
        /// The answer may hold more than was asked for, as from a server that ignores the range, or less than the rest,
        /// when the chunk from the same place was already on its way.
        /// </summary>
        /// <param name="have">What has come in; null for the first chunk.</param>
        internal UniTask<SonolusPreviewPiece> NextAsync(SonolusPreviewCache cache, SonolusServerAddress server, SonolusSrl resource,
            SonolusPreviewPiece have, bool rest = false) =>
            JoinAsync("from " + (have?.Length ?? 0), cache, server, resource, have,
                () => DownloadNextAsync(cache, server, resource, have, rest || _inOneGo.Contains(KeyOf(server, resource))));

        /// <summary>From now on asks for all the rest of a clip rather than its next chunk.</summary>
        internal void TakeRestNext(SonolusServerAddress server, SonolusSrl resource) => _inOneGo.Add(KeyOf(server, resource));

        /// <summary>Asks for nothing more of a clip: what comes in of it is of no use.</summary>
        internal void Refuse(SonolusServerAddress server, SonolusSrl resource, string reason) => _refused[KeyOf(server, resource)] = reason;

        private UniTask<SonolusPreviewPiece> JoinAsync(string request, SonolusPreviewCache cache, SonolusServerAddress server,
            SonolusSrl resource, SonolusPreviewPiece have, Func<UniTask<SonolusPreviewPiece>> download)
        {
            string key = KeyOf(server, resource);
            string running = request + "\n" + key;
            if (_running.TryGetValue(running, out UniTaskCompletionSource<SonolusPreviewPiece> started))
            {
                return started.Task;
            }

            var source = new UniTaskCompletionSource<SonolusPreviewPiece>();
            _running[running] = source;
            CompleteAsync().Forget();
            return source.Task;

            async UniTaskVoid CompleteAsync()
            {
                SonolusPreviewPiece piece = await RunAsync(key, cache, server, resource, have, download);
                _running.Remove(running);
                source.TrySetResult(piece);
            }
        }

        /// <summary>One download from start to end; a failure comes back in the piece, never as an exception.</summary>
        private async UniTask<SonolusPreviewPiece> RunAsync(string key, SonolusPreviewCache cache, SonolusServerAddress server,
            SonolusSrl resource, SonolusPreviewPiece have, Func<UniTask<SonolusPreviewPiece>> download)
        {
            try
            {
                // A download that outlived an earlier play may have brought in more than this play started from.
                return await FromCacheAsync(cache, server, resource, have)
                    ?? (_refused.TryGetValue(key, out string reason) ? SonolusPreviewPiece.Failed(reason) : await download());
            }
            catch (OperationCanceledException)
            {
                return SonolusPreviewPiece.Failed(Unavailable);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // What came in could not be written, as on a full disk: every further play would pay for it again.
                Debug.LogWarning("[Sonolus] Preview not kept: " + exception.Message);
                _refused[key] = NotKept;
                return SonolusPreviewPiece.Failed(NotKept);
            }
            catch (Exception exception)
            {
                // Logged here: nobody may be waiting any more to see it.
                Debug.LogWarning("[Sonolus] Preview download failed: " + exception.Message);
                var known = exception as SonolusException;
                string failure = known == null ? Unavailable : known.IsTooLarge ? TooLarge : known.Message;
                // The server answered, and not with what was asked for: that is what this address serves, not a passing
                // failure. Anything else (the network, a busy server) is tried again when asked.
                if (known is { IsInvalidResponse: true })
                {
                    _refused[key] = failure;
                }

                return SonolusPreviewPiece.Failed(failure);
            }
        }

        private static string TooLarge => L.T("试听文件超过 {0}，不下载。", SonolusClient.FormatBytes(SonolusPreviewPlayer.MAX_BYTES));

        private async UniTask<SonolusPreviewPiece> FromCacheAsync(SonolusPreviewCache cache, SonolusServerAddress server, SonolusSrl resource,
            SonolusPreviewPiece have)
        {
            if (cache.Find(server, resource) is string whole)
            {
                return SonolusPreviewPiece.WholeAt(whole);
            }

            if (have == null)
            {
                return null;
            }

            try
            {
                if (!(cache.FindPart(server, resource) is string part) || new FileInfo(part).Length <= have.Length)
                {
                    return null;
                }

                byte[] bytes = await UniTask.RunOnThreadPool(() => File.ReadAllBytes(part), cancellationToken: _lifetime);
                return SonolusPreviewPiece.Part(bytes, bytes.Length, Path.GetExtension(part), have.Total, have.Url);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private async UniTask<SonolusPreviewPiece> DownloadNextAsync(SonolusPreviewCache cache, SonolusServerAddress server, SonolusSrl resource,
            SonolusPreviewPiece have, bool rest)
        {
            const long MAX = SonolusPreviewPlayer.MAX_BYTES;
            int from = have?.Length ?? 0;
            if (from >= MAX)
            {
                throw SonolusException.TooLarge(MAX);
            }

            long to = rest ? -1 : Math.Min(from + SonolusPreviewSlice.CHUNK_BYTES, MAX) - 1;
            SonolusRange range;
            try
            {
                range = await new SonolusClient(server).DownloadRangeAsync(resource, from, to, MAX, _lifetime, have?.Url);
            }
            catch (SonolusException exception) when (exception.Status == 416 && from > 0)
            {
                if (have.Total > from)
                {
                    // The server said there is more, and now will not give it.
                    _refused[KeyOf(server, resource)] = CutShort;
                    return SonolusPreviewPiece.Failed(CutShort);
                }

                // Asked past the end of a clip whose length was not given: what came in is all of it.
                return await StoreWholeAsync(cache, server, resource, have.Bytes.AsSpan(0, from).ToArray());
            }

            if (from > 0 && range.Start == 0)
            {
                Log("asked from " + from + " B, answered with the whole clip (" + range.Bytes.Length + " B)");
                return await StoreWholeAsync(cache, server, resource, range.Bytes);
            }

            // A whole song is not worth its first chunk. One found out later plays on to the end of what came in.
            if (from == 0 && range.Total > MAX)
            {
                throw SonolusException.TooLarge(MAX);
            }

            bool full = !rest && range.Bytes.Length >= to - from + 1;
            byte[] bytes = Join(have, range);
            int length = from + range.Bytes.Length;
            Log("from " + from + " B: " + range.Bytes.Length + " B of " + (range.Total >= 0 ? range.Total + " B" : "an unknown length"));
            // A length given once holds when a later answer leaves it out. Without one, an answer that stops short of
            // what was asked for stops at the end.
            long total = range.Total >= 0 ? range.Total : have?.Total ?? -1;
            if (total >= 0 ? length >= total : !full)
            {
                return await StoreWholeAsync(cache, server, resource, length == bytes.Length ? bytes : bytes.AsSpan(0, length).ToArray());
            }

            string extension = have?.Extension ?? SonolusLevelInstaller.AudioExtension(bytes) ?? throw SonolusException.NotAudio();
            await UniTask.RunOnThreadPool(() => cache.StorePart(server, resource, bytes, length, extension), cancellationToken: _lifetime);
            if (total > MAX)
            {
                _refused[KeyOf(server, resource)] = TooLarge;
            }
            else if (!full)
            {
                // A server may answer with less than was asked for, but following it could take a request a byte.
                _refused[KeyOf(server, resource)] = CutShort;
            }

            return SonolusPreviewPiece.Part(bytes, length, extension, total, range.Url);
        }

        /// <summary>
        /// What came in with <paramref name="range"/> after it, in the same array when that has room: only one download
        /// at a time follows on from a part, so nothing else writes there.
        /// </summary>
        private static byte[] Join(SonolusPreviewPiece have, SonolusRange range)
        {
            if (have == null)
            {
                return range.Bytes;
            }

            byte[] bytes = have.Bytes;
            int needed = have.Length + range.Bytes.Length;
            if (needed > bytes.Length)
            {
                long capacity = range.Total >= needed ? range.Total : Math.Max(needed, bytes.Length * 2L);
                bytes = new byte[Math.Min(capacity, SonolusPreviewPlayer.MAX_BYTES)];
                Buffer.BlockCopy(have.Bytes, 0, bytes, 0, have.Length);
            }

            Buffer.BlockCopy(range.Bytes, 0, bytes, have.Length, range.Bytes.Length);
            return bytes;
        }

        private async UniTask<SonolusPreviewPiece> StoreWholeAsync(SonolusPreviewCache cache, SonolusServerAddress server, SonolusSrl resource, byte[] bytes)
        {
            string extension = SonolusLevelInstaller.AudioExtension(bytes) ?? throw SonolusException.NotAudio();
            // A long preview can be several megabytes: checked and written on a worker thread.
            return SonolusPreviewPiece.WholeAt(await UniTask.RunOnThreadPool(() =>
            {
                string path = cache.Store(server, resource, bytes, extension);
                // Only a clip checked against its SHA-1 is kept under it.
                string check = resource.Sha1 == null ? "no SHA-1 declared"
                    : Path.GetFileNameWithoutExtension(path) == resource.VerifiedCacheKey ? "SHA-1 matches" : "SHA-1 DOES NOT MATCH";
                Log("whole clip in: " + bytes.Length + " B, " + check);
                return path;
            }, cancellationToken: _lifetime));
        }

        private static string KeyOf(SonolusServerAddress server, SonolusSrl resource) =>
            SonolusPreviewCache.NameOf(server, resource) ?? server.Key + "\n" + resource.Url;

        private static void Log(string text) => Debug.Log("[Sonolus] Preview " + text);
    }
}
