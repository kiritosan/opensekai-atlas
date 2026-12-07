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
    }
}
