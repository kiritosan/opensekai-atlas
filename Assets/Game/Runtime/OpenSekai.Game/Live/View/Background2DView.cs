using System.IO;
using OpenSekai.Shared.Diagnostics;
using Sekai.Core.Live;
using OpenSekai.Shared.Packages;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Video;
using CriWare;
using Sekai;

namespace Sekai.Live
{
	public class Background2DView : LiveViewBase
	{
		private const string DEFAULT_BACKGROUND_BUNDLE_NAME = "live/2dmode/background/default";
		private const string DEFAULT_BACKGROUND_ASSET_NAME = "default";
		private const float BASE_ASPECT = 16f / 9f;
		private const string MOVIE_QUAD_NAME = "OpenSekaiMovieQuad";
		private const int DEFAULT_MOVIE_TEXTURE_WIDTH = 1920;
		private const int DEFAULT_MOVIE_TEXTURE_HEIGHT = 1080;
		private const int STAGE_GLOW_TEXTURE_SIZE = 256;
		private const float DEEP_SPACE_GLOW_REFRESH_SECONDS = 0.1f;
		private const int STAGE_GLOW_BAKE_PASS = 1;
		private static readonly int _stageModeId = Shader.PropertyToID("_StageMode");
		private static readonly int _stageTimeId = Shader.PropertyToID("_StageTime");
		private static readonly int _stageGlowTexId = Shader.PropertyToID("_StageGlowTex");
		private static readonly int _useGlowTexId = Shader.PropertyToID("_UseGlowTex");

		[UnityEngine.Serialization.FormerlySerializedAs("_movieCamera")]
		[SerializeField]
		private Camera movieCamera;

		[UnityEngine.Serialization.FormerlySerializedAs("_jacketCamera")]
		[SerializeField]
		private Camera jacketCamera;

		[UnityEngine.Serialization.FormerlySerializedAs("_jacketModeRoot")]
		[SerializeField]
		private GameObject jacketModeRoot;

		[UnityEngine.Serialization.FormerlySerializedAs("_movieModeRoot")]
		[SerializeField]
		private GameObject movieModeRoot;

		[UnityEngine.Serialization.FormerlySerializedAs("_backgroundRenderer")]
		[SerializeField]
		private SpriteRenderer backgroundRenderer;

		[UnityEngine.Serialization.FormerlySerializedAs("_movieRenderer")]
		[SerializeField]
		private SpriteRenderer movieRenderer;

		[UnityEngine.Serialization.FormerlySerializedAs("_jackets")]
		[SerializeField]
		private SpriteRenderer[] jackets;

		private BaseLiveController _baseController;
		private LiveBackgroundSkin _skin;
		private LiveBackgroundComposition _composition;
		private Texture2D _externalJacketTexture;
		private Sprite _externalJacketSprite;
		private int _lastRenderedScreenWidth;
		private int _lastRenderedScreenHeight;
		private VideoPlayer _videoPlayer;
		private RenderTexture _movieTexture;
		private GameObject _movieQuadObject;
		private Mesh _movieQuadMesh;
		private MeshRenderer _movieQuadRenderer;
		private Material _movieMaterial;
		private bool _movieModeActive;
		internal bool IsMovieModeActive => _movieModeActive;
		internal event System.Action MovieModeChanged;
		private bool _pendingMoviePlay;
		private bool _movieStarted;
		private float _pendingMovieStartTime;
		private string _moviePlaybackPath;
		private Material _defaultBackgroundMaterial;
		private Material _stageMaterial;
		private RenderTexture _stageGlowTexture;
		private bool _stageGlowIsDynamic;
		private float _lastGlowBakeTime;
        private bool _backgroundMoving;
        private bool _backgroundPaused;
        private float _backgroundClock;
        private int _lastPackMotionFrame;
        private float _jacketCameraBaseFov = -1f;

		private void Awake()
		{
			DisableMovieMode();
			if (jacketCamera != null)
			{
				jacketCamera.enabled = false;
				_jacketCameraBaseFov = jacketCamera.fieldOfView;
			}
		}

		public override void Setup(BaseLiveController controller)
		{
			_composition?.Dispose();
			_composition = null;
			ClearStage();
			_skin = (controller?.BootData as FreeLiveBootData)?.BackgroundSkin;
			_baseController = controller;
			DisableMovieMode();
			SetupRenderTarget();
			SetJacketsActive(false);
		}

		public override void OnLoad()
		{
			// A chart's own movie comes first (unless the resource pack's scene asks to stay), then the
			// scene: the pack's or the built-in one, with the stage chosen in the shop as its bottom layer.
			if ((_skin == null || _skin.PreferVideo) && TrySetupMovie())
			{
				return;
			}

			SetupScene();
		}

