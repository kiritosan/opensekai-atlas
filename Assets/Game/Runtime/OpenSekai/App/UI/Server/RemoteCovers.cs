using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Storage;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Covers of levels on a server. The first request downloads the image into a disk cache: under its
    /// SHA-1 when the bytes match the declared one (shared by every URL serving them), else under its
    /// endpoint and declaration (<see cref="SonolusCoverCache"/>); decoding, shrinking and the
    /// palette are then the library's own <see cref="JacketThumbnails"/>. Downloads are rate-limited
    /// per host, and requests for the same cover share one download: by its SHA-1 when it declares one,
    /// so signed URLs and mirrors of the same bytes are one request. A download still waiting for its
    /// turn is dropped once every caller has cancelled; one already sent runs to the end and is kept,
    /// so a page hidden or a card scrolled away does not cost the server the request twice. Only
    /// <see cref="Dispose"/> (leaving the server screens) aborts those. A cover that failed is not asked
    /// for again for <see cref="FAILURE_MEMORY_SECONDS"/>.
    /// </summary>
    internal sealed class RemoteCovers : IDisposable
    {
        internal const int MAX_PARALLEL = 2;
        internal const double RATE_BURST = 4;
        internal const double RATE_PER_SECOND = 2;

        private const long MAX_BYTES = 8L * 1024 * 1024;

        /// <summary>Downloads that finish within this many seconds of each other share one trim of the cache.</summary>
        internal const double TRIM_DELAY_SECONDS = 2;

        /// <summary>How long a cover that failed (an error, or bytes that are not an image) is not asked for again.</summary>
        internal const double FAILURE_MEMORY_SECONDS = 300;

        private static readonly Stopwatch _clock = Stopwatch.StartNew();

        private readonly string _directory;
        private readonly string _thumbnailDirectory;
        private readonly JacketThumbnails _small;
        private readonly JacketThumbnails _large;
        private readonly Func<SonolusServerAddress, SonolusSrl, CancellationToken, UniTask<byte[]>> _download;
        private readonly CoverRateLimiter _limiter;
        private readonly Dictionary<string, PendingDownload> _pending = new Dictionary<string, PendingDownload>();
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private readonly HashSet<string> _marked = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _failedAt = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly Func<double> _now;
        private string _lastStored;
        private bool _trimQueued;
        private bool _disposed;

        internal RemoteCovers()
            : this(SonolusCoverCache.DefaultDirectory, null, null, true)
        {
        }

        internal RemoteCovers(
            string directory,
            Func<SonolusServerAddress, SonolusSrl, CancellationToken, UniTask<byte[]>> download,
            Func<double> now = null,
            bool createThumbnails = false)
        {
            _directory = directory;
            _download = download ?? DownloadDefaultAsync;
            _now = now ?? (() => _clock.Elapsed.TotalSeconds);
            _limiter = new CoverRateLimiter(_now);
            if (createThumbnails)
            {
                _thumbnailDirectory = SonolusCoverCache.DefaultThumbnailDirectory;
                _small = new JacketThumbnails(_thumbnailDirectory, JacketThumbnails.LIST_SIZE, 128);
                _large = new JacketThumbnails(_thumbnailDirectory, JacketThumbnails.DETAIL_SIZE, 6);
            }

            // Browsing reuses covers without downloading any, so the quota is also kept when the pages open.
            string coverDirectory = _directory;
            string thumbnailDirectory = _thumbnailDirectory;
            if (coverDirectory != null)
            {
                UniTask.RunOnThreadPool(() => TrimCache(coverDirectory, null, thumbnailDirectory)).Forget();
            }
        }

        /// <summary>The thumbnail files a cover can have: one per size this class makes.</summary>
        internal static IEnumerable<string> ThumbnailsOf(string coverPath, long length, long lastWriteTicks)
        {
            yield return JacketThumbnails.ThumbnailFileName(coverPath, length, lastWriteTicks, JacketThumbnails.LIST_SIZE);
            yield return JacketThumbnails.ThumbnailFileName(coverPath, length, lastWriteTicks, JacketThumbnails.DETAIL_SIZE);
        }

        /// <summary>
        /// Covers and their thumbnails share one quota; a deleted cover takes its thumbnails with it (the cache runs
        /// one trim at a time).
        /// </summary>
        internal static void TrimCache(string coverDirectory, string keep, string thumbnailDirectory,
            long limitBytes = SonolusCoverCache.LIMIT_BYTES) =>
            SonolusCoverCache.Trim(coverDirectory, keep, thumbnailDirectory, ThumbnailsOf, limitBytes);

        /// <summary>A cover already decoded at list size, for a cell that wants to skip the placeholder.</summary>
        internal bool TryGetLoaded(SonolusServerAddress server, SonolusSrl cover, out JacketThumbnail thumbnail)
        {
            thumbnail = JacketThumbnail.None;
            if (_small == null)
            {
                return false;
            }

            string path = SonolusCoverCache.Find(_directory, server, cover);
            return path != null && _small.TryGetLoaded(path, VersionOf(path), out thumbnail);
        }

        /// <param name="large">The detail page's size rather than a list cell's.</param>
        internal async UniTask<JacketThumbnail> LoadAsync(
            SonolusServerAddress server, SonolusSrl cover, bool large, CancellationToken cancellationToken)
        {
            string path = await FetchAsync(server, cover, cancellationToken);
            if (path == null || _disposed)
            {
                return JacketThumbnail.None;
            }

            JacketThumbnails thumbnails = large ? _large : _small;
            if (thumbnails == null)
            {
                return JacketThumbnail.None;
            }

            return await thumbnails.LoadAsync(path, VersionOf(path), cancellationToken);
        }

        /// <summary>
        /// The thumbnails' memory key for a cover file: its write time, so a cover downloaded again after the cache
        /// trimmed it is loaded afresh instead of hitting a failed load of the deleted file. Whole seconds, as the covers
        /// are written (<see cref="StampWritten"/>).
        /// </summary>
        internal static long VersionOf(string path)
        {
            long ticks = File.GetLastWriteTimeUtc(path).Ticks;
            return ticks - ticks % TimeSpan.TicksPerSecond;
        }

        /// <summary>
        /// Gives a cover a write time in whole seconds. IL2CPP sets file times through utime(), which keeps whole seconds
        /// only, so marking a cover used would otherwise move its write time once, and with it its thumbnails' names.
        /// </summary>
        internal static void StampWritten(string path)
        {
            try
            {
                long ticks = File.GetLastWriteTimeUtc(path).Ticks;
                if (ticks % TimeSpan.TicksPerSecond != 0)
                {
                    File.SetLastWriteTimeUtc(path, new DateTime(ticks - ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc));
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _lifetime.Cancel();
            _lifetime.Dispose();
            foreach (PendingDownload pending in _pending.Values)
            {
                pending.Completion.TrySetResult(null);
            }

            _pending.Clear();
            _small?.Dispose();
            _large?.Dispose();
        }

        private string PathOf(SonolusServerAddress server, SonolusSrl cover) => SonolusCoverCache.PathOf(_directory, server, cover);

        internal async UniTask<string> FetchAsync(SonolusServerAddress server, SonolusSrl cover, CancellationToken cancellationToken)
        {
            string path = PathOf(server, cover);
            if (path == null || _disposed)
            {
                return null;
            }

            string kept = SonolusCoverCache.Find(_directory, server, cover);
            if (kept != null)
            {
                // The trim only needs to know a cover was used in this visit: once is enough, not on every bind.
                if (_marked.Add(kept)) SonolusCoverCache.MarkCoverUsed(kept);
                return kept;
            }

            cancellationToken.ThrowIfCancellationRequested();

            // This address of the cover failed a moment ago: not asked again until the memory lapses.
            if (_failedAt.TryGetValue(path, out double failedAt))
            {
                if (_now() - failedAt < FAILURE_MEMORY_SECONDS)
                {
                    return null;
                }

                _failedAt.Remove(path);
            }

            // The same bytes under another URL (a signed or mirrored address) share the download in flight.
            string key = SonolusCoverCache.VerifiedPathOf(_directory, cover) ?? path;
            if (!_pending.TryGetValue(key, out PendingDownload pending))
            {
                pending = new PendingDownload(_lifetime.Token);
                _pending[key] = pending;
                pending.Waiters = 1;
                DownloadAsync(server, cover, key, path, pending).Forget();
            }
            else
            {
                pending.Waiters++;
            }

            try
            {
                return await pending.Completion.Task.AttachExternalCancellation(cancellationToken);
            }
            finally
            {
                pending.Waiters--;
                // Nobody waits any more. A download not yet sent is dropped; one sent finishes and is kept, and a
                // caller coming back meanwhile joins it.
                if (pending.Waiters == 0 && !pending.Sent && !pending.Completion.Task.Status.IsCompleted())
                {
                    if (_pending.TryGetValue(key, out PendingDownload current) && ReferenceEquals(current, pending))
                    {
                        _pending.Remove(key);
                    }

                    pending.Cancel();
                }
            }
        }

        private async UniTaskVoid DownloadAsync(SonolusServerAddress server, SonolusSrl cover, string key, string path,
            PendingDownload pending)
        {
            string result = null;
            string host = HostOf(server, cover);
            try
            {
                // A cover the 1.1.3 cache kept, under its bare hash or its URL, is checked and taken over, not
                // downloaded again (P3-6).
                string directory = _directory;
                if (SonolusCoverCache.HasLegacy(directory, server, cover))
                {
                    result = await UniTask.RunOnThreadPool(() =>
                    {
                        string adopted = SonolusCoverCache.AdoptLegacy(directory, server, cover,
                            bytes => SonolusLevelInstaller.ImageExtension(bytes) != null && ImageBounds.HeaderFits(bytes));
                        if (adopted != null)
                        {
                            StampWritten(adopted);
                            // The kept file's own times are old: unmarked it would be the trim's first pick.
                            SonolusCoverCache.MarkCoverUsed(adopted);
                        }

                        return adopted;
                    }, cancellationToken: pending.Token);
                    if (result != null)
                    {
                        _marked.Add(result);
                        return;
                    }
                }

                using IDisposable lease = await _limiter.EnterAsync(host, pending.Token);
                pending.Sent = true;
                byte[] bytes = await _download(server, cover, pending.Token);
                pending.Token.ThrowIfCancellationRequested();
                // Not an image, or one whose header names a size too large to decode (P2-13): a failure, remembered.
                if (SonolusLevelInstaller.ImageExtension(bytes) == null || !ImageBounds.HeaderFits(bytes))
                {
                    Debug.LogWarning("[Sonolus] Cover download failed: " + (SonolusLevelInstaller.ImageExtension(bytes) == null
                        ? "not a PNG or JPEG"
                        : "image too large to decode") + " (" + cover.Url + ")");
                    Remember(path);
                }
                else
                {
                    result = await UniTask.RunOnThreadPool(() =>
                    {
                        // Bytes that match the SHA-1 go under it, shared by every URL that serves them.
                        string target = SonolusCoverCache.StorePathOf(directory, server, cover, bytes);
                        if (!File.Exists(target))
                        {
                            AtomicFile.Write(target, temporary => File.WriteAllBytes(temporary, bytes));
                            StampWritten(target);
                        }

                        return target;
                    });
                    _marked.Add(result);
                    ScheduleTrim(result);
                }
            }
            catch (OperationCanceledException)
            {
                // The card left the viewport, scrolling started, or the page closed.
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Sonolus] Cover download failed: " + exception.Message);
                if (pending.Sent)
                {
                    Remember(path);
                }
            }
            finally
            {
                if (_pending.TryGetValue(key, out PendingDownload current) && ReferenceEquals(current, pending))
                {
                    _pending.Remove(key);
                }

                pending.Dispose();
                pending.Completion.TrySetResult(result);
            }
        }

        // Only a request that went out is remembered: a cover dropped while it waited for its turn is asked for again.
        private void Remember(string path)
        {
            if (!_disposed)
            {
                _failedAt[path] = _now();
            }
        }

        // A page of new covers arrives together: one trim after them, not a listing of the cache per cover.
        private void ScheduleTrim(string keep)
        {
            _lastStored = keep;
            if (_trimQueued || _disposed)
            {
                return;
            }

            _trimQueued = true;
            TrimLaterAsync(_lifetime.Token).Forget();
        }

        private async UniTaskVoid TrimLaterAsync(CancellationToken lifetime)
        {
            try
            {
                await UniTask.Delay(TimeSpan.FromSeconds(TRIM_DELAY_SECONDS), DelayType.Realtime, cancellationToken: lifetime);
            }
            catch (OperationCanceledException)
            {
                // The page closed; the next one trims when it opens.
                return;
            }

            _trimQueued = false;
            string directory = _directory;
            string keep = _lastStored;
            string thumbnailDirectory = _thumbnailDirectory;
            await UniTask.RunOnThreadPool(() => TrimCache(directory, keep, thumbnailDirectory));
        }

        private static UniTask<byte[]> DownloadDefaultAsync(SonolusServerAddress server, SonolusSrl cover, CancellationToken cancellationToken) =>
            new SonolusClient(server).DownloadAsync(cover, MAX_BYTES, null, cancellationToken);

        private static string HostOf(SonolusServerAddress server, SonolusSrl cover)
        {
            string resolved = server != null && cover != null ? server.Resolve(cover.Url) : null;
            if (resolved != null && Uri.TryCreate(resolved, UriKind.Absolute, out Uri target))
            {
                return target.Authority;
            }

            return server?.Host ?? string.Empty;
        }

        private sealed class PendingDownload : IDisposable
        {
            private readonly CancellationTokenSource _cancellation;
            private bool _disposed;

            internal PendingDownload(CancellationToken lifetime)
            {
                _cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            }

            internal UniTaskCompletionSource<string> Completion { get; } = new UniTaskCompletionSource<string>();
            internal CancellationToken Token => _cancellation.Token;
            internal int Waiters { get; set; }

            /// <summary>The request has gone out: from then on only disposing the covers aborts it.</summary>
            internal bool Sent { get; set; }

            internal void Cancel()
            {
                if (!_disposed)
                {
                    _cancellation.Cancel();
                }
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _cancellation.Dispose();
            }
        }

        /// <summary>
        /// Per-host concurrency and token-bucket rate limiter for remote cover downloads.
        /// Used from Unity's thread only.
        /// </summary>
        internal sealed class CoverRateLimiter
        {
            private static readonly Stopwatch _clock = Stopwatch.StartNew();

            private readonly Dictionary<string, HostState> _hosts = new Dictionary<string, HostState>(StringComparer.OrdinalIgnoreCase);
            private readonly Func<double> _now;

            internal CoverRateLimiter(Func<double> now = null)
            {
                _now = now ?? (() => _clock.Elapsed.TotalSeconds);
            }

            internal async UniTask<IDisposable> EnterAsync(string host, CancellationToken cancellationToken)
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    IDisposable lease = TryEnter(host);
                    if (lease != null)
                    {
                        return lease;
                    }

                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                }
            }

            internal IDisposable TryEnter(string host)
            {
                HostState state = StateOf(host);
                double now = _now();
                state.Tokens = Math.Min(RATE_BURST, state.Tokens + Math.Max(0, now - state.UpdatedAt) * RATE_PER_SECOND);
                state.UpdatedAt = now;
                if (state.InFlight >= MAX_PARALLEL || state.Tokens < 1)
                {
                    return null;
                }

                state.Tokens -= 1;
                state.InFlight++;
                return new Lease(state);
            }

            private HostState StateOf(string host)
            {
                string key = host ?? string.Empty;
                if (!_hosts.TryGetValue(key, out HostState state))
                {
                    state = new HostState { Tokens = RATE_BURST, UpdatedAt = _now() };
                    _hosts.Add(key, state);
                }

                return state;
            }

            private sealed class HostState
            {
                internal double Tokens { get; set; }
                internal double UpdatedAt { get; set; }
                internal int InFlight { get; set; }
            }

            private sealed class Lease : IDisposable
            {
                private HostState _host;

                internal Lease(HostState host) => _host = host;

                public void Dispose()
                {
                    if (_host == null)
                    {
                        return;
                    }

                    _host.InFlight--;
                    _host = null;
                }
            }
        }
    }
}
