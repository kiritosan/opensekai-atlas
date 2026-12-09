using System.Linq;
using OpenSekai.MaterialPacks;
using Sekai.Live;
using UnityEngine;

namespace Sekai
{
	public class ParticleSystemController : MonoBehaviour
	{
		private ParticleSystem _particleSystem;

		private ParticleSystem[] _particleSystems;
		private (ParticleSystem particles, uint seed)[] _fixedSeedLayers;
#if UNITY_EDITOR
		private (ParticleSystem particles, uint salt)[] _captureAutoLayers;
#endif
		private static readonly System.Random _burstRandom = new System.Random();

		private ParticleSystemRenderer[] _renderers;
		private ParticleSystemRenderer[] _activeRenderers;
		private bool _renderersEnabled = true;
		private MaterialPropertyBlock _palette;
		private int _style;
		private static readonly int _layoutProperty = Shader.PropertyToID("_HitFxLayout");
		private Vector2 _scaleDelta;
		private Vector3 _offset;
		private Vector3? _lastPivot;
		private static readonly int _mapXProperty = Shader.PropertyToID("_HitFxMapX");
		private static readonly int _mapYProperty = Shader.PropertyToID("_HitFxMapY");
		private static readonly int _mapWProperty = Shader.PropertyToID("_HitFxMapW");
		private HitFxScreenMap _screenMap = HitFxScreenMap.Identity;

		internal static ParticleSystemController Create(GameObject prefab, Transform parent, LiveHitEffectSkin skin,
			bool varyBurst = false)
		{
			if (prefab == null) return null;
			var controller = Instantiate(prefab, parent, false).AddComponent<ParticleSystemController>();
			skin?.Apply(controller, prefab.name);
			if (prefab.name is LivePrefabDefine.FX_LONG_AURA or LivePrefabDefine.FX_CRITICAL_LONG_AURA
				or LivePrefabDefine.FX_LONG_HOLD_AURA or LivePrefabDefine.FX_CRITICAL_LONG_HOLD_AURA
				or LivePrefabDefine.FX_FLICK_AURA or LivePrefabDefine.FX_CRITICAL_FLICK_AURA)
			{
				if (controller.Sequence == null && skin?.HasTemplateTexture(prefab.name) != true)
					controller.AlignBuiltInHoldBeams();
			}
			if (controller.Sequence == null)
			{
				var layers = controller._particleSystems ?? controller.GetComponentsInChildren<ParticleSystem>(true);
				if (varyBurst)
				{
					// One pass, no iterators: a live builds hundreds of these while it loads (X-B10).
					int fixedCount = 0;
					foreach (var particles in layers)
						if (!particles.useAutoRandomSeed) fixedCount++;
					controller._fixedSeedLayers = new (ParticleSystem, uint)[fixedCount];
					int index = 0;
					foreach (var particles in layers)
						if (!particles.useAutoRandomSeed) controller._fixedSeedLayers[index++] = (particles, particles.randomSeed);
				}
#if UNITY_EDITOR
				if (LiveMotion.CaptureParticleRandom != null)
					controller._captureAutoLayers = layers.Select((p, i) => (particles: p, salt: unchecked((uint)(i + 1) * 2654435761u)))
						.Where(layer => layer.particles.useAutoRandomSeed).ToArray();
#endif
			}
			return controller;
		}

		private void AlignBuiltInHoldBeams()
		{
			// Both the base beam and its additive pass draw the bright edge at the bottom of the cell.
			foreach (var renderer in _renderers ?? GetComponentsInChildren<ParticleSystemRenderer>(true))
			{
				if (renderer.name is not ("aura" or "aura_add")) continue;
				renderer.pivot = new Vector3(renderer.pivot.x, 0.5f, renderer.pivot.z);

				// The burst stretches and fades above the hit. Keep its base there as it grows.
				var particles = renderer.GetComponent<ParticleSystem>();
				var shape = particles.shape;
				shape.position = new Vector3(shape.position.x, 0f, shape.position.z);
				var velocity = particles.velocityOverLifetime;
				if (velocity.enabled) velocity.yMultiplier = 0f;
				var force = particles.forceOverLifetime;
				if (force.enabled) force.yMultiplier = 0f;
			}
		}