		/// <summary>The scene without a movie: the shop stage when one is chosen and drawable, else the still background.</summary>
		private void SetupScene()
		{
			LiveStage stage = LiveStages.Find(_baseController?.Settings?.LiveBackgroundId);
			if (_skin?.IsGallery != true && stage != null && TrySetupStage(stage))
			{
				return;
			}

			SetupPackOrJacket();
		}

		/// <summary>
		/// Draws a shop stage as the bottom layer of the scene: under a resource pack's layers in place of its
		/// bottom picture, or else on the sprite that shows the built-in default background. Either way the cover
		/// card and its frame stay in front of it. It is drawn again every frame on its own clock, which runs from
		/// the moment the scene loads (the music-info page) until the scene is left and stops only while the live
		/// is paused. The music time would hold it still before the first note and after the last.
		/// </summary>
		private bool TrySetupStage(LiveStage stage)
		{
			Shader shader = ResourceCatalog.LiveStageShader.Load();
			if (shader == null || backgroundRenderer == null || jacketCamera == null)
			{
				return false;
			}

			_defaultBackgroundMaterial = backgroundRenderer.sharedMaterial;
			_stageMaterial = new Material(shader) { name = "OpenSekai Stage " + stage.Id };
			_stageMaterial.SetFloat(_stageModeId, stage.Mode);
			_backgroundClock = LiveStages.STILL_TIME;
			_backgroundPaused = false;
			_stageMaterial.SetFloat(_stageTimeId, _backgroundClock);
			_stageGlowIsDynamic = stage.Id == LiveStages.DEEP_SPACE;
			BakeStageGlow();
			_backgroundMoving = _baseController?.Settings?.LiveBackgroundMotion ?? true;
			LiveStageFloor floor = LoadStageFloor();
			if (floor == null || !TrySetupComposition(floor))
			{
				SetupJacket();
				backgroundRenderer.sharedMaterial = _stageMaterial;
			}
			RenderStage();
			gameObject.SetActive(_backgroundMoving);
			SetContinuousStageCameraEnabled(_backgroundMoving && !_backgroundPaused);
			LogStageDiagnostics(stage.Id, stage.Mode);
			return true;
		}

		private void BakeStageGlow()
		{
			if (_stageMaterial == null)
			{
				return;
			}

			using (FrameSpans.Measure("stage:glowBake"))
			{
				if (_stageGlowTexture == null)
				{
					_stageGlowTexture = new RenderTexture(STAGE_GLOW_TEXTURE_SIZE, STAGE_GLOW_TEXTURE_SIZE, 0, RenderTextureFormat.ARGB32)
					{
						name = "OpenSekai Stage Glow",
						filterMode = FilterMode.Bilinear,
						wrapMode = TextureWrapMode.Clamp
					};
					_stageGlowTexture.Create();
				}

				Graphics.Blit(null, _stageGlowTexture, _stageMaterial, STAGE_GLOW_BAKE_PASS);
				_stageMaterial.SetTexture(_stageGlowTexId, _stageGlowTexture);
				_stageMaterial.SetFloat(_useGlowTexId, 1f);
				_lastGlowBakeTime = _backgroundClock;
			}
		}

		/// <summary>
		/// The camera that draws the scene on show: a resource pack's scene has its own, and the built-in one sits
		/// under the jacket root, which is off while a pack's scene is up.
		/// </summary>
		private Camera SceneCamera => _composition != null ? _composition.Camera : jacketCamera;

		private void SetContinuousStageCameraEnabled(bool active)
		{
			Camera sceneCamera = SceneCamera;
			if (sceneCamera == null)
			{
				return;
			}

			if (active && _stageMaterial != null && _baseController?.BackgroundTexture != null)
			{
				sceneCamera.targetTexture = _baseController.BackgroundTexture;
				if (sceneCamera.depth >= 0f)
				{
					sceneCamera.depth = -50f;
				}
				sceneCamera.enabled = true;
			}
			else
			{
				sceneCamera.enabled = false;
			}
		}

		/// <summary>The stage on the default background's sprite and placement; null when that sprite cannot be read.</summary>
		private LiveStageFloor LoadStageFloor()
		{
			Sprite sprite = AssetBundleUtility.LoadAsset<Sprite>(DEFAULT_BACKGROUND_BUNDLE_NAME, DEFAULT_BACKGROUND_ASSET_NAME);
			return sprite == null ? null : new LiveStageFloor(sprite, _stageMaterial, backgroundRenderer.transform);
		}

		private void RenderStage()
		{
			if (_composition != null) RenderComposition();
			else RenderJacketBackground();
		}

