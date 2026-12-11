using NUnit.Framework;
using OpenSekai.App.UI;
using TMPro;
using UnityEngine;

namespace OpenSekai.Tests.EditMode
{
    /// <summary>The bottom toast: a short message is one pill, a long one wraps so it can be read in full.</summary>
    public sealed class UiToastTests
    {
        private const float SCREEN_HEIGHT = 1080f;
        private const float BOTTOM = 48f;

        private GameObject _canvas;
        private UiToast _toast;

        [SetUp]
        public void SetUp()
        {
            _canvas = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            ((RectTransform)_canvas.transform).sizeDelta = new Vector2(1920f, SCREEN_HEIGHT);
            _toast = new UiToast((RectTransform)_canvas.transform, BOTTOM, LibraryTheme.Colors.DefaultAccent);
        }

        [TearDown]
        public void TearDown()
        {
            _toast.Dispose();
            Object.DestroyImmediate(_canvas);
        }

        [Test]
        public void AShortMessageIsOnePill()
        {
            _toast.Show("已复制链接");

            Assert.That(Card.sizeDelta.y, Is.EqualTo(64f));
            Assert.That(Card.sizeDelta.x, Is.LessThan(UiToast.WRAP_WIDTH));
            Assert.That(Text.textWrappingMode, Is.EqualTo(TextWrappingModes.NoWrap));
        }

        [Test]
        public void ALongErrorWrapsInACardTallEnoughForAllOfIt()
        {
            string error = "没能读取服务器设置：" + new string('长', 120);
            _toast.Show(error);

            Assert.That(Card.sizeDelta.x, Is.EqualTo(UiToast.WRAP_WIDTH));
            Assert.That(Text.textWrappingMode, Is.EqualTo(TextWrappingModes.Normal));
            float wrapped = Text.GetPreferredValues(error, Text.rectTransform.rect.width, 0f).y;
            Assert.That(Card.sizeDelta.y, Is.GreaterThanOrEqualTo(wrapped + 36f), "every line fits inside the card");
        }

        [Test]
        public void AnEndlessMessageStopsBelowTheTopOfThePage()
        {
            _toast.Show(new string('长', 4000));

            Assert.That(Card.sizeDelta.y, Is.LessThanOrEqualTo(SCREEN_HEIGHT - BOTTOM));
            Assert.That(Text.overflowMode, Is.EqualTo(TextOverflowModes.Ellipsis));
        }

        [Test]
        public void TheShortToastAfterALongOneIsOnePillAgain()
        {
            _toast.Show(new string('长', 200));
            _toast.Show("已保存");

            Assert.That(Card.sizeDelta.y, Is.EqualTo(64f));
            Assert.That(Text.textWrappingMode, Is.EqualTo(TextWrappingModes.NoWrap));
        }

        private RectTransform Card => (RectTransform)_canvas.transform.Find("Toast");

        private TextMeshProUGUI Text => Card.Find("Text").GetComponent<TextMeshProUGUI>();
    }
}