		internal void SetHitLayout(MaterialSpriteSlot layout, bool screen)
		{
			if (layout?.Scale != null) _scaleDelta = new Vector2(layout.Scale[0] - 1f, layout.Scale[1] - 1f);
			if (layout?.Position == null) return;
			float unit = screen ? 10f / 1080f : LiveUtility.CalcLaneTransformX(1) - LiveUtility.CalcLaneTransformX(0);
			_offset = new Vector3(layout.Position[0], layout.Position[1], 0f) * unit;
		}

		/// <summary>
		/// Makes a lane light's strips (the "white" layers) <paramref name="width"/> across, once: they are drawn a little
		/// wider than the lane they light. Their size is their own, so the controller's scale does not change it.
		/// </summary>
		internal void FitStripWidth(float width)
		{
			if (_stripFitted || Sequence != null) return;
			_stripFitted = true;
			foreach (var layer in _particleSystems ?? GetComponentsInChildren<ParticleSystem>(true))
			{
				if (!layer.name.StartsWith("white", System.StringComparison.Ordinal)) continue;
				var main = layer.main;
				main.startSizeX = width;
			}
		}

		private bool _stripFitted;

		internal void Place(Vector3 anchor) => transform.localPosition = anchor + _offset;

		internal HitEffectSequence Sequence { get; set; }
		private bool _isPlayInternal;
		private bool _packPaused;

		internal void SetPackPaused(bool paused)
		{
			_packPaused = paused;
			if (Sequence != null || _particleSystems == null) return;
			foreach (var particles in _particleSystems)
			{
				if (paused && particles.isPlaying) particles.Pause(false);
				else if (!paused && particles.isPaused) particles.Play(false);
			}
		}

		internal void ResetPackPlayback()
		{
			_packPaused = false;
			Stop();
		}

		public bool IsPlaying
		{
			get
			{
				if (Sequence != null) return Sequence.Holding;
				int particleCount = 0;
				if (_particleSystems != null)
				{
					for (int i = 0; i < _particleSystems.Length; i++)
					{
						if (_particleSystems[i] != null)
						{
							particleCount += _particleSystems[i].particleCount;
						}
					}
				}

				return particleCount > 0 || (_particleSystem != null && _particleSystem.isPlaying);
			}
		}

		private void Awake()
		{
			_particleSystem = GetComponentInChildren<ParticleSystem>(true);
			_particleSystems = GetComponentsInChildren<ParticleSystem>(true);
			_renderers = GetComponentsInChildren<ParticleSystemRenderer>(true);
			int activeCount = 0;
			for (int i = 0; i < _renderers.Length; i++)
			{
				if (_renderers[i] != null && _renderers[i].enabled) activeCount++;
			}

			_activeRenderers = activeCount > 0
				? new ParticleSystemRenderer[activeCount]
				: System.Array.Empty<ParticleSystemRenderer>();
			int write = 0;
			for (int i = 0; i < _renderers.Length; i++)
			{
				if (_renderers[i] != null && _renderers[i].enabled) _activeRenderers[write++] = _renderers[i];
			}

			if (_particleSystems != null)
			{
				for (int i = 0; i < _particleSystems.Length; i++)
				{
					if (_particleSystems[i] == null)
					{
						continue;
					}

					_particleSystems[i].Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
				}
			}

			SetRenderersEnabled(false);
			enabled = false;
		}

		private void Update()
		{
			if (_packPaused) return;
			if (Sequence != null)
			{
				Sequence.Advance(Time.deltaTime);
				if (!Sequence.Active) enabled = false;
				return;
			}
			if (_isPlayInternal && !IsPlaying)
			{
				Stop();
			}
		}

		public void Play()
		{
			Play(0);
		}

