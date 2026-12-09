using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Audio;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.UI;
using Sekai;
using Sekai.Core;
using Sekai.Live;

namespace OpenSekai.App.Playback
{
    /// <summary>
    /// Writes the live boot through the retained legacy singletons. This is the compatibility facade
    /// named in P4-1: call sites that are not migrated yet keep reading the same statics, and the
    /// Game layer keeps seeing one boot source per start.
    /// </summary>
    internal sealed class LegacyPlayBootPublisher : IPlayBootPublisher
    {
        public LiveBootState Capture()
        {
            return new LiveBootState(UserDataManager.Instance.FreeLiveBootData, EntryPoint.PlayMode);
        }

        public void Publish(FreeLiveBootData boot)
        {
            UserDataManager.Instance.FreeLiveBootData = boot;
            EntryPoint.PlayMode = PlayMode.SoloLive;
        }

        public void Restore(LiveBootState state)
        {
            UserDataManager.Instance.FreeLiveBootData = state.Boot;
            EntryPoint.PlayMode = state.Mode;
        }
    }

    /// <summary>Screen, scene and transition state read from the retained screen stack.</summary>
    internal sealed class LegacyPlaySurface : IPlaySurface
    {
        public bool Exists
        {
            get { return ScreenManager.ExistsInstance && SceneManager.Instance != null; }
        }

        public SceneManager.Scene CurrentScene
        {
            get
            {
                SceneManager sceneManager = SceneManager.Instance;
                return sceneManager != null ? sceneManager.CurrentScene : SceneManager.Scene.None;
            }
        }

        public bool IsLibraryReady
        {
            get
            {
                var home = UI.HomeScreen.Current;
                if (home != null && (home.IsServerShown || home.IsClipsShown)) return true;
                ILibraryPage page = LibraryPageRegistry.Current;
                if (page != null)
                {
                    return page.IsReady;
                }

                return ScreenManager.ExistsInstance && ScreenManager.Instance.IsActiveScreen(MenuScreenType.MusicScoreMakerTop);
            }
        }

        public async UniTask<bool> PrepareLiveLoadingAsync(CancellationToken token)
        {
            if (!ScreenManager.ExistsInstance) return false;
            ScreenManager screens = ScreenManager.Instance;
            return screens != null && screens.TryGetScreenLayerData(MenuScreenType.LiveLoading, out var loading)
                && await loading.LoadScreenLayerPrefabAsync(token) != null;
        }

        public void BeginSession(string chartHash)
        {
            PlaySessionContext.Begin(chartHash);
        }

        public void ForceFinishTransition()
        {
            LiveTransitioner.SafeForceFinish(null);
        }

        public void EnterCore() => SceneManager.Instance.RequestScene(SceneManager.Scene.Core);

        // As the live loading screen does: the library's loading screen comes along over the scene swap and fades
        // into the song's info page, with nothing blank in between.
        public void EnterNextSekaiEngine(Action onAbandoned)
        {
            // Asked before anything waits on the curtain: Unity only logs an error for a scene missing from the build
            // and loads nothing. Thrown here, inside the start, it rolls back at once and the library takes its loading
            // screen down; found a frame later, under the curtain, the curtain would wait for its timeout.
            if (!SceneManager.IsInBuild(SceneManager.Scene.NextSekaiLive))
                throw new InvalidOperationException("The Next SEKAI live scene is not in the build.");

            bool deferred = false;
            LiveEntryCurtain.WhenCovered(() =>
            {
                if (!deferred)
                {
                    // No curtain: the request runs inside the start, which rolls back on a throw.
                    SceneManager.Instance.RequestScene(SceneManager.Scene.NextSekaiLive);
                    return;
                }
                try
                {
                    SceneManager.Instance.RequestScene(SceneManager.Scene.NextSekaiLive);
                }
                catch (Exception exception)
                {
                    // The start has returned by now: withdraw its hand-over and take the curtain down, rather than
                    // leave the player under it until its timeout.
                    UnityEngine.Debug.LogException(exception);
                    onAbandoned?.Invoke();
                    LiveEntryCurtain.Release();
                }
            }, onAbandoned);
            deferred = true;
        }

        public void PushLiveLoading()
        {
            ScreenManager screens = ScreenManager.Instance;
            if (screens == null)
            {
                throw new InvalidOperationException("The screen manager is not available.");
            }
            if (screens.IsUILayerWorking || screens.IsActiveScreen(MenuScreenType.LiveLoading))
            {
                throw new InvalidOperationException("The live loading screen could not be opened.");
            }
            screens.PushUIScreen(MenuScreenType.LiveLoading, false);
        }

        public void SubscribeSceneExit(Action handler)
        {
            SceneManager sceneManager = SceneManager.Instance;
            if (sceneManager == null)
            {
                throw new InvalidOperationException("The scene manager is not available.");
            }
            sceneManager.OnExitScene += handler;
        }

        public void UnsubscribeSceneExit(Action handler)
        {
            SceneManager sceneManager = SceneManager.Instance;
            if (sceneManager != null)
            {
                sceneManager.OnExitScene -= handler;
            }
        }
    }

    /// <summary>
    /// Registers package audio through the retained external-audio path, and sets the live's music
    /// gain from the song's loudness. A song the library has not measured yet is measured here from
    /// the clip already decoded for the live, and the result goes into the library cache.
    /// </summary>
    internal sealed class LegacyPackageAudioRegistrar : IPackageAudioRegistrar
    {
        private readonly SongPackageManager _packages;
        internal LegacyPackageAudioRegistrar(SongPackageManager packages) => _packages = packages;

        public async UniTask<bool> RegisterAsync(SongPackage package, CancellationToken cancellationToken)
        {
            SoundManager.Instance.IngameBgmGain = 1f;
            var audio = new PackageAudio(package);
            if (!await audio.RegisterAudioAsync(cancellationToken))
            {
                return false;
            }

            SongPackageItem item = _packages.FindCachedItem(package.RootDirectory);
            float? lufs = item?.LoudnessLufs;
            if (item == null || !item.LoudnessMeasured)
            {
                lufs = await LoudnessMeter.MeasureAsync(audio.GetAudioClip(), cancellationToken);
                if (item != null && _packages.SetLoudness(item, lufs))
                {
                    _packages.SaveLoudness();
                }
            }

            SoundManager.Instance.IngameBgmGain = LoudnessNormalization.GainFor(lufs);
            return true;
        }

        public UniTask<double> PreparePracticeAsync(CancellationToken cancellationToken) =>
            SoundManager.Instance.PreparePracticeAudioAsync(cancellationToken);

        public void Release() => SoundManager.Instance.ReleasePackageAudio();
    }

    /// <summary>Deck selection still lives on the retained player-data singleton.</summary>
    internal sealed class LegacyLiveDeckSelection : ILiveDeckSelection
    {
        public int SelectedDeckId
        {
            get { return UserDataManager.Instance.SelectedDeckId; }
        }
    }
}