		private void ClearStage()
		{
			_backgroundMoving = false;
			_stageGlowIsDynamic = false;
			SetContinuousStageCameraEnabled(false);
			if (_stageGlowTexture != null)
			{
				_stageGlowTexture.Release();
				Destroy(_stageGlowTexture);
				_stageGlowTexture = null;
			}
			if (_stageMaterial == null)
			{
				return;
			}

			if (backgroundRenderer != null)
			{
				backgroundRenderer.sharedMaterial = _defaultBackgroundMaterial;
			}
			Destroy(_stageMaterial);
			_stageMaterial = null;
			_defaultBackgroundMaterial = null;
		}

		private void SetupPackOrJacket()
		{
			if (TrySetupComposition(null))
			{
				_backgroundClock = 0f;
				_backgroundPaused = false;
				_lastPackMotionFrame = 0;
				_backgroundMoving = _composition.HasMotion && (_baseController?.Settings?.LiveBackgroundMotion ?? true);
				RenderComposition();
				gameObject.SetActive(_backgroundMoving);
				LogStageDiagnostics("pack", 0);
				return;
			}
			SetupJacket();
			RenderJacketBackground();
			gameObject.SetActive(false);
			LogStageDiagnostics("static", 0);
		}

		private void LogStageDiagnostics(string stageId, int stageMode)
		{
			if (!FrameSpans.Active)
			{
				return;
			}

			RenderTexture bg = _baseController?.BackgroundTexture;
			string bgInfo = bg != null ? bg.width + "x" + bg.height + "(d" + bg.depth + ")" : "null";
			string glowInfo = _stageGlowTexture != null ? _stageGlowTexture.width + "x" + _stageGlowTexture.height : "none";
			int renderRes = _baseController?.Settings?.RenderResolution ?? -1;
			Camera sceneCamera = SceneCamera;
			bool camEnabled = sceneCamera != null && sceneCamera.isActiveAndEnabled;
			bool camHdr = sceneCamera != null && sceneCamera.allowHDR;
			bool camMsaa = sceneCamera != null && sceneCamera.allowMSAA;
			LiveTrace.WritePerformance("[StageDiag] stage=" + stageId
				+ " mode=" + stageMode
				+ " motion=" + (_backgroundMoving ? 1 : 0)
				+ " glowDyn=" + (_stageGlowIsDynamic ? 1 : 0)
				+ " glowRT=" + glowInfo
				+ " bgRT=" + bgInfo
				+ " screen=" + Screen.width + "x" + Screen.height
				+ " renderRes=" + renderRes
				+ " sceneCam=" + (camEnabled ? 1 : 0)
				+ "(hdr=" + (camHdr ? 1 : 0) + ",msaa=" + (camMsaa ? 1 : 0) + ")"
				+ " comp=" + (_composition != null ? 1 : 0));
		}

		/// <summary>
		/// Builds the resource pack's scene in place of the built-in one, with <paramref name="floor"/> (a shop
		/// stage) as its bottom layer when given. False when there is no pack scene or nothing of it can be drawn.
		/// </summary>
		private bool TrySetupComposition(LiveStageFloor floor)
		{
			if (_skin == null || jacketCamera == null || backgroundRenderer == null)
			{
				return false;
			}

			DisableMovieMode();
			_composition?.Dispose();
			// The pack's scene copies this camera and fits its own field of view from the 16:9 one.
			if (_jacketCameraBaseFov > 0f)
			{
				jacketCamera.fieldOfView = _jacketCameraBaseFov;
			}
			_composition = _skin.Create(jacketCamera, transform, backgroundRenderer.sharedMaterial,
				_skin.UsesJacket ? LoadJacketTexture() : null, floor);
			if (_composition.HasVisibleLayers)
			{
				jacketModeRoot.SetActive(false);
				return true;
			}
			_composition.Dispose();
			_composition = null;
			return false;
		}

		private void RenderComposition()
		{
			bool wasActive = gameObject.activeSelf;
			gameObject.SetActive(true);
			_baseController.EnsureBackgroundTextureSizeForCurrentScreen();
			_composition.Render(_baseController.BackgroundTexture, _backgroundMoving ? _backgroundClock : null);
			_lastRenderedScreenWidth = Screen.width;
			_lastRenderedScreenHeight = Screen.height;
			gameObject.SetActive(wasActive);
		}

		private void SetupRenderTarget()
		{
			bool useMovieCamera = ShouldUseMovieCamera();
			if (jacketCamera != null)
			{
				jacketCamera.enabled = false;
				jacketCamera.targetTexture = useMovieCamera ? null : _baseController?.BackgroundTexture;
			}

			if (movieCamera != null)
			{
				movieCamera.enabled = false;
				movieCamera.targetTexture = useMovieCamera ? _baseController?.BackgroundTexture : null;
			}
		}

		private bool ShouldUseMovieCamera()
		{
			return _baseController?.BootData?.MusicCategory == MusicCategory.mv_2d;
		}

