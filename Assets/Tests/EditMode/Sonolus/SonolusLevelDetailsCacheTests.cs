using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenSekai.Infrastructure.Sonolus;
using UnityEngine.TestTools;

namespace OpenSekai.Tests.EditMode.Sonolus
{
    public sealed class SonolusLevelDetailsCacheTests
    {
        private string _root;
        private double _now;
        private Func<string, string> _previousResponder;
        private readonly List<string> _asked = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "sonolus-details-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _now = 100;
            _asked.Clear();
            _previousResponder = SonolusClient.CaptureResponder;
            SonolusClient.CaptureResponder = url =>
            {
                string name = new Uri(url).AbsolutePath;
                name = name.Substring(name.LastIndexOf('/') + 1);
                _asked.Add(name);
                string path = Path.Combine(_root, name + ".json");
                File.WriteAllText(path, new JObject { ["item"] = new JObject { ["name"] = name, ["title"] = name } }.ToString());
                return new Uri(path).AbsoluteUri;
            };
        }

        [TearDown]
        public void TearDown()
        {
            SonolusClient.CaptureResponder = _previousResponder;
            Directory.Delete(_root, true);
        }

        [UnityTest]
        public IEnumerator ALevelOpenedAgainSoonIsNotAskedForAgain() => UniTask.ToCoroutine(async () =>
        {
            var client = new SonolusClient(SonolusServerAddress.Parse("https://charts.test"), () => _now);
            SonolusLevelDetails first = await client.GetLevelAsync("alpha", CancellationToken.None);
            _now += SonolusClient.DETAILS_LIFETIME_SECONDS - 1;
            Assert.That(await client.GetLevelAsync("alpha", CancellationToken.None), Is.SameAs(first));
            await client.GetLevelAsync("beta", CancellationToken.None);
            Assert.That(_asked, Is.EqualTo(new[] { "alpha", "beta" }));

            _now += 2;
            Assert.That(await client.GetLevelAsync("alpha", CancellationToken.None), Is.Not.SameAs(first), "kept details expire");
            await client.ReadLevelDetailsAsync("beta", CancellationToken.None);
            Assert.That(_asked, Is.EqualTo(new[] { "alpha", "beta", "alpha", "beta" }), "a Ranked check always reads the server");

            var other = new SonolusClient(SonolusServerAddress.Parse("https://charts.test"), () => _now);
            await other.GetLevelAsync("alpha", CancellationToken.None);
            Assert.That(_asked, Has.Count.EqualTo(5), "each server session keeps its own");
        });

        // review-check: each endpoint has its own JSON limit. 3 MiB of details is read (they are kept whole in the
        // package); the same size from a list is refused before parsing.
        [UnityTest]
        public IEnumerator DetailsMayBeLargerThanAList() => UniTask.ToCoroutine(async () =>
        {
            string padding = new string('x', 3 * 1024 * 1024);
            string details = Path.Combine(_root, "big-details.json");
            File.WriteAllText(details, new JObject { ["item"] = new JObject { ["name"] = "big", ["title"] = "big" }, ["description"] = padding }.ToString());
            string list = Path.Combine(_root, "big-list.json");
            File.WriteAllText(list, new JObject { ["items"] = new JArray(), ["pad"] = padding }.ToString());
            SonolusClient.CaptureResponder = url => new Uri(new Uri(url).AbsolutePath.EndsWith("/list") ? list : details).AbsoluteUri;
            var client = new SonolusClient(SonolusServerAddress.Parse("https://charts.test"), () => _now);

            Assert.That((await client.GetLevelAsync("big", CancellationToken.None)).Level.Name, Is.EqualTo("big"));
            SonolusException refused = null;
            try
            {
                await client.ListLevelsAsync(null, 0, null, CancellationToken.None);
            }
            catch (SonolusException exception)
            {
                refused = exception;
            }

            Assert.That(refused?.IsTooLarge, Is.True);
        });

        [UnityTest]
        public IEnumerator AnExplicitRefreshReplacesFreshCachedDetails() => UniTask.ToCoroutine(async () =>
        {
            var client = new SonolusClient(SonolusServerAddress.Parse("https://charts.test"), () => _now);
            SonolusLevelDetails first = await client.GetLevelAsync("alpha", CancellationToken.None);
            SonolusLevelDetails refreshed = await client.RefreshLevelAsync("alpha", CancellationToken.None);

            Assert.That(refreshed, Is.Not.SameAs(first));
            Assert.That(await client.GetLevelAsync("alpha", CancellationToken.None), Is.SameAs(refreshed));
            Assert.That(_asked, Is.EqualTo(new[] { "alpha", "alpha" }));
        });

        [UnityTest]
        public IEnumerator AFullCacheLetsOnlyItsLeastRecentlyUsedGo() => UniTask.ToCoroutine(async () =>
        {
            var client = new SonolusClient(SonolusServerAddress.Parse("https://charts.test"), () => _now);
            for (int i = 0; i < SonolusClient.MAX_KEPT_DETAILS; i++)
            {
                await client.GetLevelAsync("level" + i, CancellationToken.None);
            }

            SonolusLevelDetails first = await client.GetLevelAsync("level0", CancellationToken.None);
            await client.GetLevelAsync("one-more", CancellationToken.None);
            _asked.Clear();

            Assert.That(await client.GetLevelAsync("level0", CancellationToken.None), Is.SameAs(first), "read just now, so kept");
            await client.GetLevelAsync("level2", CancellationToken.None);
            Assert.That(_asked, Is.Empty, "the rest stay too");
            await client.GetLevelAsync("level1", CancellationToken.None);
            Assert.That(_asked, Is.EqualTo(new[] { "level1" }), "only the least recently used was let go");
        });
    }
}
