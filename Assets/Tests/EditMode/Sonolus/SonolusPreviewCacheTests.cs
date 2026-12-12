using System;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Sonolus;

namespace OpenSekai.Tests.EditMode.Sonolus
{
    public sealed class SonolusPreviewCacheTests
    {
        private static readonly SonolusServerAddress _server = SonolusServerAddress.Parse("https://charts.test");
        private string _root;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "preview-cache-" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public void AStoredPreviewUsesItsUrlEvenWhenTheDeclaredHashIsShared()
        {
            var cache = new SonolusPreviewCache(_root);
            var hashed = new SonolusSrl("ABCDEF0123", "/preview/a");
            var unhashed = new SonolusSrl(null, "/preview/b");
            Assert.That(cache.Find(_server, hashed), Is.Null);

            string first = cache.Store(_server, hashed, new byte[] { 1, 2, 3 }, ".mp3");
            string second = cache.Store(_server, unhashed, new byte[] { 4, 5 }, ".ogg");
            Assert.That(cache.Find(_server, hashed), Is.EqualTo(first));
            Assert.That(cache.Find(_server, unhashed), Is.EqualTo(second));
            Assert.That(cache.Find(SonolusServerAddress.Parse("https://other.test"), unhashed), Is.Null, "the same path on another server is another file");
            var other = new SonolusSrl("abcdef0123", "/elsewhere");
            Assert.That(cache.Find(_server, other), Is.Null);
            string otherPath = cache.Store(_server, other, new byte[] { 4, 5 }, ".mp3");
            Assert.That(otherPath, Is.Not.EqualTo(first));
            Assert.That(File.ReadAllBytes(first), Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(cache.Store(_server, new SonolusSrl(new string('a', 2048), "/long"), new byte[2], ".wav"),
                Does.EndWith(".wav"));
        }

        [Test]
        public void AFirstPartIsKeptApartUntilTheWholeClipIsStored()
        {
            var cache = new SonolusPreviewCache(_root);
            byte[] whole = { 1, 2, 3, 4 };
            var clip = new SonolusSrl(SonolusLevelInstaller.Sha1Hex(whole), "/preview/a");
            Assert.That(cache.FindPart(_server, clip), Is.Null);

            string part = cache.StorePart(_server, clip, new byte[] { 1, 2, 9 }, 2, ".mp3");
            Assert.That(File.ReadAllBytes(part), Is.EqualTo(new byte[] { 1, 2 }), "only the bytes that came in");
            Assert.That(cache.FindPart(_server, clip), Is.EqualTo(part));
            Assert.That(cache.Find(_server, clip), Is.Null, "a part is not the clip");
            Assert.That(cache.FindPart(_server, new SonolusSrl(clip.Hash, "/preview/b")), Is.Null,
                "a part cannot be checked against the SHA-1, so it is not shared by another URL");

            string stored = cache.Store(_server, clip, whole, ".mp3");
            Assert.That(cache.Find(_server, clip), Is.EqualTo(stored));
            Assert.That(cache.FindPart(_server, clip), Is.Null, "storing the whole clip removes its part");
            Assert.That(File.Exists(part), Is.False);
        }

        // review-final M1-P2-9: the shorter part goes only once the longer one is written.
        [Test]
        public void APartThatCannotBeWrittenLeavesTheOneBefore()
        {
            var cache = new SonolusPreviewCache(_root);
            var clip = new SonolusSrl(null, "/preview/a");
            string part = cache.StorePart(_server, clip, new byte[] { 1, 2 }, 2, ".mp3");
            // More than there is to write stands in for a full disk.
            Assert.That(() => cache.StorePart(_server, clip, new byte[] { 1, 2, 3 }, 4, ".mp3"), Throws.Exception);
            Assert.That(cache.FindPart(_server, clip), Is.EqualTo(part));
            Assert.That(File.ReadAllBytes(part), Is.EqualTo(new byte[] { 1, 2 }));
            Assert.That(Directory.GetFiles(_root), Has.Length.EqualTo(1));

            string longer = cache.StorePart(_server, clip, new byte[] { 1, 2, 3 }, 3, ".wav");
            Assert.That(cache.FindPart(_server, clip), Is.EqualTo(longer));
            Assert.That(Directory.GetFiles(_root), Is.EqualTo(new[] { longer }), "a part of another kind goes as well");
        }

        // check-7: downloads of several clips write at once, and each trims what the others wrote.
        [Test]
        public void ClipsWrittenAtOnceDoNotFailEachOther()
        {
            var cache = new SonolusPreviewCache(_root, 4096);
            Assert.DoesNotThrow(() => Parallel.For(0, 8, writer =>
            {
                var clip = new SonolusSrl(null, "/preview/" + writer);
                var bytes = new byte[2048];
                for (int i = 1; i <= 100; i++)
                {
                    cache.StorePart(_server, clip, bytes, i * 20, ".mp3");
                    if (i % 10 == 0) cache.Store(_server, clip, bytes, ".mp3");
                }
            }));
        }

        [Test]
        public void AClipThatMatchesItsSha1IsSharedByEveryUrlServingIt()
        {
            var cache = new SonolusPreviewCache(_root);
            byte[] bytes = { 1, 2, 3 };
            string sha1 = SonolusLevelInstaller.Sha1Hex(bytes);
            string stored = cache.Store(_server, new SonolusSrl(sha1, "/preview?signature=1"), bytes, ".mp3");
            Assert.That(cache.Find(SonolusServerAddress.Parse("https://mirror.test"), new SonolusSrl(sha1.ToUpperInvariant(), "/preview?signature=2")),
                Is.EqualTo(stored));

            var stale = new SonolusSrl(new string('0', 40), "/stale");
            string other = cache.Store(_server, stale, bytes, ".mp3");
            Assert.That(cache.Find(_server, new SonolusSrl(new string('0', 40), "/elsewhere")), Is.Null,
                "bytes that do not match their SHA-1 stay scoped to their URL");
            Assert.That(cache.Find(_server, stale), Is.EqualTo(other));
        }

        [Test]
        public void AClipThe113CacheKeptIsCheckedAndTakenOver()
        {
            var cache = new SonolusPreviewCache(_root);
            byte[] bytes = { 7, 8, 9 };
            var kept = new SonolusSrl(SonolusLevelInstaller.Sha1Hex(bytes), "/kept");
            var wrong = new SonolusSrl(SonolusLevelInstaller.Sha1Hex(new byte[] { 1 }), "/wrong");
            Directory.CreateDirectory(_root);
            File.WriteAllBytes(Path.Combine(_root, kept.Sha1 + ".ogg"), bytes);
            File.WriteAllBytes(Path.Combine(_root, wrong.Sha1 + ".mp3"), bytes);

            Assert.That(cache.Find(_server, kept), Is.Null);
            Assert.That(cache.HasLegacy(_server, kept), Is.True);
            string adopted = cache.AdoptLegacy(_server, kept);
            Assert.That(adopted, Is.EqualTo(Path.Combine(_root, kept.VerifiedCacheKey + ".ogg")));
            Assert.That(cache.Find(_server, kept), Is.EqualTo(adopted));

            Assert.That(cache.AdoptLegacy(_server, wrong), Is.Null);
            Assert.That(cache.HasLegacy(_server, wrong), Is.False, "a kept clip that is not the declared one is deleted");
        }

        // P3-6: 1.1.3 named a clip without a hex hash by its URL (url-<SHA-256 prefix>); that family is taken over too.
        [Test]
        public void AClipThe113CacheKeptUnderItsUrlIsTakenOver()
        {
            var cache = new SonolusPreviewCache(_root);
            byte[] bytes = { 4, 5, 6 };
            var unhashed = new SonolusSrl(null, "/clips/a.mp3");
            var declared = new SonolusSrl("not-hex", "/clips/b.mp3");
            Directory.CreateDirectory(_root);
            string first = cache.LegacyUrlPathOf(_server, unhashed, ".mp3");
            string second = cache.LegacyUrlPathOf(_server, declared, ".mp3");
            Assert.That(Path.GetFileName(first), Does.Match("^url-[0-9a-f]{32}\\.mp3$"));
            Assert.That(Path.GetFileName(cache.LegacyUrlPathOf(_server, new SonolusSrl(null, "https://cdn.test/试听.mp3"), ".mp3")),
                Is.EqualTo("url-2f9280054371fd802c7b70e868eaa8f9.mp3"), "the name 1.1.3 wrote: SHA-256 of the URL's UTF-8 bytes");
            Assert.That(cache.LegacyUrlPathOf(_server, new SonolusSrl("abcdef", "/clips/a.mp3"), ".mp3"), Is.Null,
                "a clip with a hex hash was named by it");
            File.WriteAllBytes(first, bytes);
            File.WriteAllBytes(second, bytes);

            Assert.That(cache.HasLegacy(_server, unhashed), Is.True);
            string adopted = cache.AdoptLegacy(_server, unhashed);
            Assert.That(adopted, Is.EqualTo(Path.Combine(_root, SonolusPreviewCache.NameOf(_server, unhashed) + ".mp3")));
            Assert.That(File.Exists(first), Is.False);
            Assert.That(cache.Find(_server, unhashed), Is.EqualTo(adopted));
            Assert.That(cache.AdoptLegacy(_server, declared), Is.Not.Null);
            Assert.That(cache.HasLegacy(_server, declared), Is.False);
        }

        // P3-6: a clip 1.1.3 kept under a hex hash that is not a SHA-1 (any length) moves to the clip's own name.
        [Test]
        public void AClipThe113CacheKeptUnderAHashThatIsNotASha1IsTakenOver()
        {
            var cache = new SonolusPreviewCache(_root);
            byte[] bytes = { 3, 1, 4 };
            var clip = new SonolusSrl("ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789", "/clips/c.ogg");
            Assert.That(clip.Sha1, Is.Null);
            Directory.CreateDirectory(_root);
            string legacy = Path.Combine(_root, clip.Hash.ToLowerInvariant() + ".ogg");
            File.WriteAllBytes(legacy, bytes);

            Assert.That(cache.HasLegacy(_server, clip), Is.True);
            string adopted = cache.AdoptLegacy(_server, clip);
            Assert.That(adopted, Is.EqualTo(Path.Combine(_root, SonolusPreviewCache.NameOf(_server, clip) + ".ogg")));
            Assert.That(File.ReadAllBytes(adopted), Is.EqualTo(bytes));
            Assert.That(File.Exists(legacy), Is.False);
            Assert.That(cache.Find(_server, clip), Is.EqualTo(adopted));
        }

        [Test]
        public void TheClipsUsedLongestAgoGoFirstButNeverTheOneJustStored()
        {
            var cache = new SonolusPreviewCache(_root, 10);
            string old = cache.Store(_server, new SonolusSrl("aa", "/a"), new byte[4], ".mp3");
            string used = cache.Store(_server, new SonolusSrl("bb", "/b"), new byte[4], ".mp3");
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddMinutes(-10));
            File.SetLastWriteTimeUtc(used, DateTime.UtcNow.AddMinutes(-5));
            Assert.That(cache.Find(_server, new SonolusSrl("bb", "/b")), Is.EqualTo(used), "finding a clip marks it used");

            string latest = cache.Store(_server, new SonolusSrl("cc", "/c"), new byte[4], ".mp3");
            Assert.That(File.Exists(old), Is.False);
            Assert.That(File.Exists(used), Is.True);
            Assert.That(File.Exists(latest), Is.True);

            string large = cache.Store(_server, new SonolusSrl("dd", "/d"), new byte[32], ".mp3");
            Assert.That(File.Exists(large), Is.True, "a clip over the limit is still kept while it plays");
            Assert.That(Directory.GetFiles(_root), Has.Length.EqualTo(1));
        }
    }
}
