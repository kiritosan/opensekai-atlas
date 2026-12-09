using OpenSekai.Shared.Diagnostics;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace Sekai
{
	public class SceneManager : MonoBehaviour
	{
		public enum Scene
		{
			None = 0,
			Title = 0,
			OutGame = 1,
			VRMode = 2,
			TransitionBlank = 3,
			Core = 4,
			VirtualLiveLobby = 5,
			Splash = 6,
			SuperVirtualLiveLobby = 7,
			Mysekai = 8,
			MusicScoreMaker = 9,
			Library = 10,

			/// <summary>The Next SEKAI engine's live (OpenSekai.NextSekai).</summary>
			NextSekaiLive = 11
		}

		private static SceneManager _instance;

		public event System.Action OnExitScene;

		private void Awake()
		{
			if (_instance != null && _instance != this)
			{
				Destroy(gameObject);
				return;
			}

			_instance = this;
			DontDestroyOnLoad(gameObject);
			CurrentScene = GetActiveScene();
			PrevScene = CurrentScene;
			NextScene = CurrentScene;
		}

		public static SceneManager Instance
		{
			get
			{
				if (_instance == null)
				{
					var go = GameObject.Find("SceneManager") ?? new GameObject("SceneManager");
					_instance = go.GetComponent<SceneManager>() ?? go.AddComponent<SceneManager>();
				}

				return _instance;
			}
		}

		public Scene CurrentScene { get; private set; } = Scene.MusicScoreMaker;
		public Scene PrevScene { get; private set; } = Scene.None;
		public Scene NextScene { get; private set; } = Scene.None;

		public void RequestScene(Scene scene)
		{
			NextScene = scene;
			Scene loadScene = ResolveLoadScene(scene);

			if (scene == Scene.MusicScoreMaker || scene == Scene.Library)
			{
				SoundManager.Instance.ReleasePackageAudio();
				if (UserDataManager.Instance.FreeLiveBootData is { } boot)
				{
					boot.TemporaryJacketData = null;
					boot.ReleaseMaterialAudio();
				}
			}

			string sceneName = GetSceneName(loadScene);
			if (!string.IsNullOrEmpty(sceneName))
			{
				using (FrameSpans.Measure("scene.exit"))
				{
					if (ScreenManager.ExistsInstance && ScreenManager.Instance != null)
					{
						ScreenManager.Instance.ExitScene();
					}

					OnExitScene?.Invoke();
				}

				using (FrameSpans.Measure("scene.load", sceneName)) UnitySceneManager.LoadScene(sceneName);
				PrevScene = CurrentScene;
				CurrentScene = loadScene;
			}
		}

		private Scene ResolveLoadScene(Scene requestedScene)
		{
			if (string.IsNullOrEmpty(GetSceneName(requestedScene)))
			{
				return requestedScene;
			}

			if (CurrentScene == Scene.TransitionBlank)
			{
				return requestedScene;
			}

			if (IsTransitionBlankSource(CurrentScene)
				&& (requestedScene == Scene.OutGame || requestedScene == Scene.MusicScoreMaker || requestedScene == Scene.Library))
			{
				return Scene.TransitionBlank;
			}

			if (CurrentScene == Scene.OutGame && IsOutGameTransitionDestination(requestedScene))
			{
				return Scene.TransitionBlank;
			}

			if (CurrentScene == Scene.Mysekai
				&& (requestedScene == Scene.Title || requestedScene == Scene.OutGame || requestedScene == Scene.Mysekai))
			{
				return Scene.TransitionBlank;
			}

			return requestedScene;
		}

		private static bool IsTransitionBlankSource(Scene scene)
		{
			switch (scene)
			{
				case Scene.VRMode:
				case Scene.Core:
				case Scene.VirtualLiveLobby:
				case Scene.SuperVirtualLiveLobby:
				case Scene.MusicScoreMaker:
				case Scene.Library:
				case Scene.NextSekaiLive:
					return true;
				default:
					return false;
			}
		}

		private static bool IsOutGameTransitionDestination(Scene scene)
		{
			switch (scene)
			{
				case Scene.VRMode:
				case Scene.Core:
				case Scene.VirtualLiveLobby:
				case Scene.SuperVirtualLiveLobby:
				case Scene.Mysekai:
				case Scene.MusicScoreMaker:
				case Scene.Library:
					return true;
				default:
					return false;
			}
		}

		/// <summary>
		/// Whether <paramref name="scene"/> can be loaded: it has a scene file and that file is in the build. Unity
		/// only logs an error for a scene missing from the build and loads nothing, so a caller that has to roll back
		/// asks first.
		/// </summary>
		public static bool IsInBuild(Scene scene)
		{
			string name = GetSceneName(scene);
			return !string.IsNullOrEmpty(name) && Application.CanStreamedLevelBeLoaded(name);
		}

		private static string GetSceneName(Scene scene)
		{
			switch (scene)
			{
				case Scene.Core:
					return "Core";
				case Scene.TransitionBlank:
					return "TransitionBlank";
				case Scene.MusicScoreMaker:
					return "MusicScoreMaker";
				case Scene.Library:
					return "Library";
				case Scene.NextSekaiLive:
					return "NextSekaiLive";
				default:
					return string.Empty;
			}
		}

		private static Scene GetActiveScene()
		{
			string sceneName = UnitySceneManager.GetActiveScene().name;
			if (System.Enum.TryParse(sceneName, out Scene scene))
			{
				return scene;
			}

			return Scene.None;
		}
	}
}
