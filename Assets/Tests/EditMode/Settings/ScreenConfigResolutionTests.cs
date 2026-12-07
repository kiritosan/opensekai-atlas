using NUnit.Framework;
using Sekai.Live;

namespace OpenSekai.Tests.EditMode.Settings
{
    /// <summary>
    /// The 打歌分辨率 setting: the dropdown lists ScreenConfig.SupportedResolutions verbatim, and a cap
    /// shrinks the screen until its short edge fits, keeping the aspect and never enlarging it.
    /// </summary>
    public class ScreenConfigResolutionTests
    {
        [Test]
        public void TabletIsCappedOnItsShortEdgeAndKeepsItsAspect()
        {
            ScreenConfig.ScreenSize size = ScreenConfig.CapShortEdge(new ScreenConfig.ScreenSize(2800, 1840), 1080);

            Assert.That(size.height, Is.EqualTo(1080));
            Assert.That(size.width, Is.EqualTo(1643));
        }

        [Test]
        public void PortraitSizeIsCappedOnItsWidth()
        {
            ScreenConfig.ScreenSize size = ScreenConfig.CapShortEdge(new ScreenConfig.ScreenSize(1440, 3200), 720);

            Assert.That(size.width, Is.EqualTo(720));
            Assert.That(size.height, Is.EqualTo(1600));
        }

        [TestCase(1080)]
        [TestCase(1440)]
        [TestCase(ScreenConfig.RESOLUTION_NATIVE)]
        public void ScreenThatAlreadyFitsIsLeftAlone(int cap)
        {
            ScreenConfig.ScreenSize size = ScreenConfig.CapShortEdge(new ScreenConfig.ScreenSize(2400, 1080), cap);

            Assert.That(size.width, Is.EqualTo(2400));
            Assert.That(size.height, Is.EqualTo(1080));
        }

        [Test]
        public void DropdownStartsWithAutoAndNativeThenListsCapsInDescendingOrder()
        {
            int[] resolutions = ScreenConfig.SupportedResolutions;
            Assert.That(resolutions[0], Is.EqualTo(ScreenConfig.RESOLUTION_AUTO));
            Assert.That(resolutions[1], Is.EqualTo(ScreenConfig.RESOLUTION_NATIVE));
            for (int i = 3; i < resolutions.Length; i++)
            {
                Assert.That(resolutions[i], Is.LessThan(resolutions[i - 1]), $"cap at index {i}");
            }
        }

        [Test]
        public void UnsupportedValueFallsBackToAuto()
        {
            Assert.That(ScreenConfig.SanitizeResolution(900), Is.EqualTo(ScreenConfig.RESOLUTION_AUTO));
            Assert.That(ScreenConfig.SanitizeResolution(1080), Is.EqualTo(1080));
        }

        [Test]
        public void LabelsNameAutoNativeAndTheCap()
        {
            Assert.That(ScreenConfig.GetResolutionLabel(ScreenConfig.RESOLUTION_AUTO), Is.EqualTo("自动"));
            Assert.That(ScreenConfig.GetResolutionLabel(ScreenConfig.RESOLUTION_NATIVE), Is.EqualTo("原生"));
            Assert.That(ScreenConfig.GetResolutionLabel(720), Is.EqualTo("720p"));
        }
    }
}
