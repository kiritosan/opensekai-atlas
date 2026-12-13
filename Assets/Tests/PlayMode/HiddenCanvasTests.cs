using System.Collections;
using NUnit.Framework;
using OpenSekai.App.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace OpenSekai.Tests.PlayMode
{
    /// <summary>
    /// The home pages hide by switching their outermost canvas off, or, once drawn ahead, only its
    /// camera, and keep their objects active, so parts that used to stop in OnDisable have to notice
    /// the canvas or the camera instead.
    /// </summary>
    public sealed class HiddenCanvasTests
    {
        private GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.Destroy(_root);
        }

        [UnityTest]
        public IEnumerator APressLetsGoWhenThePageCanvasIsSwitchedOff()
        {
            Canvas canvas = CreatePage(out RectTransform nested);
            var button = new GameObject("Button", typeof(RectTransform));
            button.transform.SetParent(nested, false);
            LibraryPressFeedback press = LibraryPressFeedback.Attach(button);

            press.OnPointerDown(new PointerEventData(null));
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.That(button.transform.localScale.x, Is.LessThan(1f), "pressed");

            canvas.enabled = false;
            yield return null;
            Assert.That(button.transform.localScale, Is.EqualTo(Vector3.one));
        }

        [UnityTest]
        public IEnumerator AChangingGradeWaitsWhileThePageCanvasIsOff()
        {
            Canvas canvas = CreatePage(out RectTransform nested);
            var label = new GameObject("Grade", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            label.transform.SetParent(nested, false);
            label.text = "A";
            canvas.enabled = false;
            MedalGradeTicker.Run(label, _ => "B");
            yield return null;
            yield return null;
            Assert.That(label.text, Is.EqualTo("A"));
            Assert.That(LibraryUi.IsOnShownCanvas(label), Is.False, "a nested canvas does not count as shown");

            canvas.enabled = true;
            yield return null;
            Assert.That(label.text, Is.EqualTo("B"));
            Assert.That(LibraryUi.IsOnShownCanvas(label), Is.True);
        }

        [UnityTest]
        public IEnumerator APressLetsGoAndAGradeWaitsWhenOnlyThePageCameraIsSwitchedOff()
        {
            Canvas canvas = CreatePage(out RectTransform nested);
            var cameraObject = new GameObject("PageCamera", typeof(Camera));
            cameraObject.transform.SetParent(_root.transform, false);
            Camera camera = cameraObject.GetComponent<Camera>();
            camera.targetTexture = new RenderTexture(16, 16, 24);
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            var button = new GameObject("Button", typeof(RectTransform));
            button.transform.SetParent(nested, false);
            LibraryPressFeedback press = LibraryPressFeedback.Attach(button);
            var label = new GameObject("Grade", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            label.transform.SetParent(nested, false);
            label.text = "A";

            press.OnPointerDown(new PointerEventData(null));
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.That(button.transform.localScale.x, Is.LessThan(1f), "pressed");

            // Hidden the way a page drawn ahead hides: the canvas stays on, its camera goes off.
            camera.enabled = false;
            LibraryUi.RaisePageHidden(canvas);
            MedalGradeTicker.Run(label, _ => "B");
            yield return null;
            yield return null;
            Assert.That(button.transform.localScale, Is.EqualTo(Vector3.one));
            Assert.That(label.text, Is.EqualTo("A"));
            Assert.That(LibraryUi.IsOnShownCanvas(label), Is.False);

            camera.enabled = true;
            yield return null;
            Assert.That(label.text, Is.EqualTo("B"));
            Object.Destroy(camera.targetTexture);
        }

        /// <summary>A root canvas with a nested canvas under it, the way the pages hold their lists.</summary>
        private Canvas CreatePage(out RectTransform nested)
        {
            _root = new GameObject("PageCanvas", typeof(RectTransform));
            Canvas canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var inner = new GameObject("List", typeof(RectTransform));
            inner.transform.SetParent(_root.transform, false);
            inner.AddComponent<Canvas>();
            nested = (RectTransform)inner.transform;
            return canvas;
        }
    }
}
