using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Sonolus;

namespace OpenSekai.Tests.EditMode.Sonolus
{
    public sealed class RemoteCoversTests
    {
        private double _now;
        private string _tempDirectory;

        [SetUp]
        public void SetUp()
        {
            _now = 100;
            _tempDirectory = Path.Combine(Path.GetTempPath(), "OpenSekai-RemoteCovers-" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, true);
            }
        }

        [Test]
        public void CoverRateLimiterLimitsConcurrencyPerHost()
        {
            var limiter = new RemoteCovers.CoverRateLimiter(() => _now);
            var leases = new List<IDisposable>();
            for (int i = 0; i < RemoteCovers.MAX_PARALLEL; i++)
            {
                leases.Add(limiter.TryEnter("charts.test"));
            }

            Assert.That(leases, Has.None.Null);
            Assert.That(limiter.TryEnter("charts.test"), Is.Null, "additional covers wait for an in-flight download");
            Assert.That(limiter.TryEnter("other.test"), Is.Not.Null, "another host has its own limit");

            leases[0].Dispose();
            leases[0].Dispose();
            Assert.That(limiter.TryEnter("charts.test"), Is.Not.Null);
            Assert.That(limiter.TryEnter("charts.test"), Is.Null, "disposing a lease twice frees one slot");
        }

        [Test]
        public void CoverRateLimiterAllowsBurstThenRefillsAtConfiguredRate()
        {
            var limiter = new RemoteCovers.CoverRateLimiter(() => _now);
            int allowed = 0;
            for (int i = 0; i < 20; i++)
            {
                using IDisposable lease = limiter.TryEnter("charts.test");
                if (lease == null)
                {
                    break;
                }

                allowed++;
            }

            Assert.That(allowed, Is.EqualTo((int)RemoteCovers.RATE_BURST));
            Assert.That(limiter.TryEnter("charts.test"), Is.Null);

            _now += 1;
            int refilled = 0;
            while (true)
            {
                using IDisposable lease = limiter.TryEnter("charts.test");
                if (lease == null)
                {
                    break;
                }

                refilled++;
            }

            Assert.That(refilled, Is.EqualTo((int)RemoteCovers.RATE_PER_SECOND));
        }

        [Test]
        public void CancellingAllWaitersCancelsTheSharedDownloadAndAllowsRetry()
        {
            var server = SonolusServerAddress.Parse("charts.test");
            var cover = new SonolusSrl("abcdef0123456789abcdef0123456789abcdef01", "/covers/a.png");
            var tokens = new List<CancellationToken>();
            var pendingDownloads = new List<UniTaskCompletionSource<byte[]>>();

            using var covers = new RemoteCovers(_tempDirectory, (_, _, token) =>
            {
                tokens.Add(token);
                var source = new UniTaskCompletionSource<byte[]>();
                pendingDownloads.Add(source);
                return source.Task.AttachExternalCancellation(token);
            }, () => _now);

            using var firstCts = new CancellationTokenSource();
            using var secondCts = new CancellationTokenSource();
            UniTask<string> first = covers.FetchAsync(server, cover, firstCts.Token);
            UniTask<string> second = covers.FetchAsync(server, cover, secondCts.Token);

            Assert.That(tokens, Has.Count.EqualTo(1), "concurrent callers share one download");
            Assert.That(tokens[0].IsCancellationRequested, Is.False);

            firstCts.Cancel();
            Assert.Throws<OperationCanceledException>(() => first.GetAwaiter().GetResult());
            Assert.That(tokens[0].IsCancellationRequested, Is.False, "another caller is still waiting");

            secondCts.Cancel();
            Assert.Throws<OperationCanceledException>(() => second.GetAwaiter().GetResult());
            Assert.That(tokens[0].IsCancellationRequested, Is.True, "download cancels once every caller cancels");

            using var thirdCts = new CancellationTokenSource();
            UniTask<string> third = covers.FetchAsync(server, cover, thirdCts.Token);
            Assert.That(tokens, Has.Count.EqualTo(2), "a later caller starts a fresh download");
            Assert.That(tokens[1].IsCancellationRequested, Is.False);
            thirdCts.Cancel();
            Assert.Throws<OperationCanceledException>(() => third.GetAwaiter().GetResult());
        }

        [Test]
        public void CachedCoverOnDiskBypassesDownloaderAndRateLimiter()
        {
            var server = SonolusServerAddress.Parse("charts.test");
            var cover = new SonolusSrl("0123456789abcdef0123456789abcdef01234567", "/covers/cached.png");
            string cachedPath = SonolusCoverCache.PathOf(_tempDirectory, server, cover);
            Directory.CreateDirectory(_tempDirectory);
            File.WriteAllBytes(cachedPath, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

            int downloads = 0;
            using var covers = new RemoteCovers(_tempDirectory, (_, _, _) =>
            {
                downloads++;
                return UniTask.FromResult(Array.Empty<byte>());
            }, () => _now);

            string resolved = covers.FetchAsync(server, cover, default).GetAwaiter().GetResult();
            Assert.That(resolved, Is.EqualTo(cachedPath));
            Assert.That(downloads, Is.Zero);
        }
    }
}
