using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Sekai;

namespace OpenSekai.App.Playback
{
    /// <summary>
    /// The screen, scene and transition state a start depends on. PlayService reads this instead of
    /// reaching for the retained singletons, so a test can describe a library that is not ready.
    /// </summary>
    public interface IPlaySurface
    {
        /// <summary>True when a screen manager and scene manager are alive.</summary>
        bool Exists { get; }

        SceneManager.Scene CurrentScene { get; }

        /// <summary>True when the page that owns the start button can still start a live.</summary>
        bool IsLibraryReady { get; }

        UniTask<bool> PrepareLiveLoadingAsync(CancellationToken token);

        void BeginSession(string chartHash);

        void ForceFinishTransition();

        void PushLiveLoading();

        void EnterCore();

        /// <summary>Enters the Next SEKAI engine's scene (NextSekaiLive).</summary>
        /// <param name="onAbandoned">
        /// Runs when the scene change is given up after this call returned: the loading curtain went away before it
        /// covered the screen, or the deferred scene request failed. A failure during the call itself throws instead.
        /// </param>
        void EnterNextSekaiEngine(Action onAbandoned);

        void SubscribeSceneExit(Action handler);

        void UnsubscribeSceneExit(Action handler);
    }
}