		private void SetupJacket()
		{
			if (jacketModeRoot != null)
			{
				jacketModeRoot.SetActive(true);
			}
			DisableMovieMode();

			LoadDefaultBackground();
			Texture2D jacketTexture = LoadJacketTexture();
			if (jacketTexture != null)
			{
				ApplyJacketTexture(jacketTexture);
			}
		}

		/// <summary>Reads the default background sprite on Unity's loading thread, so the first live view does not read it in its frame.</summary>
		internal static Awaitable WarmDefaultBackgroundAsync(System.Threading.CancellationToken token) =>
			AssetBundleUtility.PreloadAssetsAsync<Sprite>(DEFAULT_BACKGROUND_BUNDLE_NAME, new[] { DEFAULT_BACKGROUND_ASSET_NAME }, token);

		private void LoadDefaultBackground()
		{
			if (backgroundRenderer != null)
			{
				Sprite sprite = AssetBundleUtility.LoadAsset<Sprite>(DEFAULT_BACKGROUND_BUNDLE_NAME, DEFAULT_BACKGROUND_ASSET_NAME);
				if (sprite != null)
				{
					backgroundRenderer.sprite = sprite;
				}
				backgroundRenderer.gameObject.SetActive(true);
			}
		}

		public override void OnUpdate(float musicTime)
		{
			if (_movieModeActive)
			{
				if (Screen.width != _lastRenderedScreenWidth || Screen.height != _lastRenderedScreenHeight)
				{
					UpdateMovieRenderTarget();
				}
				return;
			}

			if (_backgroundMoving)
			{
				return;
			}

			if (Screen.width == _lastRenderedScreenWidth && Screen.height == _lastRenderedScreenHeight)
			{
				return;
			}

			RenderStage();
		}

		private void Update()
		{
			if (!_backgroundMoving || _backgroundPaused)
			{
				return;
			}

			// Unscaled and capped: a hitch while the chart loads must not throw the background forward.
			_backgroundClock += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
			bool resized = Screen.width != _lastRenderedScreenWidth || Screen.height != _lastRenderedScreenHeight;
			if (_stageMaterial == null)
			{
				// Pack motion without a shop stage only needs a 30 Hz backdrop.
				int frame = Mathf.FloorToInt(_backgroundClock * 30f);
				if (frame != _lastPackMotionFrame || resized)
				{
					_lastPackMotionFrame = frame;
					RenderComposition();
				}
				return;
			}

			using (FrameSpans.Measure("stage:update"))
			{
				_stageMaterial.SetFloat(_stageTimeId, _backgroundClock);

				// Static-glow stages reuse their baked 256x256 glow RT for the entire live; deepSpace's
				// slow-drifting clouds only need a lazy refresh every 0.1s.
				if (_stageGlowIsDynamic && _backgroundClock - _lastGlowBakeTime >= DEEP_SPACE_GLOW_REFRESH_SECONDS)
				{
					BakeStageGlow();
				}

				// Let URP render the scene's camera on its normal frame schedule instead of calling Camera.Render()
				// inside Update(), which triggered a separate synchronous RenderGraph pass every frame.
				if (resized)
				{
					if (_composition != null)
					{
						RenderComposition();
					}
					else
					{
						RenderJacketBackground(prepared: true);
					}
				}
				else
				{
					_composition?.ApplyMotion(_backgroundClock);
				}
				SetContinuousStageCameraEnabled(true);
			}
		}

		public override void MusicStart(float musicTime)
		{
			// The info page is up now, but the music does not start until it is gone: only get the
			// movie ready here, and start it with the audio.
			if (!_movieModeActive || _videoPlayer == null || _videoPlayer.isPrepared)
			{
				return;
			}

			_videoPlayer.Prepare();
		}

		public override void MusicPlaybackStart(float musicTime)
		{
			if (!_movieModeActive)
			{
				return;
			}

			_movieStarted = true;
			PlayMovieAt(Mathf.Max(GetInitialMovieStartTime(), musicTime));
		}

		public override void MusicSeek(float musicTime)
		{
			if (!_movieModeActive || !_movieStarted || _videoPlayer == null)
			{
				return;
			}

			if (!_videoPlayer.isPrepared)
			{
				_pendingMovieStartTime = Mathf.Max(0f, musicTime);
				return;
			}

			if (_videoPlayer.canSetTime)
			{
				_videoPlayer.time = Mathf.Max(0f, musicTime);
			}
		}

		public override void Pause()
		{
			_backgroundPaused = true;
			if (_backgroundMoving)
			{
				// Reuse the already-rendered BackgroundTexture pixels while paused.
				SetContinuousStageCameraEnabled(false);
			}
			if (_movieModeActive && _videoPlayer != null && _videoPlayer.isPlaying)
			{
				_videoPlayer.Pause();
			}
		}

