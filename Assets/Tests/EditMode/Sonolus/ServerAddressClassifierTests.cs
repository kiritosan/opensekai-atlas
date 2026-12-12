using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenSekai.App.Server;
using OpenSekai.Infrastructure.Sonolus;

namespace OpenSekai.Tests.EditMode.Sonolus
{
    /// <summary>添加服务器 sorts what was typed into a Sonolus server or a website without being told which.</summary>
    public sealed class ServerAddressClassifierTests
    {
        [TestCase("sonolus://untitledcharts.com/levels/UnCh-1acf28f11b564a13a3d13bae634e92dc")]
        [TestCase("https://open.sonolus.com/untitledcharts.com/levels/UnCh-1acf28f11b564a13a3d13bae634e92dc")]
        [TestCase("open.sonolus.com/untitledcharts.com")]
        [TestCase("https://untitledcharts.com/levels/UnCh-1acf28f11b564a13a3d13bae634e92dc")]
        public void SonolusLinksAreOnlySonolus(string input)
        {
            var result = ServerAddressClassifier.Classify(input);
            Assert.That(result.Guess, Is.EqualTo(ServerAddressGuess.Sonolus));
            Assert.That(result.Sonolus.BaseUrl, Is.EqualTo("https://untitledcharts.com"));
            Assert.That(result.Web, Is.Null);
        }

        [TestCase("untitledcharts.com", "https://untitledcharts.com")]
        [TestCase("https://coconut.sonolus.com/next-sekai", "https://coconut.sonolus.com/next-sekai")]
        [TestCase("charts.example", "https://charts.example")]
        [TestCase("https://charts.example/?ref=open.sonolus.com", "https://charts.example")]
        [TestCase("https://charts.example/open.sonolus.com/guide", "https://charts.example/open.sonolus.com/guide")]
        [TestCase("https://open.sonolus.com.example", "https://open.sonolus.com.example")]
        public void PlainAddressesAreAskedForTheirSonolusCard(string input, string sonolus)
        {
            var result = ServerAddressClassifier.Classify(input);
            Assert.That(result.Guess, Is.EqualTo(ServerAddressGuess.SonolusOrWeb));
            Assert.That(result.Sonolus.BaseUrl, Is.EqualTo(sonolus));
            Assert.That(result.Web, Is.Not.Null, "kept as the website to add if it is not Sonolus");
        }

        [TestCase("https://opensekai.com/next/")]
        [TestCase("opensekai.com")]
        [TestCase("www.opensekai.com")]
        public void OpenSekaiIsAWebsiteWithoutAsking(string input)
        {
            var result = ServerAddressClassifier.Classify(input);
            Assert.That(result.Guess, Is.EqualTo(ServerAddressGuess.Web));
            Assert.That(result.Web, Does.StartWith("https://opensekai.com").Or.StartWith("https://www.opensekai.com"));
        }

        [TestCase("https://opensekai.com", true)]
        [TestCase("https://OpenSekai.com/chart?id=1", true)]
        [TestCase("https://opensekai.com:8443/", false)]
        [TestCase("https://www.opensekai.com", true)]
        [TestCase("https://www.opensekai.com.example", false)]
        [TestCase("https://charts.example", false)]
        [TestCase("not a url", false)]
        public void OnlyTheSiteItselfSkipsTheSonolusProbe(string address, bool site)
        {
            Assert.That(ServerAddressClassifier.IsOpenSekaiSite(address), Is.EqualTo(site));
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("http://charts.example")]
        [TestCase("ftp://charts.example")]
        public void UnusableAddressesSayWhy(string input)
        {
            var result = ServerAddressClassifier.Classify(input);
            Assert.That(result.Guess, Is.EqualTo(ServerAddressGuess.Invalid));
            Assert.That(result.Error, Is.Not.Empty);
        }

        // P2-1: only an answer that is not Sonolus data, or no such endpoint, makes a website. A busy, failing or
        // rate-limited server, a timeout or an answer over the size limit is shown and nothing is saved.
        [Test]
        public void OnlyAnAnswerThatIsNotSonolusMeansAWebsite()
        {
            Assert.That(ServerAddressClassifier.MeansWebsite(SonolusException.NotSonolusData()), Is.True);
            Assert.That(ServerAddressClassifier.MeansWebsite(new SonolusException("404", 404)), Is.True);
            Assert.That(ServerAddressClassifier.MeansWebsite(new SonolusException("405", 405)), Is.True);
            Assert.That(ServerAddressClassifier.MeansWebsite(new SonolusException("410", 410)), Is.True);

            Assert.That(ServerAddressClassifier.MeansWebsite(SonolusException.ConnectionFailure("timeout")), Is.False);
            Assert.That(ServerAddressClassifier.MeansWebsite(new SonolusException("429", 429)), Is.False);
            Assert.That(ServerAddressClassifier.MeansWebsite(new SonolusException("503", 503)), Is.False);
            Assert.That(ServerAddressClassifier.MeansWebsite(new SonolusException("500", 500)), Is.False);
            Assert.That(ServerAddressClassifier.MeansWebsite(new SonolusException("稍后再试")), Is.False, "the local rate limit");
            Assert.That(ServerAddressClassifier.MeansWebsite(SonolusException.InvalidResponse("资源超过大小限制（8 MiB）。")), Is.False);
        }

        [TestCase("{\"title\":\"Charts\",\"buttons\":[{\"type\":\"level\"}]}", true, true)]
        [TestCase("{\"buttons\":[{\"type\":\"post\"}]}", true, false)]
        [TestCase("{\"title\":\"Empty\",\"buttons\":[]}", true, false)]
        [TestCase("{\"title\":\"A website's JSON\"}", false, false)]
        [TestCase("{\"title\":\"Charts\",\"buttons\":{}}", false, false)]
        [TestCase("[]", false, false)]
        public void OnlyInfoWithAButtonsArrayIsSonolus(string json, bool sonolus, bool hasLevels)
        {
            SonolusServerInfo info = SonolusServerInfo.From(JToken.Parse(json));
            Assert.That(info != null, Is.EqualTo(sonolus));
            if (info != null) Assert.That(info.HasLevels, Is.EqualTo(hasLevels));
        }
    }
}
