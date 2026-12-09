using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Sonolus;
using UnityEngine.TestTools;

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

        // P2-9: a request that went out is not thrown away because the page hid or the card scrolled off;
        // only leaving the server screens (Dispose) aborts it.
        [UnityTest]
        public IEnumerator ASentDownloadOutlivesItsCallersAndALaterCallerJoinsIt() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("charts.test");
            byte[] png = Png(4);
            var cover = new SonolusSrl(SonolusLevelInstaller.Sha1Hex(png), "/covers/a.png");
            var tokens = new List<CancellationToken>();
            var sources = new List<UniTaskCompletionSource<byte[]>>();
            var covers = new RemoteCovers(_tempDirectory, (_, _, token) =>
            {
                tokens.Add(token);
                var source = new UniTaskCompletionSource<byte[]>();
                sources.Add(source);
                return source.Task.AttachExternalCancellation(token);
            }, () => _now);
            try
            {
                using var firstCts = new CancellationTokenSource();
                using var secondCts = new CancellationTokenSource();
                UniTask<string> first = covers.FetchAsync(server, cover, firstCts.Token);
                UniTask<string> second = covers.FetchAsync(server, cover, secondCts.Token);
                Assert.That(tokens, Has.Count.EqualTo(1), "concurrent callers share one download");

                firstCts.Cancel();
                secondCts.Cancel();
                Assert.Throws<OperationCanceledException>(() => first.GetAwaiter().GetResult());
                Assert.Throws<OperationCanceledException>(() => second.GetAwaiter().GetResult());
                Assert.That(tokens[0].IsCancellationRequested, Is.False, "a request already sent keeps running");

                UniTask<string> third = covers.FetchAsync(server, cover, default);
                Assert.That(tokens, Has.Count.EqualTo(1), "a caller coming back joins the request in flight");
                sources[0].TrySetResult(png);
                Assert.That(await third, Is.EqualTo(SonolusCoverCache.VerifiedPathOf(_tempDirectory, cover)));

                var other = new SonolusSrl(SonolusLevelInstaller.Sha1Hex(Png(5)), "/covers/b.png");
                UniTask<string> left = covers.FetchAsync(server, other, default);
                Assert.That(tokens, Has.Count.EqualTo(2));
                covers.Dispose();
                Assert.That(tokens[1].IsCancellationRequested, Is.True, "leaving the server screens aborts what is in flight");
                Assert.That(await left, Is.Null);
            }
            finally
            {
                covers.Dispose();
            }
        });

        // A download still waiting for its turn has cost the server nothing: it is dropped when nobody waits.
        [UnityTest]
        public IEnumerator ADownloadWaitingForItsTurnIsDroppedWhenEveryCallerCancels() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("charts.test");
            var urls = new List<string>();
            var sources = new List<UniTaskCompletionSource<byte[]>>();
            using var covers = new RemoteCovers(_tempDirectory, (_, cover, token) =>
            {
                urls.Add(cover.Url);
                var source = new UniTaskCompletionSource<byte[]>();
                sources.Add(source);
                return source.Task.AttachExternalCancellation(token);
            }, () => _now);

            for (int i = 0; i < RemoteCovers.MAX_PARALLEL; i++)
            {
                covers.FetchAsync(server, new SonolusSrl(null, "/covers/busy" + i + ".png"), default).Forget();
            }

            using var waitingCts = new CancellationTokenSource();
            UniTask<string> waiting = covers.FetchAsync(server, new SonolusSrl(null, "/covers/waiting.png"), waitingCts.Token);
            Assert.That(urls, Has.Count.EqualTo(RemoteCovers.MAX_PARALLEL), "the host's slots are full");
            waitingCts.Cancel();
            Assert.Throws<OperationCanceledException>(() => waiting.GetAwaiter().GetResult());

            foreach (UniTaskCompletionSource<byte[]> source in sources.ToArray())
            {
                source.TrySetResult(Png(6));
            }

            await UniTask.DelayFrame(5);
            Assert.That(urls, Has.No.Member("/covers/waiting.png"), "a cover nobody waits for any more is not requested");

            // Dropped is not failed: the failure memory would keep it from being asked for for five minutes.
            UniTask<string> again = covers.FetchAsync(server, new SonolusSrl(null, "/covers/waiting.png"), default);
            await UniTask.DelayFrame(2);
            Assert.That(urls, Has.Member("/covers/waiting.png"), "a cancelled wait is not remembered as a failure");
            sources[sources.Count - 1].TrySetResult(Png(6));
            Assert.That(await again, Is.Not.Null);
        });

        // P2-7: signed or mirrored URLs of the same bytes in flight together are one request.
        [UnityTest]
        public IEnumerator ConcurrentUrlsOfTheSameSha1ShareOneDownload() => UniTask.ToCoroutine(async () =>
        {
            byte[] png = Png(7);
            string sha1 = SonolusLevelInstaller.Sha1Hex(png);
            var source = new UniTaskCompletionSource<byte[]>();
            int downloads = 0;
            using var covers = new RemoteCovers(_tempDirectory, (_, _, token) =>
            {
                downloads++;
                return source.Task.AttachExternalCancellation(token);
            }, () => _now);

            UniTask<string> first = covers.FetchAsync(SonolusServerAddress.Parse("charts.test"),
                new SonolusSrl(sha1, "/covers/a.png?signature=1"), default);
            UniTask<string> second = covers.FetchAsync(SonolusServerAddress.Parse("mirror.test"),
                new SonolusSrl(sha1, "/covers/a.png?signature=2"), default);
            Assert.That(downloads, Is.EqualTo(1));
            source.TrySetResult(png);
            string path = await first;
            Assert.That(await second, Is.EqualTo(path));
            Assert.That(path, Is.EqualTo(SonolusCoverCache.VerifiedPathOf(_tempDirectory, new SonolusSrl(sha1, "/x"))));
        });

        // P2-14: a cover that failed is not asked for again on every bind, until the memory lapses.
        [UnityTest]
        public IEnumerator AFailedCoverIsNotAskedForAgainForAWhile() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("charts.test");
            var broken = new SonolusSrl(null, "/covers/broken.png");
            var html = new SonolusSrl(null, "/covers/page.png");
            int downloads = 0;
            using var covers = new RemoteCovers(_tempDirectory, (_, cover, _) =>
            {
                downloads++;
                return ReferenceEquals(cover, broken)
                    ? UniTask.FromException<byte[]>(new SonolusException("404", 404))
                    : UniTask.FromResult(new byte[] { (byte)'<', (byte)'h', (byte)'t', (byte)'m', (byte)'l' });
            }, () => _now);

            Assert.That(await covers.FetchAsync(server, broken, default), Is.Null);
            Assert.That(await covers.FetchAsync(server, html, default), Is.Null);
            Assert.That(downloads, Is.EqualTo(2));

            Assert.That(await covers.FetchAsync(server, broken, default), Is.Null);
            Assert.That(await covers.FetchAsync(server, html, default), Is.Null);
            Assert.That(downloads, Is.EqualTo(2), "failed covers are not requested again at once");

            _now += RemoteCovers.FAILURE_MEMORY_SECONDS + 1;
            Assert.That(await covers.FetchAsync(server, broken, default), Is.Null);
            Assert.That(downloads, Is.EqualTo(3), "after a while a failed cover is asked for once more");
        });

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

        // A cover whose bytes match its SHA-1 is one file, whatever URL (signed, mirrored, another level) serves it.
        [UnityTest]
        public IEnumerator ACoverThatMatchesItsSha1IsSharedByEveryUrlServingIt() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("charts.test");
            byte[] png = Png(1);
            string sha1 = SonolusLevelInstaller.Sha1Hex(png);
            int downloads = 0;
            using var covers = new RemoteCovers(_tempDirectory, (_, _, _) =>
            {
                downloads++;
                return UniTask.FromResult(png);
            }, () => _now);

            var signed = new SonolusSrl(sha1, "/covers/a.png?signature=1");
            string first = await covers.FetchAsync(server, signed, default);
            string second = await covers.FetchAsync(SonolusServerAddress.Parse("mirror.test"),
                new SonolusSrl(sha1.ToUpperInvariant(), "/covers/a.png?signature=2"), default);

            Assert.That(downloads, Is.EqualTo(1));
            Assert.That(first, Is.EqualTo(SonolusCoverCache.VerifiedPathOf(_tempDirectory, signed)));
            Assert.That(File.GetLastWriteTimeUtc(first).Ticks % TimeSpan.TicksPerSecond, Is.Zero,
                "a stored cover's write time is in whole seconds, as utime() keeps it on a phone");
            Assert.That(second, Is.EqualTo(first));

            var stale = new SonolusSrl(new string('0', 40), "/covers/b.png");
            string third = await covers.FetchAsync(server, stale, default);
            Assert.That(downloads, Is.EqualTo(2));
            Assert.That(third, Is.EqualTo(SonolusCoverCache.PathOf(_tempDirectory, server, stale)),
                "bytes that do not match their SHA-1 stay scoped to their URL");
        });

        // Updating from 1.1.3 does not download the covers it already kept under their bare hash again.
        [UnityTest]
        public IEnumerator ACoverThe113CacheKeptIsCheckedAndTakenOver() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("charts.test");
            byte[] png = Png(2);
            var kept = new SonolusSrl(SonolusLevelInstaller.Sha1Hex(png), "/covers/kept.png");
            var wrong = new SonolusSrl(SonolusLevelInstaller.Sha1Hex(Png(3)), "/covers/wrong.png");
            Directory.CreateDirectory(_tempDirectory);
            string keptLegacy = SonolusCoverCache.LegacyPathOf(_tempDirectory, kept, ".img");
            string wrongLegacy = SonolusCoverCache.LegacyPathOf(_tempDirectory, wrong, ".img");
            File.WriteAllBytes(keptLegacy, png);
            File.WriteAllBytes(wrongLegacy, png);
            var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(keptLegacy, old);
            File.SetLastAccessTimeUtc(keptLegacy, old);
            int downloads = 0;
            using var covers = new RemoteCovers(_tempDirectory, (_, _, _) =>
            {
                downloads++;
                return UniTask.FromResult(Png(3));
            }, () => _now);

            string adopted = await covers.FetchAsync(server, kept, default);
            Assert.That(downloads, Is.Zero);
            Assert.That(adopted, Is.EqualTo(SonolusCoverCache.VerifiedPathOf(_tempDirectory, kept)));
            Assert.That(File.ReadAllBytes(adopted), Is.EqualTo(png));
            Assert.That(File.Exists(keptLegacy), Is.False);
            Assert.That(SonolusCoverCache.LastUsedUtc(new FileInfo(adopted)), Is.GreaterThan(DateTime.UtcNow.AddMinutes(-5)),
                "a cover taken over is marked used, so the next trim does not pick it first");

            string downloaded = await covers.FetchAsync(server, wrong, default);
            Assert.That(downloads, Is.EqualTo(1), "a kept file that is not the declared cover is downloaded again");
            Assert.That(File.Exists(wrongLegacy), Is.False);
            Assert.That(File.ReadAllBytes(downloaded), Is.EqualTo(Png(3)));
        });

        // P3-6: 1.1.3 named a cover without a usable hash by its URL (u<FNV-1a>.img); those are taken over as well,
        // and one that is not an image is dropped rather than kept.
        [UnityTest]
        public IEnumerator ACoverThe113CacheKeptUnderItsUrlIsTakenOver() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("charts.test");
            var unhashed = new SonolusSrl(null, "/covers/a.png");
            var broken = new SonolusSrl(null, "/covers/b.png");
            Directory.CreateDirectory(_tempDirectory);
            string legacy = SonolusCoverCache.LegacyUrlPathOf(_tempDirectory, server, unhashed);
            Assert.That(Path.GetFileName(legacy), Does.Match("^u[0-9a-f]{16}\\.img$"));
            Assert.That(SonolusCoverCache.LegacyUrlPathOf(_tempDirectory, server, new SonolusSrl(new string('a', 16), "/covers/a.png")),
                Is.Null, "a cover with a 16–128 digit hex hash was named by it");
            // The name 1.1.3 wrote: FNV-1a 64 over the UTF-8 bytes of the URL, not over its characters.
            Assert.That(Path.GetFileName(SonolusCoverCache.LegacyUrlPathOf(_tempDirectory, server,
                new SonolusSrl(null, "https://cdn.test/封面.png"))), Is.EqualTo("u21e5067689d2e6ab.img"));
            File.WriteAllBytes(legacy, Png(5));
            string brokenLegacy = SonolusCoverCache.LegacyUrlPathOf(_tempDirectory, server, broken);
            File.WriteAllBytes(brokenLegacy, new byte[] { (byte)'<', (byte)'h', (byte)'t', (byte)'m', (byte)'l', 0, 0, 0 });
            int downloads = 0;
            using var covers = new RemoteCovers(_tempDirectory, (_, _, _) =>
            {
                downloads++;
                return UniTask.FromResult(Png(6));
            }, () => _now);

            string adopted = await covers.FetchAsync(server, unhashed, default);
            Assert.That(downloads, Is.Zero);
            Assert.That(adopted, Is.EqualTo(SonolusCoverCache.PathOf(_tempDirectory, server, unhashed)));
            Assert.That(File.ReadAllBytes(adopted), Is.EqualTo(Png(5)));
            Assert.That(File.Exists(legacy), Is.False);

            Assert.That(await covers.FetchAsync(server, broken, default), Is.Not.Null);
            Assert.That(downloads, Is.EqualTo(1), "a kept file that is not an image is downloaded again");
            Assert.That(File.Exists(brokenLegacy), Is.False);
        });

        // P3-6: 1.1.3 named a cover by any 16–128 digit hex hash, not only a SHA-1. Such a hash cannot vouch for the
        // bytes, so the file moves to the cover's own unverified name instead of being deleted.
        [UnityTest]
        public IEnumerator ACoverThe113CacheKeptUnderAHashThatIsNotASha1IsTakenOver() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("charts.test");
            var cover = new SonolusSrl(new string('C', 64), "/covers/c.png");
            Assert.That(cover.Sha1, Is.Null);
            Directory.CreateDirectory(_tempDirectory);
            string legacy = SonolusCoverCache.LegacyPathOf(_tempDirectory, cover, ".img");
            Assert.That(Path.GetFileName(legacy), Is.EqualTo(new string('c', 64) + ".img"), "1.1.3 lowercased the hash");
            File.WriteAllBytes(legacy, Png(7));
            int downloads = 0;
            using var covers = new RemoteCovers(_tempDirectory, (_, _, _) =>
            {
                downloads++;
                return UniTask.FromResult(Png(8));
            }, () => _now);

            string adopted = await covers.FetchAsync(server, cover, default);
            Assert.That(downloads, Is.Zero);
            Assert.That(adopted, Is.EqualTo(SonolusCoverCache.PathOf(_tempDirectory, server, cover)));
            Assert.That(File.ReadAllBytes(adopted), Is.EqualTo(Png(7)));
            Assert.That(File.Exists(legacy), Is.False);
        });

        // P3-7: a write a crash cut short leaves <name>.<guid>.tmp, which no cover pattern counts; the trim removes old ones.
        [Test]
        public void TheTrimDeletesWritesThatNeverFinished()
        {
            Directory.CreateDirectory(_tempDirectory);
            string stale = Path.Combine(_tempDirectory, "sha1-abc.img." + Guid.NewGuid().ToString("N") + ".tmp");
            string fresh = Path.Combine(_tempDirectory, "sha1-def.img." + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllBytes(stale, new byte[16]);
            File.WriteAllBytes(fresh, new byte[16]);
            File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddMinutes(-SonolusCoverCache.STALE_TEMPORARY_MINUTES - 1));

            SonolusCoverCache.Trim(_tempDirectory, null, null, null);
            Assert.That(File.Exists(stale), Is.False);
            Assert.That(File.Exists(fresh), Is.True, "a write under way is left alone");
        }

        // A cover downloaded again after the trim deleted it must not hit the failed load of the deleted file.
        [Test]
        public void ACoverWrittenAgainGetsANewThumbnailKey()
        {
            Directory.CreateDirectory(_tempDirectory);
            string path = Path.Combine(_tempDirectory, "cover.img");
            long missing = RemoteCovers.VersionOf(path);
            File.WriteAllBytes(path, Png(4));
            File.SetLastWriteTimeUtc(path, new DateTime(2026, 12, 7, 10, 0, 0, 500, DateTimeKind.Utc));
            RemoteCovers.StampWritten(path);
            long written = RemoteCovers.VersionOf(path);
            Assert.That(written, Is.Not.EqualTo(missing));
            Assert.That(File.GetLastWriteTimeUtc(path), Is.EqualTo(new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc)));

            File.Delete(path);
            File.WriteAllBytes(path, Png(4));
            RemoteCovers.StampWritten(path);
            Assert.That(RemoteCovers.VersionOf(path), Is.Not.EqualTo(written));
        }

        private static byte[] Png(byte seed) => Png(seed, 16, 16);

        // A PNG signature and IHDR naming the size; enough for the header checks, not a decodable image.
        private static byte[] Png(byte seed, uint width, uint height) => new byte[]
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width,
            (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height, 8, 6, 0, 0, 0, seed
        };

        // P2-13: a cover whose header names an image too large to decode is a failure, remembered like any other.
        [UnityTest]
        public IEnumerator ACoverTooLargeToDecodeIsNotKeptAndNotAskedForAgain() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("charts.test");
            byte[] huge = Png(8, 20000, 20000);
            var cover = new SonolusSrl(SonolusLevelInstaller.Sha1Hex(huge), "/covers/huge.png");
            int downloads = 0;
            using var covers = new RemoteCovers(_tempDirectory, (_, _, _) =>
            {
                downloads++;
                return UniTask.FromResult(huge);
            }, () => _now);

            Assert.That(await covers.FetchAsync(server, cover, default), Is.Null);
            Assert.That(File.Exists(SonolusCoverCache.VerifiedPathOf(_tempDirectory, cover)), Is.False);
            Assert.That(File.Exists(SonolusCoverCache.PathOf(_tempDirectory, server, cover)), Is.False);
            Assert.That(await covers.FetchAsync(server, cover, default), Is.Null);
            Assert.That(downloads, Is.EqualTo(1), "a refused cover is not requested again at once");
        });

        [Test]
        public void ImageSizeIsReadFromPngAndJpegHeaders()
        {
            Assert.That(ImageBounds.TryReadSize(Png(1, 740, 512), out int width, out int height), Is.True);
            Assert.That((width, height), Is.EqualTo((740, 512)));
            Assert.That(ImageBounds.HeaderFits(Png(1, 740, 512)), Is.True);
            Assert.That(ImageBounds.HeaderFits(Png(1, 20000, 20000)), Is.False);
            Assert.That(ImageBounds.HeaderFits(Png(1, 4096, 4096)), Is.False, "16 M pixels is over the pixel cap");
            Assert.That(ImageBounds.HeaderFits(Png(1, 0xFFFFFFFF, 1)), Is.False, "a size past int is refused, not wrapped");
            Assert.That(ImageBounds.HeaderFits(Png(1, 0, 16)), Is.False);

            // SOI, an APP0 segment of 16 bytes, then SOF0 naming 600 high by 800 wide.
            var jpeg = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 };
            jpeg.AddRange(new byte[14]);
            jpeg.AddRange(new byte[] { 0xFF, 0xC0, 0x00, 0x11, 0x08, 0x02, 0x58, 0x03, 0x20, 0x03 });
            Assert.That(ImageBounds.TryReadSize(jpeg.ToArray(), out width, out height), Is.True);
            Assert.That((width, height), Is.EqualTo((800, 600)));
            jpeg[^3] = 0xFF;
            jpeg[^2] = 0xFF;
            Assert.That(ImageBounds.HeaderTooLarge(jpeg.ToArray()), Is.True, "65535 wide is over the side cap");

            Assert.That(ImageBounds.TryReadSize(new byte[] { 0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x02 }, out _, out _), Is.False,
                "no SOF before the scan");
            Assert.That(ImageBounds.HeaderTooLarge(new byte[] { 1, 2, 3 }), Is.False, "an unreadable header is left to the decoder");
            Assert.That(ImageBounds.TryReadSize(Png(1, 16, 16).AsSpan(0, 20).ToArray(), out _, out _), Is.False, "cut-off IHDR");
        }

        // P3-24: the thumbnails are named after the cover's write time, so a reuse marks the access time instead.
        [Test]
        public void ReusingACachedCoverKeepsTheWriteTimeItsThumbnailsAreNamedAfter()
        {
            var server = SonolusServerAddress.Parse("charts.test");
            var cover = new SonolusSrl("0123456789abcdef0123456789abcdef01234567", "/covers/cached.png");
            string cachedPath = SonolusCoverCache.PathOf(_tempDirectory, server, cover);
            Directory.CreateDirectory(_tempDirectory);
            File.WriteAllBytes(cachedPath, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
            DateTime written = DateTime.UtcNow.AddHours(-3);
            File.SetLastWriteTimeUtc(cachedPath, written);
            File.SetLastAccessTimeUtc(cachedPath, written);
            string[] before = RemoteCovers.ThumbnailsOf(cachedPath, 8, written.Ticks).ToArray();

            using var covers = new RemoteCovers(_tempDirectory, (_, _, _) => UniTask.FromResult(Array.Empty<byte>()), () => _now);
            covers.FetchAsync(server, cover, default).GetAwaiter().GetResult();
            SonolusCoverCache.TryRead(_tempDirectory, server, cover);

            var file = new FileInfo(cachedPath);
            Assert.That(file.LastWriteTimeUtc, Is.EqualTo(written));
            Assert.That(SonolusCoverCache.LastUsedUtc(file), Is.GreaterThan(written.AddHours(1)), "the reuse is still seen by the trim");
            Assert.That(RemoteCovers.ThumbnailsOf(cachedPath, file.Length, file.LastWriteTimeUtc.Ticks), Is.EqualTo(before));
        }

        // P3-24: covers and their thumbnails share the quota, a deleted cover takes its thumbnails, orphans go first.
        [Test]
        public void TrimCountsThumbnailsAndDeletesThemWithTheirCover()
        {
            string covers = Path.Combine(_tempDirectory, "covers");
            string thumbnails = Path.Combine(_tempDirectory, "thumbnails");
            Directory.CreateDirectory(covers);
            Directory.CreateDirectory(thumbnails);
            var paths = new string[3];
            var names = new string[3][];
            DateTime now = DateTime.UtcNow;
            for (int i = 0; i < paths.Length; i++)
            {
                paths[i] = Path.Combine(covers, "cover" + i + ".img");
                File.WriteAllBytes(paths[i], new byte[100]);
                DateTime used = now.AddMinutes(-30 + i * 10);
                File.SetLastWriteTimeUtc(paths[i], used.AddHours(-1));
                File.SetLastAccessTimeUtc(paths[i], used);
                names[i] = ThumbnailsOf(paths[i]).ToArray();
                foreach (string name in names[i])
                {
                    File.WriteAllBytes(Path.Combine(thumbnails, name), new byte[50]);
                }
            }
            string orphan = Path.Combine(thumbnails, "0000000000000000.thumb");
            File.WriteAllBytes(orphan, new byte[50]);

            // 300 bytes of covers and 300 of their thumbnails: over 450 until the cover used longest ago goes.
            RemoteCovers.TrimCache(covers, null, thumbnails, 450);

            Assert.That(File.Exists(orphan), Is.False, "a thumbnail of no cover goes first");
            Assert.That(File.Exists(paths[0]), Is.False);
            Assert.That(names[0].Select(name => File.Exists(Path.Combine(thumbnails, name))), Has.All.False,
                "the deleted cover's thumbnails go with it");
            Assert.That(File.Exists(paths[1]) && File.Exists(paths[2]), Is.True);
            Assert.That(names[2].Select(name => File.Exists(Path.Combine(thumbnails, name))), Has.All.True);

            // The cover just stored stays even when it is the one used longest ago.
            File.SetLastAccessTimeUtc(paths[1], now.AddDays(-1));
            RemoteCovers.TrimCache(covers, paths[1], thumbnails, 250);
            Assert.That(File.Exists(paths[1]), Is.True);
            Assert.That(File.Exists(paths[2]), Is.False);
        }

        private static IEnumerable<string> ThumbnailsOf(string coverPath)
        {
            var file = new FileInfo(coverPath);
            return RemoteCovers.ThumbnailsOf(coverPath, file.Length, file.LastWriteTimeUtc.Ticks);
        }
    }
}