		internal void Play(int style)
		{
			if (_packPaused) return;
			if (Sequence != null)
			{
				enabled = true;
				Sequence.Play(style);
				return;
			}
			SetStyle(style);
			if (_isPlayInternal && _particleSystems != null)
			{
				for (int i = 0; i < _particleSystems.Length; i++)
				{
					_particleSystems[i]?.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
				}
			}

#if UNITY_EDITOR
			var capture = LiveMotion.CaptureParticleRandom;
			if (capture != null && (_fixedSeedLayers is { Length: > 0 } || _captureAutoLayers is { Length: > 0 }))
			{
				uint variation = (uint)capture.Next(1, int.MaxValue);
				if (_captureAutoLayers != null)
					foreach (var layer in _captureAutoLayers)
					{
						layer.particles.useAutoRandomSeed = false;
						layer.particles.randomSeed = layer.salt ^ variation;
					}
				VaryFixedLayers(variation);
			}
			else
#endif
			if (_fixedSeedLayers is { Length: > 0 })
				VaryFixedLayers((uint)_burstRandom.Next(1, int.MaxValue));

			SetRenderersEnabled(true);
			enabled = true;
			if (_particleSystems != null)
			{
				for (int i = 0; i < _particleSystems.Length; i++)
				{
					_particleSystems[i]?.Play(false);
				}
			}

			_isPlayInternal = true;
		}

		private void VaryFixedLayers(uint variation)
		{
			if (_fixedSeedLayers == null) return;
			// A star and its trail share the authored seed and the variation for this burst.
			foreach (var layer in _fixedSeedLayers)
				layer.particles.randomSeed = layer.seed ^ variation;
		}

		internal void SetStyle(int style)
		{
			if (Sequence != null) { Sequence.SetStyle(style); return; }
			NextRushPalette.Apply(_renderers, style, ref _style, ref _palette);
			if (_scaleDelta == Vector2.zero) return;
			// Scale the finished particle geometry around the hit, including world-space particles and trails.
			Vector3 pivot = transform.position;
			if (_lastPivot.HasValue && pivot == _lastPivot.Value) return;
			_lastPivot = pivot;
			_palette ??= new MaterialPropertyBlock();
			var layout = new Vector4(_scaleDelta.x, _scaleDelta.y, pivot.x, pivot.y);
			foreach (var renderer in _renderers)
			{
				if (renderer == null) continue;
				renderer.GetPropertyBlock(_palette);
				_palette.SetVector(_layoutProperty, layout);
				renderer.SetPropertyBlock(_palette);
			}
		}

		/// <summary>
		/// Maps the effect on the screen (<see cref="HitFxScreenMap"/>): its horizontal billboards take the flat map,
		/// the rest the standing one. A pack's sequence draws with its own renderers and is left as it is.
		/// </summary>
		internal void SetScreenMap(in HitFxScreenMap map)
		{
			if (Sequence != null || _renderers == null || map.Equals(_screenMap)) return;
			_screenMap = map;
			_palette ??= new MaterialPropertyBlock();
			foreach (var renderer in _renderers)
			{
				if (renderer == null) continue;
				bool flat = renderer.renderMode == ParticleSystemRenderMode.HorizontalBillboard;
				renderer.GetPropertyBlock(_palette);
				_palette.SetVector(_mapXProperty, flat ? map.FlatX : map.StandingX);
				_palette.SetVector(_mapYProperty, flat ? map.FlatY : map.StandingY);
				_palette.SetVector(_mapWProperty, flat ? map.FlatW : map.StandingW);
				renderer.SetPropertyBlock(_palette);
			}
		}

		internal void ReleaseHold()
		{
			if (Sequence != null)
			{
				Sequence.Release();
				if (!Sequence.Active) enabled = false;
			}
			else
			{
				Stop();
			}
		}

		public void Stop()
		{
			if (Sequence != null)
			{
				Sequence.Stop();
				enabled = false;
				return;
			}
			if (_particleSystems != null)
			{
				for (int i = 0; i < _particleSystems.Length; i++)
				{
					_particleSystems[i]?.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
				}
			}

			SetRenderersEnabled(false);
			_isPlayInternal = false;
			enabled = false;
		}

		private void SetRenderersEnabled(bool isEnabled)
		{
			if (_renderersEnabled == isEnabled || _activeRenderers == null) return;
			_renderersEnabled = isEnabled;
			for (int i = 0; i < _activeRenderers.Length; i++)
			{
				if (_activeRenderers[i] != null) _activeRenderers[i].enabled = isEnabled;
			}
		}

		public ParticleSystemController()
		{
		}
	}
}