		public override void Resume(float musicTime)
		{
			_backgroundPaused = false;
			if (_backgroundMoving)
			{
				SetContinuousStageCameraEnabled(true);
			}
			// A pause before the music started (the run-in) must not start the movie early.
			if (!_movieModeActive || !_movieStarted)
			{
				return;
			}

			// The music resumes where the live put it (a pause rewinds, the app may have been in the
			// background); the movie goes back to that same time, not to where its decoder stopped (X-B2).
			PlayMovieAt(Mathf.Max(GetInitialMovieStartTime(), musicTime));
		}

		public override void Retry()
		{
			_backgroundPaused = false;
			if (_backgroundMoving)
			{
				SetContinuousStageCameraEnabled(true);
			}
			if (!_movieModeActive)
			{
				return;
			}

			_pendingMoviePlay = false;
			_movieStarted = false;
			_pendingMovieStartTime = 0f;
			if (_videoPlayer != null)
			{
				_videoPlayer.Stop();
				_videoPlayer.Prepare();
			}
		}

		public override void Finish()
		{
			_backgroundPaused = true;
			SetContinuousStageCameraEnabled(false);
			StopMovie();
		}

		public override void Finish(float duration)
		{
			Finish();
		}

		public override void OnUnload()
		{
			StopMovie();
		}

		private void RenderJacketBackground(bool prepared = false)
		{
			if (jacketCamera == null)
			{
				return;
			}

			bool wasActive = gameObject.activeSelf;
			if (!wasActive)
			{
				gameObject.SetActive(true);
			}

			if (!prepared)
			{
				if (jacketModeRoot != null)
				{
					jacketModeRoot.SetActive(true);
				}
				DisableMovieMode();
			}

			_baseController?.EnsureBackgroundTextureSizeForCurrentScreen();
			jacketCamera.targetTexture = _baseController?.BackgroundTexture;
			float aspect = GetRenderTargetAspect();
			if (aspect > 0f)
			{
				jacketCamera.aspect = aspect;
				// Narrower than 16:9 the lanes keep their width and shrink, so the scene keeps its width too
				// and shows more above and below: the cover stays where it sits against the lanes.
				if (_jacketCameraBaseFov > 0f)
				{
					jacketCamera.fieldOfView = Sekai.Core.SekaiCameraAspect.CalculateVerticalFov(_jacketCameraBaseFov, aspect);
				}
				jacketCamera.ResetProjectionMatrix();
			}
			jacketCamera.enabled = true;
			jacketCamera.Render();
			jacketCamera.enabled = false;
			_lastRenderedScreenWidth = Screen.width;
			_lastRenderedScreenHeight = Screen.height;

			if (!wasActive)
			{
				gameObject.SetActive(false);
			}
		}

		private bool TrySetupMovie()
		{
			string moviePath = ResolveCustomMoviePath();
			if (!ShouldUseMovieCamera() || string.IsNullOrEmpty(moviePath) || !File.Exists(moviePath) || movieCamera == null || movieRenderer == null)
			{
				return false;
			}
			_moviePlaybackPath = LiveMediaFiles.PrepareMoviePlaybackPath(moviePath);
			if (string.IsNullOrEmpty(_moviePlaybackPath) || !File.Exists(_moviePlaybackPath))
			{
				return false;
			}

			gameObject.SetActive(true);
			SetMovieModeActive(true);
			_pendingMoviePlay = false;
			_pendingMovieStartTime = 0f;
			SetJacketsActive(false);
			if (jacketModeRoot != null)
			{
				jacketModeRoot.SetActive(false);
			}
			if (movieModeRoot != null)
			{
				movieModeRoot.SetActive(true);
			}
			movieRenderer.gameObject.SetActive(true);
			movieRenderer.enabled = false;

			EnsureMovieQuad();
			SetupVideoPlayer(_moviePlaybackPath);
			UpdateMovieRenderTarget();
			movieCamera.enabled = true;
			return true;
		}

		private string ResolveCustomMoviePath()
		{
			FreeLiveBootData bootData = _baseController?.BootData as FreeLiveBootData;
			if (bootData == null || string.IsNullOrEmpty(bootData.CustomMusicScorePath))
			{
				return null;
			}

			// Only the resolved paths are needed here: reading the package manifest is packaging, and
			// the App-side entry wrapper would also build an audio object for nothing.
			SongPackage package = SongPackageStorage.LoadEntry(bootData.CustomMusicScorePath);
			string moviePath = package?.VideoPath;
			return string.IsNullOrEmpty(moviePath) ? null : moviePath;
		}

