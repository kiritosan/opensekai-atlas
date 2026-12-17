using System.Collections.Generic;
using NUnit.Framework;
using OpenSekai.App.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OpenSekai.Tests.EditMode
{
    /// <summary>
    /// The fast-scroll thumb on a list 400 high, centred on the origin, with 100-high rows: it shows only for a long
    /// list that the player moves, and the list follows the thumb from top to bottom.
    /// </summary>
    public sealed class ListFastScrollerTests
    {
        private const float THUMB_X = 400f - 12f;
        private const float TOP = 200f;
        private const float THUMB_HALF = 48f;

        private GameObject _root;
        private VirtualListView _list;
        private ListFastScroller _scroller;
        private readonly List<bool> _held = new List<bool>();

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Scroll", typeof(RectTransform), typeof(ScrollRect));
            ((RectTransform)_root.transform).sizeDelta = new Vector2(800f, 400f);
            RectTransform viewport = CreateChild("Viewport", _root.transform);
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = Vector2.zero;
            viewport.offsetMax = Vector2.zero;
            RectTransform content = CreateChild("Content", viewport);

            ScrollRect scroll = _root.GetComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            _list = VirtualListView.Attach(
                scroll, width => VirtualListLayout.Rows(width, 100f, 0f), parent => CreateChild("Cell", parent), (cell, index) => { });
            _scroller = ListFastScroller.Attach(scroll, _list, 0f, 12f);
            _held.Clear();
            _scroller.ThumbHeldChanged += _held.Add;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
        }

        [Test]
        public void AShortListHasNoThumb()
        {
            _list.SetItemCount(12);

            _scroller.OnBeginDrag(Pointer(0f, 0f));

            Assert.That(_scroller.IsShown, Is.False, "three screens of rows scroll by hand");
        }

        [Test]
        public void DraggingTheThumbMovesTheListFromTopToBottom()
        {
            _list.SetItemCount(1000);
            Assert.That(_scroller.IsShown, Is.False, "it waits for the player to move the list");
            _scroller.OnBeginDrag(Pointer(0f, 0f));
            Assert.That(_scroller.IsShown, Is.True);

            GameObject thumb = _root.transform.Find("FastScroll/Thumb").gameObject;
            ExecuteEvents.Execute(thumb, Pointer(THUMB_X, TOP - THUMB_HALF), ExecuteEvents.pointerDownHandler);
            Assert.That(_scroller.IsThumbHeld, Is.True);

            // Halfway down the thumb's travel: (400 - 96) / 2 below where it started.
            ExecuteEvents.Execute(thumb, Pointer(THUMB_X, TOP - THUMB_HALF - 152f), ExecuteEvents.dragHandler);
            Assert.That(_list.Offset, Is.EqualTo(_list.MaxOffset * 0.5f).Within(1f));

            ExecuteEvents.Execute(thumb, Pointer(THUMB_X, -TOP - 300f), ExecuteEvents.dragHandler);
            Assert.That(_list.Offset, Is.EqualTo(_list.MaxOffset), "past the end of the track stops at the last row");
            Assert.That(_list.EndActiveIndex, Is.EqualTo(1000));

            ExecuteEvents.Execute(thumb, Pointer(THUMB_X, TOP + 300f), ExecuteEvents.dragHandler);
            Assert.That(_list.Offset, Is.Zero);

            ExecuteEvents.Execute(thumb, Pointer(THUMB_X, TOP), ExecuteEvents.pointerUpHandler);
            Assert.That(_scroller.IsThumbHeld, Is.False);
            Assert.That(_held, Is.EqualTo(new[] { true, false }), "the list hears when the thumb is taken and let go");
        }

        [Test]
        public void TheHiddenThumbIgnoresAPress()
        {
            _list.SetItemCount(1000);
            GameObject thumb = _root.transform.Find("FastScroll/Thumb").gameObject;

            ExecuteEvents.Execute(thumb, Pointer(THUMB_X, TOP - THUMB_HALF), ExecuteEvents.pointerDownHandler);

            Assert.That(_scroller.IsThumbHeld, Is.False);
            Assert.That(_held, Is.Empty);
        }

        private static PointerEventData Pointer(float x, float y) => new PointerEventData(null) { position = new Vector2(x, y) };

        private static RectTransform CreateChild(string name, Transform parent)
        {
            var child = new GameObject(name, typeof(RectTransform));
            child.transform.SetParent(parent, false);
            return (RectTransform)child.transform;
        }
    }
}
