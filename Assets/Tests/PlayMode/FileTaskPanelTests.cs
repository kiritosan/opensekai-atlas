using System.Collections;
using NUnit.Framework;
using OpenSekai.App.Library;
using OpenSekai.App.UI;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace OpenSekai.Tests.PlayMode
{
    /// <summary>The card that covers a file import, from the tap to the end.</summary>
    public sealed class FileTaskPanelTests
    {
        private GameObject _canvas;
        private FileTaskPanel _panel;

        [SetUp]
        public void SetUp()
        {
            _canvas = new GameObject("FileTaskCanvas", typeof(Canvas));
            _panel = new FileTaskPanel((RectTransform)_canvas.transform);
        }

        [TearDown]
        public void TearDown()
        {
            _panel.Dispose();
            Object.Destroy(_canvas);
        }

        [Test]
        public void TheCardIsCompleteInItsFirstFrame()
        {
            _panel.Show("导入资源包", string.Empty, FileTaskPanel.Describe(DocumentPickStage.Opening, "资源包"), () => { });

            // The game stops drawing once the picker starts: a card still fading in would stay that way.
            Assert.That(_panel.IsOpen, Is.True);
            Assert.That(_canvas.GetComponentInChildren<CanvasGroup>().alpha, Is.EqualTo(1f));
            RectTransform fill = null;
            foreach (Image image in _canvas.GetComponentsInChildren<Image>())
            {
                if (image.name == "Fill") fill = image.rectTransform;
            }

            Assert.That(fill.anchorMin.x, Is.InRange(0f, 1f - (fill.anchorMax.x - fill.anchorMin.x)), "the bar shows in a frozen frame");
        }

        [UnityTest]
        public IEnumerator TheBarMovesAndTheBackKeyCancels()
        {
            int cancelled = 0;
            _panel.Show("导入资源包", string.Empty, "1", () => cancelled++);
            RectTransform fill = (RectTransform)_canvas.transform.Find("FileTask/Frame/Card/Body/Track/Fill");
            float before = fill.anchorMin.x;
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(fill.anchorMin.x, Is.Not.EqualTo(before));

            Assert.That(_panel.TryCancel(), Is.True);
            Assert.That(cancelled, Is.EqualTo(1));

            _panel.Show("导入资源包", string.Empty, "2", null);
            Assert.That(_panel.Status, Is.EqualTo("2"));
            Assert.That(_panel.TryCancel(), Is.True, "a step that cannot be stopped still holds the page");
            Assert.That(cancelled, Is.EqualTo(1));

            _panel.Hide();
            Assert.That(_panel.TryCancel(), Is.False);
        }
    }
}
