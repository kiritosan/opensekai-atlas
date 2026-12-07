using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Sonolus;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Covers of levels on a server. The first request downloads the image into a disk cache
    /// (named by its SHA-1 when the server gives one, else by its URL); decoding, shrinking and the
    /// palette are then the library's own <see cref="JacketThumbnails"/>. Downloads are rate-limited
    /// per host, requests for the same cover share one download, and a download is cancelled once
    /// every caller that asked for it has cancelled.
    /// </summary>
    internal sealed class RemoteCovers : IDisposable
    {
        internal const int MAX_PARALLEL = 2;
        internal const double RATE_BURST = 4;
        internal const double RATE_PER_SECOND = 2;

        private const long MAX_BYTES = 8L * 1024 * 1024;

        private readonly string _directory;
        private readonly JacketThumbnails _small;
        private readonly JacketThumbnails _large;
        private readonly Func<SonolusServerAddress, SonolusSrl, CancellationToken, UniTask<byte[]>> _download;
        private readonly CoverRateLimiter _limiter;
        private readonly Dictionary<string, PendingDownload> _pending = new Dictionary<string, PendingDownload>();
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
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
            _limiter = new CoverRateLimiter(now);
            if (createThumbnails)
            {
                string thumbnails = Path.Combine(Application.temporaryCachePath, "SonolusThumbnails");
                _small = new JacketThumbnails(thumbnails, JacketThumbnails.LIST_SIZE, 128);
                _large = new JacketThumbnails(thumbnails, JacketThumbnails.DETAIL_SIZE, 6);
            }
        }

        /// <summary>A cover already decoded at list size, for a cell that wants to skip the placeholder.</summary>
        internal bool TryGetLoaded(SonolusServerAddress server, SonolusSrl cover, out JacketThumbnail thumbnail)
        {
            thumbnail = JacketThumbnail.None;
            if (_small == null)
            {
                return false;
            }

            string path = PathOf(server, cover);
            return path != null && File.Exists(path) && _small.TryGetLoaded(path, 0, out thumbnail);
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

            return await thumbnails.LoadAsync(path, 0, cancellationToken);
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

            if (File.Exists(path))
            {
                return path;
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (!_pending.TryGetValue(path, out PendingDownload pending))
            {
                pending = new PendingDownload(_lifetime.Token);
                _pending[path] = pending;
                pending.Waiters = 1;
                DownloadAsync(server, cover, path, pending).Forget();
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
                if (pending.Waiters == 0 && !pending.Completion.Task.Status.IsCompleted())
                {
                    if (_pending.TryGetValue(path, out PendingDownload current) && ReferenceEquals(current, pending))
                    {
                        _pending.Remove(path);
                    }

                    pending.Cancel();
                }
            }
        }

        private async UniTaskVoid DownloadAsync(SonolusServerAddress server, SonolusSrl cover, string path, PendingDownload pending)
        {
            string result = null;
            string host = HostOf(server, cover);
            try
            {
                using IDisposable lease = await _limiter.EnterAsync(host, pending.Token);
                byte[] bytes = await _download(server, cover, pending.Token);
                pending.Token.ThrowIfCancellationRequested();
                if (SonolusLevelInstaller.ImageExtension(bytes) != null)
                {
                    await UniTask.RunOnThreadPool(() =>
                    {
                        Directory.CreateDirectory(_directory);
                        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                        File.WriteAllBytes(temporary, bytes);
                        if (!File.Exists(path))
                        {
                            File.Move(temporary, path);
                        }
                        else
                        {
                            File.Delete(temporary);
                        }
                    });
                    result = path;
                }
            }
            catch (OperationCanceledException)
            {
                // The card left the viewport, scrolling started, or the page closed.
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Sonolus] Cover download failed: " + exception.Message);
            }
            finally
            {
                if (_pending.TryGetValue(path, out PendingDownload current) && ReferenceEquals(current, pending))
                {
                    _pending.Remove(path);
                }

                pending.Dispose();
                pending.Completion.TrySetResult(result);
            }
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