		private void SetupVideoPlayer(string moviePath)
		{
			if (_videoPlayer == null)
			{
				_videoPlayer = movieRenderer.GetComponent<VideoPlayer>();
			}
			if (_videoPlayer == null)
			{
				_videoPlayer = movieRenderer.gameObject.AddComponent<VideoPlayer>();
			}

			_videoPlayer.prepareCompleted -= OnMoviePrepared;
			_videoPlayer.errorReceived -= OnMovieError;
			_videoPlayer.prepareCompleted += OnMoviePrepared;
			_videoPlayer.errorReceived += OnMovieError;
			_videoPlayer.playOnAwake = false;
			_videoPlayer.isLooping = false;
			_videoPlayer.waitForFirstFrame = true;
			_videoPlayer.skipOnDrop = true;
			_videoPlayer.timeReference = VideoTimeReference.Freerun;
			_videoPlayer.audioOutputMode = VideoAudioOutputMode.None;
			_videoPlayer.renderMode = VideoRenderMode.RenderTexture;
			_videoPlayer.source = VideoSource.Url;
			_videoPlayer.url = ToFileUri(moviePath);
			_videoPlayer.targetTexture = EnsureMovieTexture(DEFAULT_MOVIE_TEXTURE_WIDTH, DEFAULT_MOVIE_TEXTURE_HEIGHT);
			ApplyMovieTexture();
			_videoPlayer.Prepare();
		}

		private void OnMoviePrepared(VideoPlayer source)
		{
			if (!_movieModeActive || source != _videoPlayer)
			{
				return;
			}

			int width = source.width > 0 ? (int)source.width : DEFAULT_MOVIE_TEXTURE_WIDTH;
			int height = source.height > 0 ? (int)source.height : DEFAULT_MOVIE_TEXTURE_HEIGHT;
			source.targetTexture = EnsureMovieTexture(width, height);
			ApplyMovieTexture();
			UpdateMovieRenderTarget();
			if (_pendingMoviePlay)
			{
				PlayMovieAt(_pendingMovieStartTime);
			}
		}

		private void OnMovieError(VideoPlayer source, string message)
		{
			if (!_movieModeActive || source != _videoPlayer)
			{
				return;
			}

			Debug.LogWarningFormat("2DMV playback failed. url:{0} error:{1}", source != null ? source.url : string.Empty, message);
			// The same scene a chart without a movie gets, the chosen shop stage included (R-B-g5).
			SetupScene();
		}

		private RenderTexture EnsureMovieTexture(int width, int height)
		{
			width = Mathf.Max(1, width);
			height = Mathf.Max(1, height);
			if (_movieTexture != null && _movieTexture.width == width && _movieTexture.height == height)
			{
				return _movieTexture;
			}

			if (_movieTexture != null)
			{
				_movieTexture.Release();
				Destroy(_movieTexture);
			}
			_movieTexture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
			_movieTexture.name = "OpenSekai 2DMV Texture";
			_movieTexture.Create();
			return _movieTexture;
		}

		private void EnsureMovieQuad()
		{
			if (_movieQuadObject != null)
			{
				_movieQuadObject.SetActive(true);
				return;
			}

			Transform parent = movieModeRoot != null ? movieModeRoot.transform : transform;
			_movieQuadObject = new GameObject(MOVIE_QUAD_NAME);
			_movieQuadObject.layer = gameObject.layer;
			_movieQuadObject.transform.SetParent(parent, false);
			_movieQuadObject.transform.localPosition = Vector3.zero;
			_movieQuadObject.transform.localRotation = Quaternion.identity;
			MeshFilter meshFilter = _movieQuadObject.AddComponent<MeshFilter>();
			_movieQuadMesh = CreateMovieQuadMesh();
			meshFilter.sharedMesh = _movieQuadMesh;
			_movieQuadRenderer = _movieQuadObject.AddComponent<MeshRenderer>();
			_movieQuadRenderer.shadowCastingMode = ShadowCastingMode.Off;
			_movieQuadRenderer.receiveShadows = false;
			_movieMaterial = CreateMovieMaterial();
			_movieQuadRenderer.sharedMaterial = _movieMaterial;
		}

		private static Mesh CreateMovieQuadMesh()
		{
			Mesh mesh = new Mesh();
			mesh.name = "OpenSekai 2DMV Quad";
			mesh.vertices = new[]
			{
				new Vector3(-0.5f, -0.5f, 0f),
				new Vector3(0.5f, -0.5f, 0f),
				new Vector3(-0.5f, 0.5f, 0f),
				new Vector3(0.5f, 0.5f, 0f)
			};
			mesh.uv = new[]
			{
				new Vector2(0f, 0f),
				new Vector2(1f, 0f),
				new Vector2(0f, 1f),
				new Vector2(1f, 1f)
			};
			mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
			mesh.RecalculateBounds();
			return mesh;
		}

