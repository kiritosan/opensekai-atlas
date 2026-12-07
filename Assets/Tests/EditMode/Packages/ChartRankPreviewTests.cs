using System;
using System.IO;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;

namespace OpenSekai.Tests.EditMode.Packages
{
    public sealed class ChartRankPreviewTests
    {
        [TestCase(429)]
        [TestCase(503)]
        public void PreviewHttpErrorKeepsThePublishedRank(long status)
        {
            string key = "os-" + Guid.NewGuid().ToString("N");
            var known = ChartRankCache.FromWeb("quality", 30, "published");
            ChartRankCache.Save(key, known);
            string file = Path.Combine(UnityEngine.Application.persistentDataPath, "ChartRanks", key + ".json");
            try
            {
                string saved = File.ReadAllText(file);
                UniTask<ChartRankCache.Verdict> Fetch(ChartRankCache.Verdict previous) =>
                    throw new SonolusException(SonolusClient.DescribeStatus(status), status);

                var check = ChartRankLookup.CheckRemoteAsync(key, "installed", 30, Fetch).GetAwaiter().GetResult();
                Assert.That(check.Outcome, Is.EqualTo(RankCheckOutcome.RetryLater));
                Assert.That(ChartRankCache.Read(key), Is.SameAs(known));
                Assert.That(File.ReadAllText(file), Is.EqualTo(saved));
            }
            finally { File.Delete(file); }
        }

        [Test]
        public void OpenSekaiChartsAreNotCheckedOnline()
        {
            var source = SongPackageSource.FromWeb("https://opensekai.com/next/chart?id=761", null);
            Assert.That(ChartRankCache.Key(source), Is.EqualTo("os-761"));
            UniTask<RankCheck> pending = ChartRankLookup.CheckAsync(source, null, "installed");
            Assert.That(pending.Status, Is.EqualTo(UniTaskStatus.Succeeded), "answered without a request");
            Assert.That(pending.GetAwaiter().GetResult().Outcome, Is.EqualTo(RankCheckOutcome.RetryLater));
        }
    }
}
