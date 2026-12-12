using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Sits on a server card's surface and decides what a finger on it does: held still it lifts the card
    /// (<see cref="ServerCardGrid.Lift"/>), moved before that it scrolls the list, and a tap is left to the button.
    /// </summary>
    internal sealed class ServerCardDrag : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IInitializePotentialDragHandler,
        IBeginDragHandler, IDragHandler
    {
        /// <summary>Shorter than the hold that opens something: the card lifting says at once what it did.</summary>
        internal const float HOLD_SECONDS = 0.4f;

        private ServerCardGrid _grid;
        private ScrollRect _list;
        private PointerEventData _pointer;

        internal static void Attach(ServerCard card, ServerCardGrid grid, ScrollRect list)
        {
            // On the button's own object, which takes the pointer.
            ServerCardDrag drag = card.Surface.AddComponent<ServerCardDrag>();
            drag._grid = grid;
            drag._list = list;
            LibraryLongPress.Attach(card.Surface, HOLD_SECONDS).LongPressed += () => grid.Lift(card, drag._pointer);
        }

        public void OnPointerDown(PointerEventData data)
        {
            if (data.button == PointerEventData.InputButton.Left && !_grid.IsLifting) _pointer = data;
        }

        public void OnPointerUp(PointerEventData data) => _grid.Release(data, WasCanceled(data));

        public void OnInitializePotentialDrag(PointerEventData data) => _list.OnInitializePotentialDrag(data);

        public void OnBeginDrag(PointerEventData data)
        {
            if (_grid.IsLifting) return;
            // The list's from here on. Given to it, the drag also ends the press, so letting go on the card is no tap.
            data.pointerDrag = _list.gameObject;
            _list.OnBeginDrag(data);
        }

        /// <summary>The grid follows the finger by itself; this is here because only a drag handler is asked about a drag.</summary>
        public void OnDrag(PointerEventData data) { }

        /// <summary>
        /// The system took the touch away (an incoming call, the app going to the background) rather than the finger
        /// leaving the screen. The input module reports both as a release.
        /// </summary>
        private static bool WasCanceled(PointerEventData data)
        {
            if (!(data is ExtendedPointerEventData touch) || touch.pointerType != UIPointerType.Touch) return false;
            if (!Application.isFocused) return true;
            if (!(touch.device is Touchscreen screen)) return false;
            foreach (TouchControl control in screen.touches)
            {
                if (control.touchId.ReadValue() == touch.touchId)
                {
                    return control.phase.ReadValue() == UnityEngine.InputSystem.TouchPhase.Canceled;
                }
            }

            return false;
        }
    }
}
