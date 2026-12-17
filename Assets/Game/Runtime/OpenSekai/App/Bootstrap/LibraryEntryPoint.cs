using CP;
using Sekai;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Scripting;
using SekaiSceneManager = Sekai.SceneManager;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Settings;
using CriWare;
using OpenSekai.App.Playback;
using OpenSekai.App.UI;
using Sekai.Core.Live;
using Sekai.UI;

namespace OpenSekai.App.Bootstrap
{
    /// <summary>
    /// Starts the player library without the chart editor's boot or return state.
    /// The existing screen and infrastructure services are reused during migration.
    /// </summary>
    public sealed class LibraryEntryPoint : SceneEntryPoint
    {
        private SekaiSceneManager _sceneManager;

        protected override void Awake()
        {
            base.Awake();
            _sceneManager = SekaiSceneManager.Instance;
            EnsureEventSystem();
            TextMeshProUtility.SetupBuiltinFontAsset();
            GarbageCollector.GCMode = GarbageCollector.Mode.Enabled;
            // A Next SEKAI hand-over still waiting here was never taken by its scene: nothing will take it now.
            OpenSekai.NextSekai.Live.NextSekaiBoot.Clear();

            SoundUtility.SetupGlobalSeSettings(GlobalSeSettings.Normal);

            // The home page shows the profile on its first frame, and its first read of each file is slow,
            // so the profile gets ready on worker threads while the bundles and the splash get ready.
            OpenSekai.App.Library.PlayerProfileStore.Local.Preload();

            LiveSettingData settings = LiveSettingsStore.Shared.Load();
            // Before anything is built: pages read their text, and the theme's colors and shapes, while they build.
            LocalizationStartup.Apply(settings.LanguageId);
            UiThemeCatalog.ApplySaved(settings.UiThemeId);
            FramerateUtility.ApplyFrameRateLimit(settings.FrameRateLimit);
        }

        protected override async void Start()
        {
            if (!await PackagedBundleStartup.WaitForReadyAsync(this)) return;
            ApplicationLocalSettings settings = ApplicationLocalSettings.LoadFromStorage();
            SoundManager.Instance.SetupVolume(
                1f, settings.SystemVolume.Bgm, settings.LiveVolume.Se, settings.SystemVolume.Voice);

            // A delivered sound pack lives in StreamingAssets/sound; it replaces the cue sheets.
            SoundManager.Instance.LoadExternalSoundPack();

            // No menu sound bundle: the library page has no UI sounds, and loading it pulled a 6.2 MB
            // third-party cue sheet that nothing ever played.

            ScreenManager screens = ScreenManager.Instance;
            screens.CreateEmptyBaseCamera();
            bool returningFromTransition = _sceneManager.PrevScene == SekaiSceneManager.Scene.TransitionBlank;
            // A restart for a new language comes through the transition too, but opens the home page as a launch does.
            bool restarted = LibraryRestart.Take();
            if (returningFromTransition)
            {
                screens.SetScreenCoverDirect(Color.black);
            }
            screens.FadeIn(0f, returningFromTransition ? 0.3f : 0f, null);
            screens.AddScreen(MenuScreenType.Header);
            screens.AddScreen(MenuScreenType.TouchEffect);
            LiveTransitioner.SafeForceFinish(null);

            // Lightweight library page: no ScreenLayerData registration and no editor page.
            // The composition root for this scene: everything the page needs is assembled here and
            // handed over, so no App-layer type has to reach for a singleton.
            AppContext context = AppContext.CreateDefault();
            // Lives as long as this scene; starting a live holds it down before the scene goes.
            PlayService playback = context.Playback;
            MenuMusic.Attach(gameObject, () => playback.IsStarting, ResourceCatalog.MenuMusic.Load());
            MenuIdleFramerate.Attach(gameObject, () => playback.IsStarting);
            bool coldStart = restarted || !returningFromTransition;
            HomeScreen.Create(context, coldStart, !restarted && settings.PlayStartupAnimation);
            Debug.Log("[Library] Player library started (" + (coldStart ? "home page" : "library after a live") + ").");
        }

        private static void EnsureEventSystem()
        {
            EventSystem existing = EventSystem.current != null ? EventSystem.current : FindFirstObjectByType<EventSystem>();
            if (existing != null)
            {
                NativeInput.ConfigureEventSystem(existing);
                return;
            }

            GameObject prefab = ResourceCatalog.EventSystem.Load();
            GameObject input = prefab != null
                ? Instantiate(prefab)
                : new GameObject("EventSystem", typeof(EventSystem));
            input.name = "EventSystem";
            NativeInput.ConfigureEventSystem(input.GetComponent<EventSystem>());
            DontDestroyOnLoad(input);
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                SoundManager.Instance.Pause();
            }
            else
            {
                SoundManager.Instance.Resume();
            }
        }

        private void OnDestroy()
        {
            if (_sceneManager != null)
            {
                _sceneManager.OnExitScene -= ExitScene;
            }
        }
    }
}
