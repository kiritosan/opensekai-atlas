using UnityEngine;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Sekai
{
	/// <summary>
	/// 游玩期间关闭自动旋转: while a live plays, holds the screen on the landscape side it is on, so tilting the
	/// phone does not flip the lane mid-song. Outside a live the screen follows the player settings' auto-rotation
	/// between the two landscape sides.
	///
	/// The lock goes through <see cref="Screen.orientation"/> on every platform. On Android, Unity runs its own
	/// sensor listener under auto-rotation and keeps requesting LANDSCAPE or REVERSE_LANDSCAPE itself, so a value
	/// written to the activity behind its back (such as SCREEN_ORIENTATION_LOCKED) is overwritten on its next request.
	/// </summary>
	public static class LiveOrientationLock
	{
		private const string LOG_PREFIX = "[OrientationLock] ";
#if UNITY_ANDROID && !UNITY_EDITOR
		private const int ANDROID_LANDSCAPE = 0;
		private const int ANDROID_REVERSE_LANDSCAPE = 8;
#elif UNITY_IOS && !UNITY_EDITOR
		[DllImport("__Internal")]
		private static extern int _OpenSekai_CurrentLandscapeSide();
#endif

		private static bool _locked;

		public static void Lock(bool enabled)
		{
			if (!enabled)
			{
				Release();
				return;
			}
			if (_locked) return;

#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
			ScreenOrientation side = CurrentLandscapeSide();
			if (side == ScreenOrientation.AutoRotation)
			{
				Debug.Log(LOG_PREFIX + "skipped: landscape side unknown");
				return;
			}

			Screen.orientation = side;
			_locked = true;
			Debug.Log(LOG_PREFIX + "locked " + side);
#endif
		}

		public static void Release()
		{
			if (!_locked)
			{
				return;
			}

			_locked = false;
			// Not the value read before locking: on a phone the getter reports the side the screen is on, so writing
			// it back would pin that side. The app always runs auto-rotation across the two landscape sides.
			Screen.orientation = ScreenOrientation.AutoRotation;
			Debug.Log(LOG_PREFIX + "released");
		}

#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
		private static ScreenOrientation CurrentLandscapeSide()
		{
#if UNITY_ANDROID
			// Under auto-rotation Unity requests the side it has chosen, so the request names it exactly.
			var activity = UnityEngine.Android.AndroidApplication.currentActivity;
			int requested = activity?.Call<int>("getRequestedOrientation") ?? -1;
			if (requested == ANDROID_LANDSCAPE) return ScreenOrientation.LandscapeLeft;
			if (requested == ANDROID_REVERSE_LANDSCAPE) return ScreenOrientation.LandscapeRight;
#else
			switch (_OpenSekai_CurrentLandscapeSide())
			{
				case 1: return ScreenOrientation.LandscapeLeft;
				case 2: return ScreenOrientation.LandscapeRight;
			}
#endif
			ScreenOrientation current = Screen.orientation;
			return current == ScreenOrientation.LandscapeLeft || current == ScreenOrientation.LandscapeRight
				? current
				: ScreenOrientation.AutoRotation;
		}
#endif
	}
}
