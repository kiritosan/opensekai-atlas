using System;
using System.IO;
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
        public void AStoredPreviewIsFoundAgainByItsHashOrUrl()
        {
            var cache = new SonolusPreviewCache(_root);
            var hashed = new SonolusSrl("ABCDEF0123", "/preview/a");
            var unhashed = new SonolusSrl(null, "/preview/b");
            Assert.That(cache.Find(_server, hashed), Is.Null);

            string first = cache.Store(_server, hashed, new byte[] { 1, 2, 3 }, ".mp3");
            string second = cache.Store(_server, unhashed, new byte[] { 4, 5 }, ".ogg");
            Assert.That(Path.GetFileName(first), Is.EqualTo("abcdef0123.mp3"));
            Assert.That(cache.Find(_server, hashed), Is.EqualTo(first));
            Assert.That(cache.Find(_server, unhashed), Is.EqualTo(second));
            Assert.That(cache.Find(SonolusServerAddress.Parse("https://other.test"), unhashed), Is.Null, "the same path on another server is another file");
            Assert.That(cache.Find(_server, new SonolusSrl("abcdef0123", "/elsewhere")), Is.EqualTo(first), "the hash names the clip, wherever it is served");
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
