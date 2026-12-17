using System;
using System.Collections.Generic;
using OpenSekai.Shared.Diagnostics;
using Sekai.Live;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sekai
{
	public class NoteLineView : MonoBehaviour
	{
		private struct TwoPoint
		{
			public Vector2 Left;

			public Vector2 Right;
		}

		private struct Setting
		{
			public float CurrentViewProgress;
			public float Alpha;

			public TwoPoint LanePosition;

			public float LineProgress { get; set; }
		}

		private sealed class LayerBatch
		{
			public Mesh Mesh;
			public MeshRenderer Renderer;
		}

		private const int T_COUNT = 3;
		private const int DEFAULT_SPLIT_MESH_COUNT = 100;
		private const int TRAPEZOID_VERTEX_COUNT = 8;
		private const int TRAPEZOID_INDEX_COUNT = 18;
		private const int DEFAULT_LIST_CAPACITY = 64;

		private static readonly Color _pressColor = Color.white;
		private static readonly Color _releaseColor = new Color(0.60000002f, 0.70664f, 0.65332f, 1f);
		private const int FULL_DETAIL_BARS = 96;
		private const int MIN_DETAIL = 16;
		// Windows benefits on large batches. Android's measured P95 favors inline execution.
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
		private const int DEFAULT_PARALLEL_STRIPS = 4096;
#else
		private const int DEFAULT_PARALLEL_STRIPS = int.MaxValue;
#endif
		internal int ParallelStripThreshold { get; set; } = DEFAULT_PARALLEL_STRIPS;
		private static readonly ProfilerMarker _waitForVertices = new("OpenSekai.NoteLine.WaitForVertices");
		private NativeList<NoteLineMeshJob.Strip> _strips;
		private NativeArray<NoteLineMeshJob.Vertices> _output;
		private JobHandle _buildHandle;
		private LayerBatch _pendingBatch;
		private int _splitMeshCount;
		private int _meshCapacity;
		private readonly LayerBatch[] _batches = new LayerBatch[4];
		private Camera _viewCamera;
		private bool _guideView;
		private Vector2 _skinScale = Vector2.one, _skinOffset;
		private bool _hasViewport;
		private Vector3 _viewportBottomLeft, _viewportTopLeft, _viewportBottomRight, _viewportTopRight;
		private int[] _triangles;
		private List<NoteBase> _longNotes = new List<NoteBase>(DEFAULT_LIST_CAPACITY);

		/// <summary>How many bars the draw list holds; a bar must be in it exactly once.</summary>
		internal int BarCount => _longNotes?.Count ?? 0;
		private Vector2 _statusValue;
		private Setting[] _meshSettingBuffer;

		public Material Material { get; private set; }

		public void Setup(LiveBundleBuildData _bundleBuildData, string textureName, float alpha, bool isCustomMusicScore = false,
			Camera viewCamera = null, bool guide = false, LiveNoteSkin skin = null)
		{
			_splitMeshCount = DEFAULT_SPLIT_MESH_COUNT;
			_viewCamera = viewCamera;
			_guideView = guide;

			Material source = ResourceCatalog.LongNoteLineMaterial.Load();
			Material = source != null ? new Material(source) : new Material(Shader.Find("Sprites/Default"));
			Texture texture = AssetBundleUtility.LoadAsset<Texture>(LiveConfig.NoteBundleName, textureName);
			if (texture != null)
			{
				Material.mainTexture = texture;
			}

			skin?.BindLine(guide ? "notes.line.guide" : "notes.line.long", Material, out _skinScale, out _skinOffset);
			Material.color = new Color(1f, 1f, 1f, alpha);

			_longNotes = new List<NoteBase>(DEFAULT_LIST_CAPACITY);
			_strips = new NativeList<NoteLineMeshJob.Strip>(DEFAULT_LIST_CAPACITY, Allocator.Persistent);

			_batches[(int)NextRushConnectorLayer.Top] = CreateBatch(gameObject);
			_meshSettingBuffer = new Setting[_splitMeshCount + 10];
		}

		private LayerBatch CreateBatch(GameObject host)
		{
			var mesh = new Mesh { name = host.name + "Mesh" };
			mesh.MarkDynamic();
			host.AddComponent<MeshFilter>().sharedMesh = mesh;
			var renderer = host.AddComponent<MeshRenderer>();
			renderer.sharedMaterial = Material;
			renderer.enabled = false;
			return new LayerBatch { Mesh = mesh, Renderer = renderer };
		}

		private void EnsureMeshCapacity(int required)
		{
			if (required <= _meshCapacity) return;

			// Dense Guide layers can exceed the initial capacity. Reuse the grown buffers next frame.
			int capacity = Mathf.Max(required, _meshCapacity * 2);
			if (_output.IsCreated) _output.Dispose();
			_output = new NativeArray<NoteLineMeshJob.Vertices>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
			Array.Resize(ref _triangles, capacity * TRAPEZOID_INDEX_COUNT);

			for (int meshIndex = _meshCapacity; meshIndex < capacity; meshIndex++)
			{
				int vertexBase = TRAPEZOID_VERTEX_COUNT * meshIndex;
				int triangleBase = TRAPEZOID_INDEX_COUNT * meshIndex;
				for (int t = 0; t < T_COUNT; t++)
				{
					int quadVertex = vertexBase + t * 2;
					int quadIndex = triangleBase + t * 6;
					_triangles[quadIndex] = quadVertex;
					_triangles[quadIndex + 1] = quadVertex + 1;
					_triangles[quadIndex + 2] = quadVertex + 2;
					_triangles[quadIndex + 3] = quadVertex + 1;
					_triangles[quadIndex + 4] = quadVertex + 3;
					_triangles[quadIndex + 5] = quadVertex + 2;
				}
			}
			_meshCapacity = capacity;
		}

		/// <summary>
		/// Puts a bar in the draw list, once. The scan asks for the same note every frame while it is
		/// inside its preload margin (a spawn request has to be repeatable), and a bar whose category has
		/// no note pool - a friction-hide bar, a guide bar - never reaches the dictionary the manager uses
		/// to remember it. Adding it again then stacks an identical mesh on top of it: the bar looks
		/// brighter, and the mesh budget it eats is what made the live stutter.
		/// </summary>
		public void Add(LongNote note)
		{
			if (note != null && !_longNotes.Contains(note))
			{
				_longNotes.Add(note);
			}
		}

		public void Remove(LongNote note)
		{
			if (note != null && note.NativeConnectorDisplayEnd > double.NegativeInfinity) return;
			if (note != null && _longNotes != null && _longNotes.Remove(note))
			{
				if (LiveTrace.IsOn(LiveTraceCategory.Pool))
				{
					LiveTrace.Write(LiveTraceCategory.Pool, "remove barT=" + note.MusicScoreInfo.time.ToString("F3") + " state=" + note.State + " result=" + note.Result);
				}
			}
		}

		public void Add(GuideNote note)
		{
			if (note != null && !_longNotes.Contains(note))
			{
				_longNotes.Add(note);
			}
		}

		public void Remove(GuideNote note)
		{
			Remove((LongNote)note);
		}

		public void Clear()
		{
			CompleteMesh();
			_longNotes?.Clear();
			foreach (var batch in _batches)
			{
				if (batch == null) continue;
				batch.Renderer.enabled = false;
				batch.Mesh.Clear();
			}
		}

		public void Excute(float time)
		{
			PrepareMesh(time);
			CompleteMesh();
		}

		internal void PrepareMesh(float time)
		{
			if (_batches[(int)NextRushConnectorLayer.Top] == null || _longNotes == null)
			{
				return;
			}

			// A restarted chart replays the same note objects through the pools. Anything that was
			// finished before the restart must not stay in this list: a stale bar at the front makes
			// every mesh of the new run collapse, so the bodies simply do not draw.
			int layers = 0;
			bool native = false;
			for (int i = _longNotes.Count - 1; i >= 0; i--)
			{
				NoteBase note = _longNotes[i];
				if (note == null)
				{
					_longNotes.RemoveAt(i);
					continue;
				}

				if (note.State != NoteState.Done
					|| note is LongNote bar && (time < bar.NativeConnectorDisplayEnd || bar.KeepsBarVisual(time)))
				{
					native |= note.NativeScroll != null;
					layers |= LayerMaskFor(note);
					continue;
				}

				if (LiveTrace.IsOn(LiveTraceCategory.Pool))
				{
					LiveTrace.Write(LiveTraceCategory.Pool, "drop time=" + time.ToString("F3") + " barT=" + note.MusicScoreInfo.time.ToString("F3") + " state=" + note.State + " result=" + note.Result + " offset=" + note.offsetTime.ToString("F3"));
				}

				_longNotes.RemoveAt(i);
			}

			_hasViewport = false;
			for (int layer = 0; layer < _batches.Length; layer++)
			{
				int layerBit = 1 << layer;
				if ((layers & layerBit) != 0)
				{
					CompleteMesh();
					_strips.Clear();
					_splitMeshCount = DetailForLayer(time, (NextRushConnectorLayer)layer);
					foreach (var note in _longNotes)
						if ((LayerMaskFor(note) & layerBit) != 0)
							NextExecute(note, time, (NextRushConnectorLayer)layer);
					BuildMesh((NextRushConnectorLayer)layer, native);
				}
				else Hide(_batches[layer]);
			}
		}

		private int LayerMaskFor(NoteBase note) => note.NativeScroll == null ? 1
			: (note as LongNote)?.NativeConnectorLayers(_guideView) ?? 0;

		// Preloaded and hidden bars must not reduce the quality of a sparse passage.
		private int DetailForLayer(float time, NextRushConnectorLayer layer)
		{
			if (_longNotes.Count <= FULL_DETAIL_BARS) return DEFAULT_SPLIT_MESH_COUNT;
			int visible = 0;
			const int BUDGET = FULL_DETAIL_BARS * DEFAULT_SPLIT_MESH_COUNT;
			foreach (var note in _longNotes)
			{
				if ((LayerMaskFor(note) & (1 << (int)layer)) == 0 || !NextExecute(note, time, layer, true)) continue;
				if (++visible >= BUDGET / MIN_DETAIL) return MIN_DETAIL;
			}
			return visible <= FULL_DETAIL_BARS ? DEFAULT_SPLIT_MESH_COUNT : BUDGET / visible;
		}

		private bool NextExecute(INote baseNote, float time, NextRushConnectorLayer layer, bool probe = false)
		{
			LongNote bar = baseNote as LongNote;
			// Preloading the bar also registers its full mesh. A later node can already be
			// inside its own window while the head is still on an earlier pass of a reversal.
			if (bar != null && bar.NativeScroll == null && time < bar.ScrollApproachStart)
			{
				return false;
			}

			List<INote> viewNotes = bar != null ? bar.LineNoteList : baseNote?.ViewNoteList;
			if (viewNotes == null || viewNotes.Count < 2)
			{
				return false;
			}

			INote startNote = bar != null ? bar : viewNotes[0];
			INote tail = bar?.ChildNote;
			for (int i = 1; i < viewNotes.Count; i++)
			{
				INote endNote = viewNotes[i];
				if (endNote == null)
				{
					continue;
				}

				bool isTail = ReferenceEquals(endNote, tail);
				if (!isTail && endNote.IsSkip)
				{
					continue;
				}

				var segment = (startNote as NoteBase)?.NativeConnector;
				if (segment == null || (segment.Layer == layer && segment.IsGuide == _guideView))
				{
					if (segment?.FullScreen == true)
					{
						if (DrawFullScreen(time, bar, (NoteBase)startNote, (NoteBase)endNote, segment, probe) && probe) return true;
					}
					else
					{
						int centerPosition = GetCenterPosition(time, startNote, endNote, isTail, probe);
						if (probe && centerPosition >= 2) return true;
						if (!probe && centerPosition < 2 && LiveTrace.IsOn(LiveTraceCategory.View))
							LiveTrace.Write(LiveTraceCategory.View, "mesh time=" + time.ToString("F3") + " startT=" + startNote.MusicScoreInfo.time.ToString("F3") + " endT=" + endNote.MusicScoreInfo.time.ToString("F3") + " centerPos=" + centerPosition + " meshCount=" + _strips.Length);
						if (centerPosition >= 2)
							MeshCreate(time, baseNote, centerPosition, segment);
					}
				}

				startNote = endNote;
				if (isTail)
				{
					break;
				}
			}
			return false;
		}

		private Color SetSegmentStyle(float time, INote baseNote, NextRushConnectorSegment segment)
		{
			SetStatusValue(time, baseNote);
			Color color = GetNoteColor(baseNote);
			if (segment != null)
			{
				_statusValue.y = segment.IsCritical ? 0.025f : 0.525f;
				if (segment.IsGuide) color = segment.GuideColor();
				else if (segment.HasColor) color *= segment.StyleColor();
				if (segment.TracksDamageContact && baseNote is GuideNote damage
					&& (!damage.DamageContact || damage.State == NoteState.Done))
					color *= _releaseColor;
			}
			return color;
		}

		private void MeshCreate(float time, INote baseNote, int meshDataCount, NextRushConnectorSegment segment)
		{
			Color color = SetSegmentStyle(time, baseNote, segment);
			bool solidGuide = segment?.IsGuide == true;
			float textureMode = solidGuide ? -1f : 0f;
			if (_skinScale != Vector2.one || _skinOffset != Vector2.zero)
			{
				for (int i = 0; i < meshDataCount; i++)
				{
					ref var sample = ref _meshSettingBuffer[i];
					var left = sample.LanePosition.Left;
					var right = sample.LanePosition.Right;
					var center = (left + right) * .5f;
					var half = (right - left) * (.5f * _skinScale.x);
					float judgeY = LiveConfig.JudgmentPositions[0].y;
					center.y = judgeY + (center.y - judgeY) * _skinScale.y;
					center += _skinOffset * sample.CurrentViewProgress;
					sample.LanePosition = new TwoPoint { Left = center - half, Right = center + half };
				}
			}
			var bottom = StripRow(_meshSettingBuffer[0], segment != null);
			for (int i = 1; i < meshDataCount; i++)
			{
				var top = StripRow(_meshSettingBuffer[i], segment != null);
				_strips.Add(new NoteLineMeshJob.Strip { Bottom = bottom, Top = top, Color = color, Status = _statusValue, Mode = textureMode });
				bottom = top;
			}
		}

		private NoteLineMeshJob.Row StripRow(Setting sample, bool hasAlpha) => new()
		{
			Left = sample.LanePosition.Left, Right = sample.LanePosition.Right,
			OuterLeftX = sample.LanePosition.Left.x - sample.CurrentViewProgress * (0.4f * _skinScale.x),
			OuterRightX = sample.LanePosition.Right.x + sample.CurrentViewProgress * (0.4f * _skinScale.x),
			Progress = sample.LineProgress, Alpha = hasAlpha ? sample.Alpha : 1f
		};

		private bool DrawFullScreen(float time, LongNote bar, NoteBase start, NoteBase end, NextRushConnectorSegment segment, bool probe)
		{
			if (_viewCamera == null
				|| bar?.TailNote is { HasJudgment: true, State: NoteState.Done }
				|| !segment.TryFullScreenAlpha(time, start.NativeTarget.Time, end.NativeTarget.Time, out float alpha)
				|| segment.IsHidden(time, start.NativeScroll.SampleFrame(time).Hidden)) return false;
			if (probe) return true;
			if (!_hasViewport)
			{
				float depth = _viewCamera.WorldToViewportPoint(transform.position).z;
				depth = Mathf.Clamp(depth, _viewCamera.nearClipPlane + 0.01f, _viewCamera.farClipPlane - 0.01f);
				_viewportBottomLeft = ViewportPoint(0, 0, depth);
				_viewportTopLeft = ViewportPoint(0, 1, depth);
				_viewportBottomRight = ViewportPoint(1, 0, depth);
				_viewportTopRight = ViewportPoint(1, 1, depth);
				_hasViewport = true;
			}

			Color color = SetSegmentStyle(time, bar, segment);
			color.a *= alpha;
			float textureMode = segment.IsGuide ? 2f : 1f;
			var center = (_viewportBottomLeft + _viewportTopRight) * .5f;
			Vector3 Place(Vector3 point) => _skinOffset == Vector2.zero && _skinScale == Vector2.one ? point
				: center + Vector3.Scale(point - center, new Vector3(_skinScale.x, _skinScale.y, 1)) + (Vector3)_skinOffset;
			_strips.Add(new NoteLineMeshJob.Strip
			{
				Bottom = new NoteLineMeshJob.Row { Left = Place(_viewportBottomLeft), Right = Place(_viewportBottomRight), Alpha = 1 },
				Top = new NoteLineMeshJob.Row { Left = Place(_viewportTopLeft), Right = Place(_viewportTopRight), Alpha = 1 },
				Color = color, Status = _statusValue, Mode = textureMode
			});
			return true;
		}

		private Vector3 ViewportPoint(float x, float y, float depth) =>
			transform.InverseTransformPoint(_viewCamera.ViewportToWorldPoint(new Vector3(x, y, depth)));

		/// <summary>
		/// 获取note的实际渲染颜色
		/// 优先使用自定义颜色（guideColor），否则使用默认类型颜色
		/// </summary>
		private Color GetNoteColor(INote baseNote)
		{
			if (baseNote is LongNote && baseNote.State == NoteState.Last && LiveTrace.Enabled && LiveTrace.HighlightLast)
			{
				return Color.red;
			}

			// 默认颜色基于状态
			Color defaultColor = baseNote != null && baseNote.ShowsAsReleased ? _releaseColor : _pressColor;

			// 检查是否为Guide相关类型
			if (baseNote == null)
			{
				return defaultColor;
			}

			// 检查是否为Guide类型（Guide, GuideEnd, GuideHidden）
			if (baseNote.Category != NoteCategory.Guide &&
				baseNote.Category != NoteCategory.GuideEnd &&
				baseNote.Category != NoteCategory.GuideHidden)
			{
				return defaultColor;
			}

			// 尝试获取自定义颜色
			if (baseNote is LongNote longNote)
			{
				string guideColor = longNote.guideColor;
				if (!string.IsNullOrEmpty(guideColor))
				{
					if (UnityEngine.ColorUtility.TryParseHtmlString(guideColor, out Color customColor))
					{
						return customColor;
					}
				}
			}

			return defaultColor;
		}

		private void SetStatusValue(float time, INote baseNote)
		{
			float animationRate = 0f;
			if (baseNote != null && baseNote.State > NoteState.InputBegan)
			{
				float phase = (time - baseNote.MusicScoreInfo.time) * Mathf.PI * 2f;
				animationRate = 0.5f - Mathf.Cos(phase * 2f) * 0.5f;
			}

			_statusValue.x = animationRate;
			_statusValue.y = baseNote != null && baseNote.Type == NoteType.Critical ? 0.025f : 0.525f;
		}

		private int GetCenterPosition(float time, INote startNote, INote endNote, bool isTail, bool probe)
		{
			if (startNote is not NoteBase startNoteBase || endNote is not NoteBase endNoteBase)
			{
				return 0;
			}
			if (startNoteBase.NativeScroll != null && endNoteBase.NativeScroll != null)
				return SampleNativeSegment(time, startNoteBase, endNoteBase, probe);

			// A reversal can leave an interior key outside the update window too.
			// Sample both ends on the same clock even when a key stopped ticking.
			float startOffset = startNoteBase.CalcViewOffset?.Invoke(startNoteBase, time)
				?? startNoteBase.CalcTimeOffset(startNoteBase);
			float endOffset = endNoteBase.CalcViewOffset?.Invoke(endNoteBase, time)
				?? (isTail ? endNoteBase.CalcTimeOffset(endNoteBase)
					: OpenSekai.Shared.Live.NoteLineProgress.SampleOffset(endNoteBase));
			float duration = endNote.MusicScoreInfo.time - startNote.MusicScoreInfo.time;
			if (Mathf.Approximately(startOffset, 0f) || Mathf.Approximately(endOffset, 0f) || Mathf.Approximately(duration, 0f))
			{
				if (!probe && LiveTrace.IsOn(LiveTraceCategory.View))
				{
					LiveTrace.Write(LiveTraceCategory.View, "noLine time=" + time.ToString("F3") + " startT=" + startNote.MusicScoreInfo.time.ToString("F3") + " endT=" + endNote.MusicScoreInfo.time.ToString("F3") + " startOffset=" + startOffset.ToString("F4") + " endOffset=" + endOffset.ToString("F4") + " duration=" + duration.ToString("F3"));
				}

				return 0;
			}

			// The body always ends on the judgement line. Only the head key may travel past it, and
			// that decision belongs to the bar's own view, not to the mesh: an unclamped start here
			// both drags the body below the line and inflates the split count past the buffer, which
			// leaves the piece just before the tail key undrawn.
			float startProgress = OpenSekai.Shared.Live.NoteLineProgress.Body(startOffset, time, startNote.MusicScoreInfo.time);
			float endProgress = OpenSekai.Shared.Live.NoteLineProgress.Body(endOffset, time, endNote.MusicScoreInfo.time);
			float progressRange = startProgress - endProgress;
			if (probe) return progressRange > 0 ? 2 : 0;
			int detail = startNote.LineType == NoteLineType.Linear ? _splitMeshCount : Mathf.Max(32, _splitMeshCount);
			int splitCount = Mathf.CeilToInt(progressRange * detail);
			if (splitCount < 0)
			{
				return splitCount + 1;
			}

			List<INote> viewNotes = startNote.ParentNote is LongNote bar ? bar.LineNoteList : startNote.ViewNoteList;
			int viewIndex = viewNotes != null ? Mathf.Max(0, viewNotes.IndexOf(startNote)) : 0;
			int viewLastIndex = Mathf.Max(1, (viewNotes?.Count ?? 2) - 1);
			float startCenterLane = (startNote.DefaultLeftLane + startNote.DefaultRightLane) * 0.5f;
			float endCenterLane = (endNote.DefaultLeftLane + endNote.DefaultRightLane) * 0.5f;
			float startWidth = startNote.DefaultRightLane - startNote.DefaultLeftLane;
			float endWidth = endNote.DefaultRightLane - endNote.DefaultLeftLane;
			float startLineProgress = 1f - Mathf.Clamp01((endNote.MusicScoreInfo.time - time) / duration);
			float endLineProgress = 1f - Mathf.Clamp01((endNote.MusicScoreInfo.time - time - endOffset) / duration);

			int sampleCount = splitCount + 1;
			for (int i = 0; i < sampleCount && i < _meshSettingBuffer.Length; i++)
			{
				float rate = splitCount <= 0 ? 0f : (float)i / splitCount;
				float lineProgress = Mathf.Min(Mathf.Lerp(startLineProgress, endLineProgress, rate), endLineProgress);
				float centerProgress = LiveConfig.GetNoteLineCenterProgress(lineProgress, startNote);
				float rawProgress = Mathf.Lerp(startProgress, endProgress, rate);
				float viewProgress = OpenSekai.Shared.Live.NoteLineProgress.View(rawProgress);
				float centerLane = Mathf.Lerp(startCenterLane, endCenterLane, centerProgress);
				float width = Mathf.Lerp(startWidth, endWidth, centerProgress);
				Vector2 lanePosition = GetLanePosition(centerLane);
				// 根据流速正负选择不同的 spawnPosition（startNote 可能是 LongNote 本身，也可能是子音符）
				bool isNegativeSpeed = startNoteBase.IsNegativeSpeed
					|| (startNote.ParentNote is NoteBase parentNote && parentNote.IsNegativeSpeed);
				Vector2 effectiveSpawnPos = isNegativeSpeed
					? 2f * lanePosition - LiveConfig.SpawnPosition // 关于判定线对称的下方起点
					: LiveConfig.SpawnPosition;
				float clampedViewProgress = isNegativeSpeed ? Mathf.Min(viewProgress, 1f) : viewProgress;
				Vector2 viewPosition = LiveUtility.EarlyVec2Lerp(effectiveSpawnPos, lanePosition, clampedViewProgress);
				float halfWidth = viewProgress * (((width + 1f) * LiveConfig.widthX) - 0.1f) * 0.5f;

				_meshSettingBuffer[i] = new Setting
				{
					CurrentViewProgress = viewProgress,
					LanePosition = new TwoPoint
					{
						Left = new Vector2(viewPosition.x - halfWidth, viewPosition.y),
						Right = new Vector2(viewPosition.x + halfWidth, viewPosition.y)
					},
					LineProgress = (lineProgress + viewIndex) / viewLastIndex
				};
			}

			return Mathf.Min(sampleCount, _meshSettingBuffer.Length);
		}

		private int SampleNativeSegment(double now, NoteBase start, NoteBase end, bool probe)
		{
			var segment = start.NativeConnector;
			if (segment != null && segment.StartAlpha == 0 && segment.EndAlpha == 0) return 0;
			var owner = start as LongNote ?? start.ParentNote as LongNote;
			if (segment?.ThroughJudgeLine == true
				&& owner?.TailNote is { HasJudgment: true, State: NoteState.Done }) return 0;
			double a = start.NativeViewProgress(now, out bool hidden);
			double b = end.NativeViewProgress(now, out _);
			if ((segment?.IsHidden(now, hidden) ?? hidden)
				|| !NextRushConnectorSegment.TryClip(segment, now, start.NativeTarget.Time, end.NativeTarget.Time,
					ref a, ref b, out double first, out double last)) return 0;
			if (probe) return 2;
			// The mesh's winding expects the first cross section closest to the judge line.
			if (a < b)
			{
				(a, b) = (b, a);
				(first, last) = (last, first);
			}
			int minSplits = 1;
			if (segment != null && a != b)
			{
				// Keep sampling over the curve even when endpoint motion compresses its screen height.
				int samples = segment.Ease >= 30 && segment.Ease <= 37
					? Mathf.Max(4, Mathf.CeilToInt(32 * (float)Math.Abs(last - first))) : segment.Ease != 1 ? 4 : 1;
				minSplits = samples;
			}
			int splits = Mathf.Clamp(Mathf.CeilToInt((float)(a - b) * _splitMeshCount), minSplits, Mathf.Max(minSplits, _splitMeshCount));
			List<INote> viewNotes = start.ParentNote is LongNote bar ? bar.LineNoteList : start.ViewNoteList;
			int index = viewNotes != null ? Mathf.Max(0, viewNotes.IndexOf(start)) : 0;
			int segmentCount = Mathf.Max(1, (viewNotes?.Count ?? 2) - 1);
			float stepBoundary = segment?.StepBoundary ?? float.NaN;
			bool step = stepBoundary >= 0f && stepBoundary <= 1f;
			int written = 0;
			for (int i = 0; i <= splits; i++)
			{
				float fraction = (float)i / splits;
				float along = Mathf.Lerp((float)first, (float)last, fraction);
				if (step && i > 0)
				{
					float previous = Mathf.Lerp((float)first, (float)last, (float)(i - 1) / splits);
					bool forward = first < last;
					if (forward ? previous < stepBoundary && along >= stepBoundary
						: previous > stepBoundary && along <= stepBoundary)
					{
						float jump = (float)((stepBoundary - first) / (last - first));
						// Equal heights leave no mesh between the two sides of the jump.
						Write(jump, stepBoundary, forward ? 0f : 1f);
						Write(jump, stepBoundary, forward ? 1f : 0f);
						if (along == stepBoundary) continue;
					}
				}
				float eased = step && along == stepBoundary ? (last < stepBoundary ? 0f : 1f)
					: segment?.Interpolate(along) ?? along;
				Write(fraction, along, eased);
			}
			return written;

			void Write(float fraction, float along, float eased)
			{
				float progress = OpenSekai.Shared.Live.NoteLineProgress.View(Mathf.Lerp((float)a, (float)b, fraction));
				float left = Mathf.LerpUnclamped(start.NativeLeft, end.NativeLeft, eased);
				float right = Mathf.LerpUnclamped(start.NativeRight, end.NativeRight, eased);
				Vector2 center = LiveUtility.EarlyVec2Lerp(LiveConfig.SpawnPosition, LiveConfig.NativeLanePosition((left + right) / 2), progress);
				float inset = segment?.IsGuide == true ? 0f : 0.1f;
				float halfWidth = progress * Mathf.Max(0, (right - left + 1) * LiveConfig.widthX - inset) / 2;
				_meshSettingBuffer[written++] = new Setting
				{
					CurrentViewProgress = progress,
					Alpha = segment == null ? 1 : Mathf.Lerp(segment.StartAlpha, segment.EndAlpha, along),
					LanePosition = new TwoPoint
					{
						Left = new Vector2(center.x - halfWidth, center.y),
						Right = new Vector2(center.x + halfWidth, center.y)
					},
					LineProgress = (index + along) / segmentCount
				};
			}
		}

		private static Vector2 GetLanePosition(float lane)
		{
			Vector2[] positions = LiveConfig.JudgmentPositions;
			if (positions == null || positions.Length == 0)
			{
				return Vector2.zero;
			}

			float clamped = Mathf.Clamp(lane, 0f, positions.Length - 1);
			int left = Mathf.Clamp(Mathf.FloorToInt(clamped), 0, positions.Length - 1);
			int right = Mathf.Clamp(Mathf.CeilToInt(clamped), 0, positions.Length - 1);
			return LiveUtility.EarlyVec2Lerp(positions[left], positions[right], clamped - left);
		}

		private static void Hide(LayerBatch batch)
		{
			if (batch == null || !batch.Renderer.enabled) return;
			batch.Renderer.enabled = false;
			batch.Mesh.Clear();
		}

		private void BuildMesh(NextRushConnectorLayer layer, bool native)
		{
			int index = (int)layer;
			var batch = _batches[index];
			int count = _strips.Length;
			if (count == 0)
			{
				Hide(batch);
				return;
			}

			if (batch == null)
			{
				var host = new GameObject(layer.ToString()) { layer = gameObject.layer };
				host.transform.SetParent(transform, false);
				_batches[index] = batch = CreateBatch(host);
			}
			batch.Renderer.sortingOrder = native ? ConnectorSortingOrder(layer) + (_guideView ? 1 : 0) : 0;
			EnsureMeshCapacity(count);
			var build = new NoteLineMeshJob { Input = _strips.AsArray(), Output = _output };
			if (count >= ParallelStripThreshold)
			{
				_buildHandle = build.Schedule(count, 64);
				JobHandle.ScheduleBatchedJobs();
			}
			else
				build.Run(count);
			_pendingBatch = batch;
		}

		internal void CompleteMesh()
		{
			var batch = _pendingBatch;
			if (batch == null) return;
			using (_waitForVertices.Auto()) _buildHandle.Complete();
			_pendingBatch = null;
			Mesh mesh = batch.Mesh;
			int count = _strips.Length;
			int vertices = count * TRAPEZOID_VERTEX_COUNT;
			if (vertices > ushort.MaxValue && mesh.indexFormat == IndexFormat.UInt16)
				mesh.indexFormat = IndexFormat.UInt32;
			bool resized = mesh.vertexCount != vertices;
			if (resized) mesh.SetVertexBufferParams(vertices, NoteLineMeshJob.Layout);
			var data = _output.Reinterpret<NoteLineMeshJob.Vertex>(UnsafeUtility.SizeOf<NoteLineMeshJob.Vertices>());
			mesh.SetVertexBufferData(data, 0, 0, vertices);
			if (resized) mesh.SetIndices(_triangles, 0, count * TRAPEZOID_INDEX_COUNT, MeshTopology.Triangles, 0);
			else mesh.SetSubMesh(0, mesh.GetSubMesh(0), MeshUpdateFlags.DontValidateIndices);
			// Raw vertex uploads leave the overall mesh bounds stale. Each layer has one submesh.
			mesh.bounds = mesh.GetSubMesh(0).bounds;
			batch.Renderer.enabled = true;
		}

		// The live stage lanes are sorted at -101 to -99, simultaneous lines at 0, and keys at 30/31.
		private static int ConnectorSortingOrder(NextRushConnectorLayer layer) => layer switch
		{
			NextRushConnectorLayer.Under => -104,
			NextRushConnectorLayer.Bottom => -10,
			NextRushConnectorLayer.Top => -8,
			NextRushConnectorLayer.Over => 40,
			_ => throw new ArgumentOutOfRangeException(nameof(layer))
		};

		private void OnDestroy()
		{
			_buildHandle.Complete();
			if (_strips.IsCreated) _strips.Dispose();
			if (_output.IsCreated) _output.Dispose();
			foreach (var batch in _batches)
				if (batch != null) DisposeRenderObject(batch.Mesh);
			DisposeRenderObject(Material);
		}

		private static void DisposeRenderObject(UnityEngine.Object value)
		{
			if (value == null) return;
			if (Application.isPlaying) Destroy(value);
			else DestroyImmediate(value);
		}
	}
}
