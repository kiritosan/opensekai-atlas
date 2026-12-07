using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using UnityEngine.InputSystem.Utilities;
using EnhancedTouch = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace Sekai.Core.Live
{
    internal sealed class InputSystemTouchSource : ILiveTouchSource
    {
        internal Camera Camera { get; set; }

        public int Count => NativeInput.ActiveTouches.Count;

        public LiveTouchSample this[int index]
        {
            get
            {
                EnhancedTouch touch = NativeInput.ActiveTouches[index];
                // EnhancedTouch may surface Began on a newer record when several events arrive together.
                bool began = touch.began;
                Vector2 position = began ? touch.startScreenPosition : touch.screenPosition;
                double time = began ? touch.startTime : touch.time;
                // The stage may be moved on screen (LiveStageFrame): judge where the touch falls on its base place.
                Vector2 basePosition = Sekai.Live.LiveStageFrame.Current.ScreenToBase(position, Screen.width, Screen.height);
                var screenPoint = new Vector3(basePosition.x, basePosition.y, 0f);
                Vector3 worldPosition = Camera != null ? Camera.ScreenToWorldPoint(screenPoint) : screenPoint;
                return new LiveTouchSample(touch.touchId, position, worldPosition,
                    time, touch.phase, touch.delta, touch.finger != null ? touch.finger.index : touch.touchId, touch.startScreenPosition);
            }
        }
    }
}

// Preserve NativeInput API while confining device-specific types to this file.
namespace Sekai
{
	public static partial class NativeInput
	{
		public static ReadOnlyArray<UnityEngine.InputSystem.EnhancedTouch.Touch> ActiveTouches
		{
			get
			{
				EnsureEnhancedTouchEnabled();
				return UnityEngine.InputSystem.EnhancedTouch.Touch.activeTouches;
			}
		}

		public static ReadOnlyArray<Finger> Fingers
		{
			get
			{
				EnsureEnhancedTouchEnabled();
				return UnityEngine.InputSystem.EnhancedTouch.Touch.fingers;
			}
		}

		public static void Enable()
		{
			EnsureEnhancedTouchEnabled();
			foreach (InputDevice device in UnityEngine.InputSystem.InputSystem.devices)
			{
				UnityEngine.InputSystem.InputSystem.ResetDevice(device, false);
			}
		}

		public static void Disable()
		{
			if (EnhancedTouchSupport.enabled)
			{
				EnhancedTouchSupport.Disable();
			}
		}

		private static void EnsureEnhancedTouchEnabled()
		{
			if (!EnhancedTouchSupport.enabled)
			{
				EnhancedTouchSupport.Enable();
			}
		}
	}
}
