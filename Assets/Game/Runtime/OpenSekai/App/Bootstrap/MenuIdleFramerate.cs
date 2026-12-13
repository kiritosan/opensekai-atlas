using System;
using CP;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace OpenSekai.App.Bootstrap
{
    /// <summary>
    /// Lowers <see cref="Application.targetFrameRate"/> to <see cref="IDLE_FRAME_RATE"/> while the
    /// player is idle in menu scenes, and restores <see cref="FramerateUtility.ActiveTargetFrameRate"/>
    /// on the very next touch, pointer, scroll, or key event (or as soon as a live starts).
    /// Keeps the Android display mode untouched so switching never causes a panel mode flicker.
    /// </summary>
    public sealed class MenuIdleFramerate : MonoBehaviour
    {
        public const int IDLE_FRAME_RATE = 60;
        public const float IDLE_DELAY_SECONDS = 3f;

        private Func<bool> _isSuspended;
        private float _idleSeconds;
        private int _lastActiveTarget;
        private bool _isThrottled;

        public bool IsThrottled => _isThrottled;

        public static MenuIdleFramerate Attach(GameObject host, Func<bool> isSuspended)
        {
            MenuIdleFramerate component = host.GetComponent<MenuIdleFramerate>()
                ?? host.AddComponent<MenuIdleFramerate>();
            component._isSuspended = isSuspended;
            component._idleSeconds = 0f;
            component._lastActiveTarget = FramerateUtility.ActiveTargetFrameRate;
            component._isThrottled = false;
            return component;
        }

        public int Evaluate(float unscaledDeltaTime, bool hasUserActivity, bool isSuspended, int activeTargetFps)
        {
            if (activeTargetFps <= IDLE_FRAME_RATE)
            {
                _lastActiveTarget = activeTargetFps;
                _idleSeconds = 0f;
                _isThrottled = false;
                return activeTargetFps;
            }

            if (activeTargetFps != _lastActiveTarget || hasUserActivity || isSuspended)
            {
                _lastActiveTarget = activeTargetFps;
                _idleSeconds = 0f;
                _isThrottled = false;
                return activeTargetFps;
            }

            if (unscaledDeltaTime > 0f)
            {
                _idleSeconds += unscaledDeltaTime;
            }

            if (_idleSeconds >= IDLE_DELAY_SECONDS)
            {
                _isThrottled = true;
                return IDLE_FRAME_RATE;
            }

            return activeTargetFps;
        }

        private void Update()
        {
            bool suspended = _isSuspended != null && _isSuspended();
            bool hasActivity = HasUserActivity();
            float delta = Time.unscaledDeltaTime;
            // A frame delayed by loading or a scene transition is not evidence of idle interaction.
            int desired = Evaluate(delta, hasActivity || delta > 0.25f, suspended, FramerateUtility.ActiveTargetFrameRate);
            FramerateUtility.SetTransientTargetFrameRate(desired);
        }

        private void OnDisable()
        {
            RestoreActiveTarget();
        }

        private void OnDestroy()
        {
            RestoreActiveTarget();
        }

        private void RestoreActiveTarget()
        {
            if (!_isThrottled)
            {
                return;
            }

            _isThrottled = false;
            _idleSeconds = 0f;
            FramerateUtility.SetTransientTargetFrameRate(FramerateUtility.ActiveTargetFrameRate);
        }

        internal static bool HasUserActivity()
        {
            Touchscreen touchscreen = Touchscreen.current;
            if (touchscreen != null)
            {
                var touches = touchscreen.touches;
                for (int i = 0; i < touches.Count; i++)
                {
                    TouchControl touch = touches[i];
                    if (touch.press.isPressed || touch.press.wasPressedThisFrame || touch.press.wasReleasedThisFrame)
                    {
                        return true;
                    }
                }
            }

            Pointer pointer = Pointer.current;
            if (pointer != null)
            {
                if (pointer.press.isPressed
                    || pointer.press.wasPressedThisFrame
                    || pointer.press.wasReleasedThisFrame
                    || pointer.delta.ReadValue().sqrMagnitude > 0.01f)
                {
                    return true;
                }
            }

            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.scroll.ReadValue().sqrMagnitude > 0.01f)
            {
                return true;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.anyKey.isPressed)
            {
                return true;
            }

            return false;
        }
    }
}
