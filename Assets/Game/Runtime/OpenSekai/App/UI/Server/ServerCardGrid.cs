using System;
using System.Collections.Generic;
using System.Linq;
using LitMotion;
using OpenSekai.App.Server;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Lays the server list's cards out in columns and lets the player put them in another order: a card held for
    /// <see cref="ServerCardDrag.HOLD_SECONDS"/> is lifted and follows the finger, the others make room as it passes,
    /// and letting go raises <see cref="Dropped"/> with the new order. Sits on the list's <see cref="ScrollRect"/>,
    /// which is off while a card is up: near the list's top or bottom edge the grid scrolls it instead.
    /// </summary>
    internal sealed class ServerCardGrid : MonoBehaviour
    {
        internal const int COLUMNS = 3;
        internal const float CARD_HEIGHT = 312f;
        internal const float GAP = 28f;
        internal const float PAD = 24f;

        /// <summary>How near the list's top or bottom edge the finger has to carry a card to scroll the list.</summary>
        private const float EDGE = 120f;

        /// <summary>Units a second the list scrolls with the finger right at the edge.</summary>
        private const float EDGE_SPEED = 1500f;

        private readonly List<ServerCard> _cards = new List<ServerCard>();
        private readonly List<ServerCard> _before = new List<ServerCard>();
        private ScrollRect _scroll;
        private MotionHandle _enter;
        private ServerCard _lifted;
        private PointerEventData _pointer;
        private Camera _camera;
        private Vector2 _grab;
        private bool _ready;

        /// <summary>A lifted card was let go in another place. The cards already stand in the order given.</summary>
        internal event Action<IReadOnlyList<ServerEntry>> Dropped;

        internal static ServerCardGrid Attach(ScrollRect scroll)
        {
            ServerCardGrid grid = scroll.gameObject.AddComponent<ServerCardGrid>();
            grid._scroll = scroll;
            return grid;
        }

        /// <summary>A card is off the grid, under the finger.</summary>
        internal bool IsLifting => _lifted != null;

        private void RaiseDropped(IReadOnlyList<ServerEntry> order) => Dropped?.Invoke(order);

        // ---------------------------------------------------------------- cards

        /// <summary>Takes every card away; cards cannot be moved until <see cref="Finish"/>.</summary>
        internal void Clear()
        {
            Cancel();
            _enter.TryCancel();
            _ready = false;
            foreach (ServerCard card in _cards) card.Dispose();
            _cards.Clear();
        }

        internal void Add(ServerEntry entry, Action<ServerEntry> open, Action<ServerEntry> more)
        {
            // A second finger must not open a server from under the card the first one is carrying.
            var card = new ServerCard(_scroll.content, entry, shown => { if (!IsLifting) open(shown); }, shown => { if (!IsLifting) more(shown); });
            ServerCardDrag.Attach(card, this, _scroll);
            card.Place(_cards.Count);
            _cards.Add(card);
        }

        /// <summary>All the cards are there: sizes the list to them.</summary>
        internal void Finish()
        {
            _ready = true;
            int rows = (_cards.Count + COLUMNS - 1) / COLUMNS;
            _scroll.content.sizeDelta = new Vector2(0f, PAD * 2f + rows * CARD_HEIGHT + Mathf.Max(0, rows - 1) * GAP);
        }

        /// <summary>
        /// Moves the cards to the order of <paramref name="order"/>. False, with nothing moved, when they do not show
        /// those servers as they are now and have to be built again.
        /// </summary>
        internal bool TryArrange(IReadOnlyList<ServerEntry> order)
        {
            if (!_ready || order.Count != _cards.Count) return false;
            var arranged = new List<ServerCard>(order.Count);
            foreach (ServerEntry entry in order)
            {
                ServerCard card = _cards.Find(candidate => candidate.Shows(entry));
                if (card == null) return false;
                arranged.Add(card);
            }

            Arrange(arranged);
            return true;
        }

        private void Arrange(List<ServerCard> order)
        {
            _enter.TryCancel();
            // The card that goes farthest passes over the ones that make room for it.
            ServerCard farthest = null;
            int distance = 0;
            for (int i = 0; i < order.Count; i++)
            {
                int moved = Mathf.Abs(_cards.IndexOf(order[i]) - i);
                if (moved <= distance) continue;
                distance = moved;
                farthest = order[i];
            }

            if (farthest != null) farthest.Root.SetAsLastSibling();
            _cards.Clear();
            _cards.AddRange(order);
            for (int i = 0; i < _cards.Count; i++) _cards[i].GlideTo(i);
        }

        /// <summary>The cards come up one after another, as the page rises.</summary>
        internal void PlayEnter()
        {
            _enter.TryCancel();
            var targets = new List<ServerCard>(_cards);
            targets.ForEach(card => card.Rest());
            _enter = LMotion.Create(0f, 1f, 0.6f)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() => targets.ForEach(card => card.SetEnter(1f)))
                .WithOnCancel(() => targets.ForEach(card => card.SetEnter(1f)))
                .Bind(time =>
                {
                    for (int i = 0; i < targets.Count; i++)
                    {
                        targets[i].SetEnter(HomeMotion.Span(time, 0.05f + i * 0.05f, 0.4f, Ease.OutCubic));
                    }
                });
        }

        // ---------------------------------------------------------------- lifting

        /// <summary>Takes <paramref name="card"/> off the grid, to follow <paramref name="pointer"/> until it is let go.</summary>
        internal void Lift(ServerCard card, PointerEventData pointer)
        {
            if (IsLifting || !_ready || _cards.Count < 2) return;
            _enter.TryCancel();
            _scroll.StopMovement();
            _scroll.enabled = false;
            _lifted = card;
            _pointer = pointer;
            _camera = LibraryUi.RootCanvasOf(this).worldCamera;
            _before.Clear();
            _before.AddRange(_cards);
            _grab = PointerOver(_scroll.content) - card.Position;
            card.Lift();
            UiSound.Play(UiCue.Select);
        }

        /// <summary>The finger of <paramref name="pointer"/> is off the screen; with <paramref name="canceled"/>, the system took it.</summary>
        internal void Release(PointerEventData pointer, bool canceled)
        {
            if (!IsLifting || pointer.pointerId != _pointer.pointerId) return;
            if (canceled)
            {
                Cancel();
                return;
            }

            // Where the finger is now, not where it was when the last frame drew.
            Follow(0f);
            bool moved = !_cards.SequenceEqual(_before);
            PutDown();
            if (moved) RaiseDropped(_cards.ConvertAll(card => card.Entry));
        }

        /// <summary>Puts a lifted card, and the ones that made room for it, back where they were.</summary>
        internal void Cancel()
        {
            if (!IsLifting) return;
            PutDown();
            Arrange(new List<ServerCard>(_before));
        }

        private void PutDown()
        {
            ServerCard card = _lifted;
            _lifted = null;
            _pointer = null;
            if (_scroll != null) _scroll.enabled = true;
            card.PutDown();
        }

        private void Update()
        {
            if (IsLifting) Follow(Time.unscaledDeltaTime);
        }

        private void Follow(float delta)
        {
            // Held still at the edge where it was picked up, a card does not run off with the list.
            if (_pointer.dragging) ScrollAtEdge(delta);
            Vector2 position = PointerOver(_scroll.content) - _grab;
            int from = _cards.IndexOf(_lifted);
            int to = SlotAt(position + new Vector2(0f, -CARD_HEIGHT * 0.5f));
            if (to != from)
            {
                _cards.RemoveAt(from);
                _cards.Insert(to, _lifted);
                for (int i = 0; i < _cards.Count; i++)
                {
                    if (_cards[i] != _lifted) _cards[i].GlideTo(i);
                }
            }

            _lifted.Carry(to, position);
        }

        private void ScrollAtEdge(float delta)
        {
            Rect view = _scroll.viewport.rect;
            float y = PointerOver(_scroll.viewport).y;
            float push = Mathf.Clamp01(1f - (y - view.yMin) / EDGE) - Mathf.Clamp01(1f - (view.yMax - y) / EDGE);
            RectTransform content = _scroll.content;
            float end = Mathf.Max(0f, content.rect.height - view.height);
            content.anchoredPosition = new Vector2(content.anchoredPosition.x,
                Mathf.Clamp(content.anchoredPosition.y + push * EDGE_SPEED * delta, 0f, end));
        }

        /// <summary>The place whose cell holds <paramref name="center"/>, the nearest one for a spot outside the grid.</summary>
        private int SlotAt(Vector2 center)
        {
            float width = _scroll.content.rect.width;
            int column = Mathf.Clamp(Mathf.FloorToInt((center.x / width + 0.5f) * COLUMNS), 0, COLUMNS - 1);
            int row = Mathf.Max(0, Mathf.FloorToInt((-center.y - PAD + GAP * 0.5f) / (CARD_HEIGHT + GAP)));
            return Mathf.Min(row * COLUMNS + column, _cards.Count - 1);
        }

        private Vector2 PointerOver(RectTransform rect)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, _pointer.position, _camera, out Vector2 local);
            return local;
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) Cancel();
        }

        /// <summary>Lets go of everything that moves, for when the cards are about to be destroyed.</summary>
        internal void StopMotions()
        {
            _lifted = null;
            _enter.TryCancel();
            foreach (ServerCard card in _cards) card.StopMotions();
        }

        private void OnDestroy() => StopMotions();
    }
}
