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
        public void PlainAddressesAreAskedForTheirSonolusCard(string input, string sonolus)
        {
            var result = ServerAddressClassifier.Classify(input);
            Assert.That(result.Guess, Is.EqualTo(ServerAddressGuess.SonolusOrWeb));
            Assert.That(result.Sonolus.BaseUrl, Is.EqualTo(sonolus));
            Assert.That(result.Web, Is.Not.Null, "kept as the website to add if it is not Sonolus");
        }

        [TestCase("https://opensekai.com/next/")]
        [TestCase("opensekai.com")]
        public void OpenSekaiIsAWebsiteWithoutAsking(string input)
        {
            var result = ServerAddressClassifier.Classify(input);
            Assert.That(result.Guess, Is.EqualTo(ServerAddressGuess.Web));
            Assert.That(result.Web, Does.StartWith("https://opensekai.com"));
        }

        [TestCase("https://opensekai.com", true)]
        [TestCase("https://OpenSekai.com/chart?id=1", true)]
        [TestCase("https://opensekai.com:8443/", false)]
        [TestCase("https://www.opensekai.com", false)]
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

        [Test]
        public void OnlyANetworkFailureLeavesTheTypeUnknown()
        {
            Assert.That(ServerAddressClassifier.MeansWebsite(SonolusException.ConnectionFailure("timeout")), Is.False);
            Assert.That(ServerAddressClassifier.MeansWebsite(SonolusException.InvalidResponse("not Sonolus")), Is.True);
            Assert.That(ServerAddressClassifier.MeansWebsite(new SonolusException("404", 404)), Is.True);
        }
    }
}