		private Material CreateMovieMaterial()
		{
			Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
			if (shader == null)
			{
				shader = Shader.Find("Sprites/Default");
			}

			Material material = shader != null
				? new Material(shader)
				: new Material(movieRenderer.sharedMaterial);
			material.name = "OpenSekai 2DMV Material";
			if (material.HasProperty("_Cull"))
			{
				material.SetFloat("_Cull", (float)CullMode.Off);
			}
			return material;
		}

		private void ApplyMovieTexture()
		{
			if (_movieMaterial == null || _movieTexture == null)
			{
				return;
			}

			_movieMaterial.mainTexture = _movieTexture;
			if (_movieMaterial.HasProperty("_BaseMap"))
			{
				_movieMaterial.SetTexture("_BaseMap", _movieTexture);
			}
			float brightness = Mathf.Clamp01(_baseController?.Settings?.MovieBrightness ?? 1f);
			var tint = new Color(brightness, brightness, brightness, 1f);
			if (_movieMaterial.HasProperty("_Color"))
			{
				_movieMaterial.SetColor("_Color", tint);
			}
			if (_movieMaterial.HasProperty("_BaseColor"))
			{
				_movieMaterial.SetColor("_BaseColor", tint);
			}
		}

		private void UpdateMovieRenderTarget()
		{
			if (movieCamera == null)
			{
				return;
			}

			_baseController?.EnsureBackgroundTextureSizeForCurrentScreen();
			movieCamera.targetTexture = _baseController?.BackgroundTexture;
			float aspect = GetRenderTargetAspect(movieCamera);
			if (aspect > 0f)
			{
				movieCamera.aspect = aspect;
				movieCamera.ResetProjectionMatrix();
			}
			UpdateMovieQuadScale(aspect);
			_lastRenderedScreenWidth = Screen.width;
			_lastRenderedScreenHeight = Screen.height;
		}

		private void UpdateMovieQuadScale(float targetAspect)
		{
			if (_movieQuadObject == null || movieCamera == null)
			{
				return;
			}

			if (targetAspect <= 0f)
			{
				targetAspect = BASE_ASPECT;
			}
			float videoAspect = GetMovieAspect();
			float viewHeight = movieCamera.orthographic ? movieCamera.orthographicSize * 2f : 10f;
			float viewWidth = viewHeight * targetAspect;
			float quadWidth = viewWidth;
			float quadHeight = viewHeight;
			if (videoAspect > targetAspect)
			{
				quadWidth = quadHeight * videoAspect;
			}
			else if (videoAspect > 0f)
			{
				quadHeight = quadWidth / videoAspect;
			}

			_movieQuadObject.transform.localScale = new Vector3(quadWidth, quadHeight, 1f);
		}

		private float GetMovieAspect()
		{
			if (_videoPlayer != null && _videoPlayer.width > 0 && _videoPlayer.height > 0)
			{
				return (float)_videoPlayer.width / _videoPlayer.height;
			}
			if (_movieTexture != null && _movieTexture.height > 0)
			{
				return (float)_movieTexture.width / _movieTexture.height;
			}
			return BASE_ASPECT;
		}

		private void PlayMovieAt(float musicTime)
		{
			if (_videoPlayer == null)
			{
				return;
			}

			_pendingMoviePlay = true;
			_pendingMovieStartTime = Mathf.Max(0f, musicTime);
			if (!_videoPlayer.isPrepared)
			{
				_videoPlayer.Prepare();
				return;
			}

			_pendingMoviePlay = false;
			if (_videoPlayer.canSetTime && _pendingMovieStartTime > 0.05f)
			{
				_videoPlayer.time = _pendingMovieStartTime;
			}
			_videoPlayer.Play();
		}

		private float GetInitialMovieStartTime()
		{
			long startMusicTimeMs = _baseController?.BootData?.MusicData?.StartMusicTimeMs ?? 0L;
			if (startMusicTimeMs >= 1L)
			{
				return startMusicTimeMs / 1000f;
			}
			return 0f;
		}

		private void StopMovie()
		{
			_pendingMoviePlay = false;
			_movieStarted = false;
			_pendingMovieStartTime = 0f;
			if (_videoPlayer != null)
			{
				_videoPlayer.Stop();
			}
		}

		private float GetRenderTargetAspect()
		{
			return GetRenderTargetAspect(jacketCamera);
		}

		private float GetRenderTargetAspect(Camera targetCamera)
		{
			RenderTexture targetTexture = targetCamera != null ? targetCamera.targetTexture : null;
			if (targetTexture != null && targetTexture.height > 0)
			{
				return (float)targetTexture.width / targetTexture.height;
			}

			return Screen.height > 0 ? (float)Screen.width / Screen.height : BASE_ASPECT;
		}

