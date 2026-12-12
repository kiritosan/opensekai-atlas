using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenSekai.App.Server;
using OpenSekai.App.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace OpenSekai.Tests.PlayMode
{
    /// <summary>
    /// Putting the server list in another order: holding a card lifts it, the finger carries it, letting go saves the
    /// order. The pointer events are sent the way the input module sends them.
    /// </summary>
    public sealed class ServerCardOrderTests
    {
        private string _root;
        private ServerScreen _screen;
        private ServerRegistry _registry;
        private ServerListPage _list;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "server-order-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown()
        {
            _list?.Dispose();
            _list = null;
            if (_screen != null) UnityEngine.Object.Destroy(_screen.gameObject);
            _screen = null;
            Directory.Delete(_root, true);
        }

        private Camera Camera => _screen.GetComponentInChildren<Camera>(true);

        private string Order => string.Concat(_registry.Servers.Select(server => server.Name));

        private string SavedOrder => string.Concat(new ServerRegistry(_root).Servers.Select(server => server.Name));

        /// <summary>The list page over a registry of its own, with servers named A, B, C…</summary>
        private void Open(int servers)
        {
            _screen = ServerScreen.Create();
            _registry = new ServerRegistry(_root);
            _screen.Registry = _registry;
            for (int i = 0; i < servers; i++)
            {
                string name = ((char)('A' + i)).ToString();
                Assert.That(_registry.TryAdd(ServerKind.Sonolus, name, "https://" + name + ".example", out string error), Is.Not.Null, error);
            }

            _list = new ServerListPage(_screen);
            foreach (object _ in _list.Build()) { }
            _screen.SetPresented(true, false);
            Canvas.ForceUpdateCanvases();
        }

        private RectTransform CardOf(string name) => _list.Root.GetComponentsInChildren<RectTransform>(true)
            .Single(rect => rect.name == "Server-" + _registry.Servers.Single(server => server.Name == name).Id);

        private ServerCardDrag SurfaceOf(string name) => CardOf(name).GetComponentInChildren<ServerCardDrag>();

        private ScrollRect Scroll => _list.Root.GetComponentInChildren<ScrollRect>(true);

        /// <summary>The middle of a card as it is drawn, on the screen.</summary>
        private Vector2 MiddleOf(string name)
        {
            var surface = (RectTransform)SurfaceOf(name).transform;
            return RectTransformUtility.WorldToScreenPoint(Camera, surface.TransformPoint(surface.rect.center));
        }

        private PointerEventData Press(string name)
        {
            GameObject surface = SurfaceOf(name).gameObject;
            Vector2 at = MiddleOf(name);
            var pointer = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left, pointerId = 1, position = at, pressPosition = at, eligibleForClick = true
            };
            ExecuteEvents.Execute(surface, pointer, ExecuteEvents.pointerDownHandler);
            pointer.pointerPress = surface;
            pointer.pointerDrag = ExecuteEvents.GetEventHandler<IDragHandler>(surface);
            ExecuteEvents.Execute(pointer.pointerDrag, pointer, ExecuteEvents.initializePotentialDrag);
            return pointer;
        }

        private static void Move(PointerEventData pointer, Vector2 to)
        {
            pointer.delta = to - pointer.position;
            pointer.position = to;
            if (!pointer.dragging)
            {
                ExecuteEvents.Execute(pointer.pointerDrag, pointer, ExecuteEvents.beginDragHandler);
                pointer.dragging = true;
            }

            if (pointer.pointerPress != pointer.pointerDrag)
            {
                ExecuteEvents.Execute(pointer.pointerPress, pointer, ExecuteEvents.pointerUpHandler);
                pointer.eligibleForClick = false;
                pointer.pointerPress = null;
            }

            ExecuteEvents.Execute(pointer.pointerDrag, pointer, ExecuteEvents.dragHandler);
        }

        private static void Release(PointerEventData pointer)
        {
            ExecuteEvents.Execute(pointer.pointerPress, pointer, ExecuteEvents.pointerUpHandler);
            if (pointer.dragging) ExecuteEvents.Execute(pointer.pointerDrag, pointer, ExecuteEvents.endDragHandler);
            pointer.dragging = false;
        }

        private static IEnumerator Hold()
        {
            yield return new WaitForSecondsRealtime(ServerCardDrag.HOLD_SECONDS + 0.15f);
        }

        private static IEnumerator Settle()
        {
            yield return new WaitForSecondsRealtime(LibraryTheme.Motion.STANDARD + 0.15f);
        }

        [UnityTest]
        public IEnumerator AHeldCardFollowsTheFingerAndDroppingItSavesTheOrder()
        {
            Open(4);
            Transform first = CardOf("A");
            Vector2[] places = new[] { "A", "B", "C", "D" }.Select(MiddleOf).ToArray();

            PointerEventData pointer = Press("A");
            yield return Hold();
            Assert.That(pointer.eligibleForClick, Is.False, "letting go of a held card opens nothing");
            Assert.That(Scroll.enabled, Is.False, "the list stays put under a lifted card");

            Move(pointer, places[2]);
            yield return Settle();
            Assert.That(Vector2.Distance(MiddleOf("A"), places[2]), Is.LessThan(4f), "under the finger");
            Assert.That(Vector2.Distance(MiddleOf("B"), places[0]), Is.LessThan(4f), "the others make room");
            Assert.That(Vector2.Distance(MiddleOf("C"), places[1]), Is.LessThan(4f));
            Assert.That(Order, Is.EqualTo("ABCD"), "nothing is saved until it is let go");

            Release(pointer);
            Assert.That(Order, Is.EqualTo("BCAD"));
            Assert.That(SavedOrder, Is.EqualTo("BCAD"));
            Assert.That(Scroll.enabled, Is.True);
            yield return Settle();
            Assert.That(CardOf("A"), Is.SameAs(first), "the cards move; they are not built again");
            Assert.That(CardOf("A").GetComponentsInChildren<ServerCardDrag>().Length, Is.EqualTo(1));
            Assert.That(Vector2.Distance(MiddleOf("A"), places[2]), Is.LessThan(1f));
            Assert.That(Vector2.Distance(MiddleOf("D"), places[3]), Is.LessThan(1f));
        }

        [UnityTest]
        public IEnumerator ACardLetGoWhereItWasComesDownAndSavesNothing()
        {
            Open(3);
            int changes = 0;
            _registry.Changed += () => changes++;
            Vector2 place = MiddleOf("B");
            PointerEventData pointer = Press("B");
            yield return Hold();
            // The finger never moved, so there is no drag whose end could put the card down.
            Release(pointer);
            yield return Settle();
            Assert.That(CardOf("B").GetChild(0).localScale.x, Is.EqualTo(1f).Within(0.001f));
            Assert.That(Vector2.Distance(MiddleOf("B"), place), Is.LessThan(1f));
            Assert.That(changes, Is.Zero);
            Assert.That(Scroll.enabled, Is.True);
        }

        [UnityTest]
        public IEnumerator BackAndLeavingThePagePutALiftedCardBack()
        {
            Open(4);
            Vector2[] places = new[] { "A", "B", "C", "D" }.Select(MiddleOf).ToArray();
            foreach (bool byBack in new[] { true, false })
            {
                PointerEventData pointer = Press("A");
                yield return Hold();
                Move(pointer, places[1]);
                yield return null;
                yield return null;
                if (byBack) Assert.That(_list.TryHandleBack(), Is.True);
                else _list.OnHidden();

                // The finger is still down and lifts later.
                Move(pointer, places[2]);
                yield return Settle();
                Release(pointer);
                Assert.That(Order, Is.EqualTo("ABCD"));
                Assert.That(Vector2.Distance(MiddleOf("A"), places[0]), Is.LessThan(1f));
                Assert.That(Vector2.Distance(MiddleOf("B"), places[1]), Is.LessThan(1f));
                Assert.That(Scroll.enabled, Is.True);
            }

            Assert.That(_list.TryHandleBack(), Is.False, "nothing is up any more");
        }

        [UnityTest]
        public IEnumerator AFingerThatMovesBeforeTheHoldScrollsTheList()
        {
            Open(12);
            float before = Scroll.content.anchoredPosition.y;
            PointerEventData pointer = Press("E");
            GameObject surface = pointer.pointerPress;
            Move(pointer, pointer.position + new Vector2(0f, 40f));
            Assert.That(pointer.pointerDrag, Is.SameAs(Scroll.gameObject), "the drag is the list's");
            Assert.That(pointer.eligibleForClick, Is.False, "so letting go on the card is no tap");
            Move(pointer, pointer.position + new Vector2(0f, 80f));
            yield return Hold();
            Assert.That(Scroll.enabled, Is.True, "no card was lifted");
            Assert.That(Scroll.content.anchoredPosition.y, Is.GreaterThan(before + 10f));
            Release(pointer);
            Assert.That(surface, Is.Not.Null);
            Assert.That(Order, Is.EqualTo("ABCDEFGHIJKL"));
        }

        [UnityTest]
        public IEnumerator ACardCarriedToTheBottomEdgeScrollsTheListToItsEnd()
        {
            Open(12);
            PointerEventData pointer = Press("A");
            yield return Hold();
            RectTransform view = Scroll.viewport;
            Vector2 bottom = RectTransformUtility.WorldToScreenPoint(Camera,
                view.TransformPoint(new Vector3(view.rect.xMax - 40f, view.rect.yMin + 4f)));
            Move(pointer, bottom);
            float end = Scroll.content.rect.height - view.rect.height;
            Assert.That(end, Is.GreaterThan(0f), "twelve servers do not fit a screen");
            for (float waited = 0f; waited < 5f && Scroll.content.anchoredPosition.y < end - 1f; waited += Time.unscaledDeltaTime) yield return null;
            Assert.That(Scroll.content.anchoredPosition.y, Is.EqualTo(end).Within(1f));
            Release(pointer);
            Assert.That(SavedOrder, Is.EqualTo("BCDEFGHIJKLA"));
        }

        [UnityTest]
        public IEnumerator AServerMovesToTheFrontFromItsCardAndTheFirstHasNoNeedTo()
        {
            Open(3);
            Transform third = CardOf("C");
            Vector2 front = MiddleOf("A");
            Transform actions = _screen.ModalLayer.Cast<Transform>().Last(child => child.name == "ServerActions");
            Button ToFront() => actions.GetComponentsInChildren<Button>(true).Single(button => button.name == "ToFront");
            void OpenActions(string name) => CardOf(name).GetComponentsInChildren<Button>(true).Single(button => button.name == "More").onClick.Invoke();

            OpenActions("A");
            yield return null;
            Assert.That(ToFront().gameObject.activeSelf, Is.False);
            _list.TryHandleBack();

            OpenActions("C");
            yield return null;
            Assert.That(ToFront().gameObject.activeSelf, Is.True);
            ToFront().onClick.Invoke();
            Assert.That(SavedOrder, Is.EqualTo("CAB"));
            yield return Settle();
            Assert.That(CardOf("C"), Is.SameAs(third));
            Assert.That(Vector2.Distance(MiddleOf("C"), front), Is.LessThan(1f));
        }
    }
}
