using OpenSekai.Shared.Diagnostics;
using Sekai.Core.Live;
using TMPro;
using UnityEngine;
using InputTouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Sekai.Live
{
	/// <summary>
	/// The developer option 「显示触摸点」: a dot where judging placed each finger, coloured by phase, with the
	/// judgment lane above it (UP above the accepted height, OUT past the outer lanes).
	///
	/// It draws the world position the router judged, in the live's world space and through the front
	/// camera, the path the notes take. A dot away from the finger therefore means judging reads the finger
	/// somewhere else; the menu's touch effect cannot show that, because it draws the raw screen position.
	/// Everything is built once: a frame with the overlay on allocates nothing.
	/// </summary>
	internal sealed class LiveTouchOverlay : MonoBehaviour, ILiveTouchObserver
	{
		private const int CAPACITY = 16;
		private const float FADE_SECONDS = 0.4f;
		private const float BEGAN_SECONDS = 0.15f;
		// A finger that sends nothing for this long (a pause, a focus loss) is treated as lifted.
		private const float STALE_SECONDS = 0.5f;
		private const float DOT_LANES = 0.7f;
		private const float LABEL_FONT_SIZE = 4f;
		private const int TEXTURE_SIZE = 64;
		private const int SORTING_ORDER = 32000;
		private const float ABOVE_KEY = -1000f;
		private const float OUTSIDE_KEY = -2000f;

		private static readonly Color _beganColor = new Color(0.3f, 1f, 0.45f);
		private static readonly Color _heldColor = new Color(0.3f, 0.85f, 1f);
		private static readonly Color _endedColor = new Color(1f, 0.72f, 0.25f);
		private static readonly Color _canceledColor = new Color(1f, 0.3f, 0.3f);
		private static Sprite _dotSprite;

		private readonly SpriteRenderer[] _dots = new SpriteRenderer[CAPACITY];
		private readonly TextMeshPro[] _labels = new TextMeshPro[CAPACITY];
		private readonly int[] _touchIds = new int[CAPACITY];
		private readonly bool[] _used = new bool[CAPACITY];
		private readonly InputTouchPhase[] _phases = new InputTouchPhase[CAPACITY];
		private readonly float[] _lastSeen = new float[CAPACITY];
		private readonly float[] _beganUntil = new float[CAPACITY];
		private readonly float[] _endedAt = new float[CAPACITY];
		private readonly float[] _shownLane = new float[CAPACITY];
		private Material _labelMaterial;
		private float _z;
		private Transform _stage;

		/// <summary>Test mode and the switch are both on.</summary>
		internal static bool IsRequested => LiveTrace.Enabled && LiveTrace.ShowTouches;

		/// <param name="liveRoot">The lanes' root: the dots take its layer and depth so the front camera draws them.</param>
		/// <param name="stage">The moved stage's node (LiveStageRoot), or null: the touches arrive on the stage's base
		/// place, and the dots go where that place is drawn, under the finger.</param>
		internal static LiveTouchOverlay Create(Transform parent, Transform liveRoot, Transform stage)
		{
			Transform reference = liveRoot != null ? liveRoot : parent;
			var go = new GameObject("Touch overlay") { layer = reference.gameObject.layer };
			go.transform.SetParent(parent, false);
			// The dots are placed in world units, so the root must not scale or turn them.
			go.transform.rotation = Quaternion.identity;
			Vector3 scale = parent.lossyScale;
			go.transform.localScale = new Vector3(Inverse(scale.x), Inverse(scale.y), Inverse(scale.z));

			var overlay = go.AddComponent<LiveTouchOverlay>();
			overlay._z = reference.position.z;
			overlay._stage = stage;
			overlay.Build(go.layer);
			LiveInputRouter.TouchObserver = overlay;
			return overlay;
		}

		private static float Inverse(float value) => Mathf.Approximately(value, 0f) ? 1f : 1f / value;

		private void Build(int layer)
		{
			SortingLayer[] layers = SortingLayer.layers;
			int sortingLayer = layers.Length > 0 ? layers[layers.Length - 1].id : 0;
			float diameter = LiveConfig.widthX * DOT_LANES;
			Sprite sprite = DotSprite();
			TMP_FontAsset font = ResourceCatalog.BoldBaseFont.Load();
			if (font != null)
			{
				_labelMaterial = new Material(font.material);
				_labelMaterial.EnableKeyword(ShaderUtilities.Keyword_Outline);
				_labelMaterial.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.25f);
				_labelMaterial.SetColor(ShaderUtilities.ID_OutlineColor, Color.black);
			}

			for (int i = 0; i < CAPACITY; i++)
			{
				var dot = new GameObject("Touch " + i, typeof(SpriteRenderer)) { layer = layer };
				dot.transform.SetParent(transform, false);
				dot.transform.localScale = Vector3.one * diameter;
				SpriteRenderer renderer = dot.GetComponent<SpriteRenderer>();
				renderer.sprite = sprite;
				renderer.sortingLayerID = sortingLayer;
				renderer.sortingOrder = SORTING_ORDER;
				_dots[i] = renderer;

				var labelObject = new GameObject("Lane", typeof(TextMeshPro)) { layer = layer };
				labelObject.transform.SetParent(dot.transform, false);
				labelObject.transform.localScale = Vector3.one / diameter;
				labelObject.transform.localPosition = new Vector3(0f, 0.95f, 0f);
				TextMeshPro label = labelObject.GetComponent<TextMeshPro>();
				if (font != null)
				{
					label.font = font;
					label.fontSharedMaterial = _labelMaterial;
				}
				label.fontSize = LABEL_FONT_SIZE;
				label.alignment = TextAlignmentOptions.Center;
				label.textWrappingMode = TextWrappingModes.NoWrap;
				label.overflowMode = TextOverflowModes.Overflow;
				label.rectTransform.sizeDelta = new Vector2(3f, 1f);
				label.sortingLayerID = sortingLayer;
				label.sortingOrder = SORTING_ORDER + 1;
				_labels[i] = label;

				dot.SetActive(false);
			}
		}

		/// <summary>A white disc, translucent inside, with a solid rim and centre so the exact point reads.</summary>
		private static Sprite DotSprite()
		{
			if (_dotSprite != null) return _dotSprite;

			var texture = new Texture2D(TEXTURE_SIZE, TEXTURE_SIZE, TextureFormat.RGBA32, false)
			{
				name = "Touch overlay dot",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp,
			};
			var pixels = new Color32[TEXTURE_SIZE * TEXTURE_SIZE];
			float center = (TEXTURE_SIZE - 1) * 0.5f;
			float outer = TEXTURE_SIZE * 0.5f - 0.5f;
			for (int y = 0; y < TEXTURE_SIZE; y++)
			{
				for (int x = 0; x < TEXTURE_SIZE; x++)
				{
					float distance = Mathf.Sqrt((x - center) * (x - center) + (y - center) * (y - center));
					float alpha = distance > outer ? 0f
						: distance > outer - 4f || distance < 3f ? 1f
						: 0.35f;
					pixels[y * TEXTURE_SIZE + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
				}
			}
			texture.SetPixels32(pixels);
			texture.Apply(false, true);
			// One world unit across; the dot's scale gives it its size.
			_dotSprite = Sprite.Create(texture, new Rect(0f, 0f, TEXTURE_SIZE, TEXTURE_SIZE),
				new Vector2(0.5f, 0.5f), TEXTURE_SIZE);
			_dotSprite.name = texture.name;
			return _dotSprite;
		}

		public void Observe(int touchId, Vector3 worldPosition, InputTouchPhase phase, float lane, bool aboveLine)
		{
			int slot = Find(touchId);
			if (slot < 0)
			{
				slot = Claim();
				if (slot < 0) return;
				_used[slot] = true;
				_touchIds[slot] = touchId;
				_beganUntil[slot] = 0f;
				_endedAt[slot] = -1f;
				_shownLane[slot] = float.NaN;
				_dots[slot].gameObject.SetActive(true);
			}

			float now = Time.unscaledTime;
			_lastSeen[slot] = now;
			_phases[slot] = phase;
			if (phase == InputTouchPhase.Began) _beganUntil[slot] = now + BEGAN_SECONDS;
			if (IsEndedOrCanceled(phase) && _endedAt[slot] < 0f) _endedAt[slot] = now;
			Vector3 point = new Vector3(worldPosition.x, worldPosition.y, 0f);
			if (_stage != null) point = _stage.TransformPoint(point);
			_dots[slot].transform.position = new Vector3(point.x, point.y, _z);
			ShowLane(slot, lane, aboveLine);
		}

		/// <summary>Hides every dot, for a retry or a pause.</summary>
		internal void Clear()
		{
			for (int i = 0; i < CAPACITY; i++)
			{
				if (_used[i]) Release(i);
			}
		}

		private void LateUpdate()
		{
			float now = Time.unscaledTime;
			for (int i = 0; i < CAPACITY; i++)
			{
				if (!_used[i]) continue;

				if (_endedAt[i] < 0f && now - _lastSeen[i] > STALE_SECONDS) _endedAt[i] = now;
				Color color = PhaseColor(i, now);
				if (_endedAt[i] >= 0f)
				{
					float alpha = 1f - (now - _endedAt[i]) / FADE_SECONDS;
					if (alpha <= 0f)
					{
						Release(i);
						continue;
					}
					color.a *= alpha;
				}

				_dots[i].color = color;
				_labels[i].color = color;
			}
		}

		private Color PhaseColor(int slot, float now)
		{
			switch (_phases[slot])
			{
				case InputTouchPhase.Canceled: return _canceledColor;
				case InputTouchPhase.Ended: return _endedColor;
				default: return now < _beganUntil[slot] ? _beganColor : _heldColor;
			}
		}

		private void ShowLane(int slot, float lane, bool aboveLine)
		{
			bool outside = float.IsNegativeInfinity(lane);
			float key = outside ? (aboveLine ? ABOVE_KEY : OUTSIDE_KEY) : Mathf.Round(lane * 10f) * 0.1f;
			if (key == _shownLane[slot]) return;

			_shownLane[slot] = key;
			TextMeshPro label = _labels[slot];
			if (!outside) label.SetText("{0:1}", lane);
			else label.SetText(aboveLine ? "UP" : "OUT");
		}

		private int Find(int touchId)
		{
			for (int i = 0; i < CAPACITY; i++)
			{
				if (_used[i] && _touchIds[i] == touchId) return i;
			}
			return -1;
		}

		/// <summary>A free slot, else the one whose finger lifted first.</summary>
		private int Claim()
		{
			int oldest = -1;
			for (int i = 0; i < CAPACITY; i++)
			{
				if (!_used[i]) return i;
				if (_endedAt[i] >= 0f && (oldest < 0 || _endedAt[i] < _endedAt[oldest])) oldest = i;
			}
			if (oldest >= 0) Release(oldest);
			return oldest;
		}

		private void Release(int slot)
		{
			_used[slot] = false;
			_dots[slot].gameObject.SetActive(false);
		}

		private static bool IsEndedOrCanceled(InputTouchPhase phase) =>
			phase == InputTouchPhase.Ended || phase == InputTouchPhase.Canceled;

		private void OnDestroy()
		{
			if (ReferenceEquals(LiveInputRouter.TouchObserver, this)) LiveInputRouter.TouchObserver = null;
			if (_labelMaterial == null) return;
			if (Application.isPlaying) Destroy(_labelMaterial);
			else DestroyImmediate(_labelMaterial);
		}
	}
}