		private void SetMovieModeActive(bool active)
		{
			if (_movieModeActive == active) return;
			_movieModeActive = active;
			MovieModeChanged?.Invoke();
		}

		private void DisableMovieMode()
		{
			SetMovieModeActive(false);
			StopMovie();
			if (movieModeRoot != null)
			{
				movieModeRoot.SetActive(false);
			}
			if (_movieQuadObject != null)
			{
				_movieQuadObject.SetActive(false);
			}
			if (movieRenderer != null)
			{
				movieRenderer.enabled = false;
				movieRenderer.gameObject.SetActive(false);
			}
			if (movieCamera != null)
			{
				movieCamera.enabled = false;
				movieCamera.targetTexture = null;
			}
		}

		private Texture2D LoadJacketTexture()
		{
			ClearExternalJacketAssets();
			_externalJacketTexture = LiveMediaFiles.LoadCustomJacketTexture(_baseController?.BootData as FreeLiveBootData);
			return _externalJacketTexture;
		}

		private void ApplyJacketTexture(Texture2D texture)
		{
			if (jackets == null)
			{
				return;
			}

			if (_externalJacketSprite != null)
			{
				Destroy(_externalJacketSprite);
				_externalJacketSprite = null;
			}

			int side = Mathf.Min(texture.width, texture.height);
			var region = new Rect((texture.width - side) * 0.5f, (texture.height - side) * 0.5f, side, side);
			_externalJacketSprite = Sprite.Create(texture, region, new Vector2(0.5f, 0.5f),
				100f, 0, SpriteMeshType.FullRect);

			foreach (SpriteRenderer jacket in jackets)
			{
				if (jacket != null)
				{
					Vector2 size = SizeToCoverMask(jacket);
					jacket.sprite = _externalJacketSprite;
					jacket.drawMode = SpriteDrawMode.Sliced;
					jacket.size = size;
					jacket.gameObject.SetActive(true);
				}
			}
		}

		private Vector2 SizeToCoverMask(SpriteRenderer jacket)
		{
			Vector2 size = jacket.size;
			Transform surface = jacket.transform;
			SpriteMask mask = surface.parent != null ? surface.parent.GetComponentInChildren<SpriteMask>(true) : null;
			if (jacketCamera == null || mask == null || mask.sprite == null || size.x <= 0f || size.y <= 0f)
				return size;

			// The mask and the art are on differently tilted planes. Project the mask's
			// corners onto the art plane so the image fills the visible frame from the camera.
			Bounds bounds = mask.sprite.bounds;
			var plane = new Plane(surface.forward, surface.position);
			float scale = 1f;
			for (int corner = 0; corner < 4; corner++)
			{
				var edge = new Vector3((corner & 1) == 0 ? bounds.min.x : bounds.max.x,
					(corner & 2) == 0 ? bounds.min.y : bounds.max.y, bounds.center.z);
				Vector3 viewport = jacketCamera.WorldToViewportPoint(mask.transform.TransformPoint(edge));
				Ray ray = jacketCamera.ViewportPointToRay(viewport);
				if (!plane.Raycast(ray, out float distance)) continue;

				Vector3 point = surface.InverseTransformPoint(ray.GetPoint(distance));
				scale = Mathf.Max(scale, Mathf.Max(2f * Mathf.Abs(point.x) / size.x, 2f * Mathf.Abs(point.y) / size.y));
			}

			return size * scale;
		}

		private void SetJacketsActive(bool active)
		{
			if (jackets == null)
			{
				return;
			}

			foreach (SpriteRenderer jacket in jackets)
			{
				if (jacket != null)
				{
					jacket.gameObject.SetActive(active);
				}
			}
		}

		private void OnDestroy()
		{
			_composition?.Dispose();
			ClearStage();
			if (_videoPlayer != null)
			{
				_videoPlayer.prepareCompleted -= OnMoviePrepared;
				_videoPlayer.errorReceived -= OnMovieError;
			}
			ClearExternalJacketAssets();
			if (_movieTexture != null)
			{
				_movieTexture.Release();
				Destroy(_movieTexture);
				_movieTexture = null;
			}
			if (_movieMaterial != null)
			{
				Destroy(_movieMaterial);
				_movieMaterial = null;
			}
			if (_movieQuadMesh != null)
			{
				Destroy(_movieQuadMesh);
				_movieQuadMesh = null;
			}
		}

		private void ClearExternalJacketAssets()
		{
			if (_externalJacketSprite != null)
			{
				Destroy(_externalJacketSprite);
				_externalJacketSprite = null;
			}
			if (_externalJacketTexture != null)
			{
				Destroy(_externalJacketTexture);
				_externalJacketTexture = null;
			}
		}

		private static string ToFileUri(string path)
		{
			return new System.Uri(Path.GetFullPath(path)).AbsoluteUri;
		}
	}
}
