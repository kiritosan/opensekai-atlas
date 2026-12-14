using UnityEngine;
using SekaiSceneManager = Sekai.SceneManager;

namespace OpenSekai.App.Bootstrap
{
    /// <summary>
    /// How a new interface language takes effect: every page took its text as it was built, so the app starts
    /// again. On Android the app closes and opens itself (<c>com.opensekai.AppRestart</c>), the same as a launch
    /// from the icon, so nothing half-done carries over. The editor cannot restart itself and loads the library
    /// scene again instead, opening the home page without the startup animation. iOS cannot reopen an app, so
    /// there the choice waits for the next launch.
    /// </summary>
    internal static class LibraryRestart
    {
        private static bool _pending;

        /// <summary>False on iOS, where the player has to close the app and open it again.</summary>
        internal static bool CanRestart => Application.platform != RuntimePlatform.IPhonePlayer;

        /// <summary>Restarts the app; on Android it does not return. Save everything that has to last first.</summary>
        internal static void Request()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Debug.Log("[Library] Restarting the app for a new interface language.");
            PlayerPrefs.Save();
            using (var restart = new AndroidJavaClass("com.opensekai.AppRestart")) restart.CallStatic("restart");
#else
            _pending = true;
            SekaiSceneManager.Instance.RequestScene(SekaiSceneManager.Scene.Library);
#endif
        }

        /// <summary>True once after <see cref="Request"/> in the editor; the library's entry point asks as it starts.</summary>
        internal static bool Take()
        {
            bool pending = _pending;
            _pending = false;
            return pending;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForPlayMode() => _pending = false;
    }
}
