using System;
using System.Collections.Generic;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;
using Sekai.SUS;
using OpenSekai.Shared.Diagnostics;

namespace Sekai
{
	public class TapEffectView : MonoBehaviour
	{
		private struct NoteInfo
		{
			public NoteResult result;

			public NoteCategory category;

			public NoteType type;

			public NoteDirection direction;
			public int style;
			public bool native;

			public float laneStart;

			public float laneEnd;

			public double dspTime;

			public int noteId;
			public int? pairNoteId;
		}

		private static readonly int _laneCOUNT;

		private ParticleSystemController[] _tapLaneEffectList;

		private ParticleSystemController[] _defaultLaneEffectList;

		private ParticleSystemController[] _criticalLaneEffectList;

		private ParticleSystemController[] _flickLaneEffectList;

		private ParticleSystemController[] _criticalFlickLaneEffectList;

		private Dictionary<int, EffectPool> _auraPoolDict;

		private Dictionary<int, EffectPool> _genPoolDict;

		private Dictionary<NoteType, EffectPool> _flashPoolDict;

		private Dictionary<NoteType, EffectPool> _connectionPoolDict;

		private Dictionary<int, EffectPool> _frictionPoolDict;

		private Dictionary<int, string> _tapSEDict;

		// The sound category each half of a simultaneous pair played. Its partner with the same category
		// stays quiet: two identical hits on one frame only sum to about +6 dB (X-B1, as upstream did).
		private readonly Dictionary<int, string> _pairSounds = new Dictionary<int, string>();

		private BaseLiveController _controller;

		private NoteInfo _noteInfo;

		private int _lastFrame;

		private int[] _lastTapLanes;

		private LiveHitEffectSkin _skin;
		private string _effectBundle;
		private HitFxScreenMap _screenMap = HitFxScreenMap.Identity;
		private HitFxScreenMap _laneScreenMap = HitFxScreenMap.Identity;
		private bool _isEnableVibration;

		public void Setup(BaseLiveController liveBaseController, LiveHitEffectSkin skin = null)
		{
			foreach (var step in BuildEffects(liveBaseController, skin, LiveConfig.EffectBundleName)) { }
		}

		/// <summary>The prefabs <see cref="BuildEffects"/> loads.</summary>
		internal static IReadOnlyList<string> PrefabNames { get; } = new[]
		{
			LivePrefabDefine.FX_LANE_TAP,
			LivePrefabDefine.FX_LANE_DEFAULT,
			LivePrefabDefine.FX_LANE_CRITICAL,
			LivePrefabDefine.FX_LANE_DEFAULT_FLICK,
			LivePrefabDefine.FX_LANE_CRITICAL_FLICK,
			LivePrefabDefine.FX_NORMAL_PERFECT_AURA,
			LivePrefabDefine.FX_NORMAL_PERFECT_GEN,
			LivePrefabDefine.FX_NORMAL_GREAT_AURA,
			LivePrefabDefine.FX_NORMAL_GREAT_GEN,
			LivePrefabDefine.FX_NORMAL_GOOD_AURA,
			LivePrefabDefine.FX_NORMAL_GOOD_GEN,
			LivePrefabDefine.FX_CRITICAL_AURA,
			LivePrefabDefine.FX_CRITICAL_GEN,
			LivePrefabDefine.FX_FRICITION_AURA,
			LivePrefabDefine.FX_CRITICAL_FRICITION_AURA,
			LivePrefabDefine.FX_FLICK_AURA,
			LivePrefabDefine.FX_FLICK_GEN,
			LivePrefabDefine.FX_FLICK_FLASH,
			LivePrefabDefine.FX_CRITICAL_FLICK_AURA,
			LivePrefabDefine.FX_CRITICAL_FLICK_GEN,
			LivePrefabDefine.FX_CRITICAL_FLICK_FLASH,
			LivePrefabDefine.FX_LONG_AURA,
			LivePrefabDefine.FX_LONG_GEN,
			LivePrefabDefine.FX_CRITICAL_LONG_AURA,
			LivePrefabDefine.FX_CRITICAL_LONG_GEN,
			LivePrefabDefine.FX_CONNECT_AURA,
			LivePrefabDefine.FX_CRITICAL_CONNECT_AURA,
		};

		internal IEnumerable<object> BuildEffects(BaseLiveController liveBaseController, LiveHitEffectSkin skin, string effectBundle)
		{
			_effectBundle = effectBundle;
			_skin = skin;
			_isEnableVibration = liveBaseController?.Settings?.UseVibration ?? true;
			_tapLaneEffectList = new ParticleSystemController[_laneCOUNT];
			_defaultLaneEffectList = new ParticleSystemController[_laneCOUNT];
			_criticalLaneEffectList = new ParticleSystemController[_laneCOUNT];
			_flickLaneEffectList = new ParticleSystemController[_laneCOUNT];
			_criticalFlickLaneEffectList = new ParticleSystemController[_laneCOUNT];
			_controller = liveBaseController;

			for (int i = 0; i < _laneCOUNT; i++)
			{
				// A prefab per step: the first lane makes each of them for the first time.
				_tapLaneEffectList[i] = LoadTapEffect(LivePrefabDefine.FX_LANE_TAP);
				yield return null;
				_defaultLaneEffectList[i] = LoadTapEffect(LivePrefabDefine.FX_LANE_DEFAULT);
				yield return null;
				_criticalLaneEffectList[i] = LoadTapEffect(LivePrefabDefine.FX_LANE_CRITICAL);
				yield return null;
				_flickLaneEffectList[i] = LoadTapEffect(LivePrefabDefine.FX_LANE_DEFAULT_FLICK);
				yield return null;
				_criticalFlickLaneEffectList[i] = LoadTapEffect(LivePrefabDefine.FX_LANE_CRITICAL_FLICK);
				yield return null;
			}

			CreateTapEffect(LivePrefabDefine.FX_NORMAL_PERFECT_AURA, LivePrefabDefine.FX_NORMAL_PERFECT_GEN, NoteCategory.Normal, NoteType.Default, NoteResult.Perfect);
			yield return null;
			CreateTapEffect(LivePrefabDefine.FX_NORMAL_GREAT_AURA, LivePrefabDefine.FX_NORMAL_GREAT_GEN, NoteCategory.Normal, NoteType.Default, NoteResult.Great);
			yield return null;
			CreateTapEffect(LivePrefabDefine.FX_NORMAL_GOOD_AURA, LivePrefabDefine.FX_NORMAL_GOOD_GEN, NoteCategory.Normal, NoteType.Default, NoteResult.Good);
			yield return null;
			CreateTapEffect(LivePrefabDefine.FX_CRITICAL_AURA, LivePrefabDefine.FX_CRITICAL_GEN, NoteCategory.Normal, NoteType.Critical, NoteResult.Perfect);
			yield return null;
			CreateFrictionEffect(LivePrefabDefine.FX_FRICITION_AURA, NoteType.Default);
			yield return null;
			CreateFrictionEffect(LivePrefabDefine.FX_CRITICAL_FRICITION_AURA, NoteType.Critical);
			yield return null;
			CreateTapEffect(LivePrefabDefine.FX_FLICK_AURA, LivePrefabDefine.FX_FLICK_GEN, NoteCategory.Flick, NoteType.Default, NoteResult.Perfect);
			yield return null;
			_flashPoolDict[NoteType.Default] = CreateEffectPool(LivePrefabDefine.FX_FLICK_FLASH, 5);
			yield return null;
			CreateTapEffect(LivePrefabDefine.FX_CRITICAL_FLICK_AURA, LivePrefabDefine.FX_CRITICAL_FLICK_GEN, NoteCategory.Flick, NoteType.Critical, NoteResult.Perfect);
			yield return null;
			_flashPoolDict[NoteType.Critical] = CreateEffectPool(LivePrefabDefine.FX_CRITICAL_FLICK_FLASH, 5);
			yield return null;
			CreateTapEffect(LivePrefabDefine.FX_LONG_AURA, LivePrefabDefine.FX_LONG_GEN, NoteCategory.Long, NoteType.Default, NoteResult.Perfect);
			yield return null;
			CreateTapEffect(LivePrefabDefine.FX_CRITICAL_LONG_AURA, LivePrefabDefine.FX_CRITICAL_LONG_GEN, NoteCategory.Long, NoteType.Critical, NoteResult.Perfect);
			yield return null;
			_connectionPoolDict[NoteType.Default] = CreateEffectPool(LivePrefabDefine.FX_CONNECT_AURA, 5);
			yield return null;
			_connectionPoolDict[NoteType.Critical] = CreateEffectPool(LivePrefabDefine.FX_CRITICAL_CONNECT_AURA, 5);
			yield return null;
			SetupSEDict();
		}

		public void Clear()
		{
			_lastFrame = 0;
			_pairSounds.Clear();
		}

		public void Dispose() => Clear();

		internal void SetupSEDict()
		{
			_tapSEDict = new Dictionary<int, string>
			{
				[GetTapSeKey(NoteCategory.Normal, NoteType.Default)] = LiveSoundDefine.SE_LIVE_PERFECT,
				[GetTapSeKey(NoteCategory.Normal, NoteType.Critical)] = LiveSoundDefine.SE_LIVE_CRITICAL,
				[GetTapSeKey(NoteCategory.Long, NoteType.Default)] = LiveSoundDefine.SE_LIVE_PERFECT,
				[GetTapSeKey(NoteCategory.Long, NoteType.Critical)] = LiveSoundDefine.SE_LIVE_PERFECT,
				[GetTapSeKey(NoteCategory.Connection, NoteType.Default)] = LiveSoundDefine.SE_LIVE_CONNECT,
				[GetTapSeKey(NoteCategory.Connection, NoteType.Critical)] = LiveSoundDefine.SE_LIVE_CONNECT_CRITICAL,
				[GetTapSeKey(NoteCategory.Flick, NoteType.Default)] = LiveSoundDefine.SE_LIVE_FLICK,
				[GetTapSeKey(NoteCategory.Flick, NoteType.Critical)] = LiveSoundDefine.SE_LIVE_FLICK_CRITICAL,
				[GetTapSeKey(NoteCategory.Friction, NoteType.Default)] = LiveSoundDefine.SE_LIVE_FRICTION,
				[GetTapSeKey(NoteCategory.Friction, NoteType.Critical)] = LiveSoundDefine.SE_LIVE_FRICTION_CRITICAL,
				[GetTapSeKey(NoteCategory.FrictionLong, NoteType.Default)] = LiveSoundDefine.SE_LIVE_FRICTION,
				[GetTapSeKey(NoteCategory.FrictionLong, NoteType.Critical)] = LiveSoundDefine.SE_LIVE_FRICTION_CRITICAL,
				[GetTapSeKey(NoteCategory.FrictionFlick, NoteType.Default)] = LiveSoundDefine.SE_LIVE_FLICK,
				[GetTapSeKey(NoteCategory.FrictionFlick, NoteType.Critical)] = LiveSoundDefine.SE_LIVE_FLICK_CRITICAL
			};
		}

		private void CreateTapEffect(string effectName, string genName, NoteCategory category, NoteType type, NoteResult result = NoteResult.Perfect)
		{
			int key = GetTapEffectKey(category, type, result);
			_auraPoolDict[key] = CreateEffectPool(effectName, 12);
			_genPoolDict[key] = CreateEffectPool(genName, 6);
		}

		private void CreateFrictionEffect(string effectName, NoteType type)
		{
			_frictionPoolDict[(int)type] = CreateEffectPool(effectName, 12);
		}

		private void TapLane(int lane)
		{
			ParticleSystemController[] list;
			if (_noteInfo.category == NoteCategory.Flick || _noteInfo.category == NoteCategory.FrictionFlick)
			{
				list = _noteInfo.type == NoteType.Critical ? _criticalFlickLaneEffectList : _flickLaneEffectList;
			}
			else
			{
				list = _noteInfo.type == NoteType.Critical ? _criticalLaneEffectList : _defaultLaneEffectList;
			}

			if (list == null || lane < 0 || lane >= list.Length || list[lane] == null)
			{
				return;
			}

			list[lane].Place(new Vector3(LiveUtility.CalcLaneTransformX(lane), 0f, 0f));
			FitLaneLight(list[lane]);
			list[lane].SetScreenMap(_laneScreenMap);
			list[lane].Play(_noteInfo.style);
		}

		/// <summary>
		/// A lane light's strip is a hard-edged tile that is lit across its whole width. At the prefab's 1.267 it is 1.075
		/// lanes across (measured at the judgement line and far up the stage). It is drawn this wide instead: a lane and a
		/// sliver, so its edges sit on the lane lines and neighbouring lights overlap without a seam.
		/// </summary>
		internal const float LANE_LIGHT_WIDTH = 1.267f / 1.075f * 1.02f;

		private static void FitLaneLight(ParticleSystemController controller) => controller.FitStripWidth(LANE_LIGHT_WIDTH);

		private void TapAura()
		{
			EffectPool pool = GetTapEffectPool(_auraPoolDict);
			if (pool == null)
			{
				return;
			}

			float width = _noteInfo.laneEnd - _noteInfo.laneStart + 1f;
			int count = Mathf.Min(Mathf.CeilToInt(width), LiveConfig.JudgmentPositions.Length);
			for (int i = 0; i < count; i++)
			{
				ParticleSystemController controller = pool.Spawn();
				if (controller == null)
				{
					continue;
				}

				float lane = _noteInfo.laneStart - 0.5f + (i + 0.5f) * width / count;
				controller.Place(new Vector3(LiveUtility.CalcLaneTransformX(lane), 0f, 0f));
				Play(controller);
			}
		}

		private void TapGen()
		{
			EffectPool pool = GetTapEffectPool(_genPoolDict);
			ParticleSystemController controller = pool?.Spawn();
			if (controller == null)
			{
				return;
			}

			controller.Place(new Vector3(LiveUtility.CalcLaneTransformX(GetLaneCenter()), 0f, 0f));
			Play(controller);
		}

		private void FlickSlash()
		{
			if (_flashPoolDict == null || !_flashPoolDict.TryGetValue(_noteInfo.type, out EffectPool pool))
			{
				return;
			}

			ParticleSystemController controller = pool.Spawn();
			if (controller == null)
			{
				return;
			}

			controller.Place(new Vector3(LiveUtility.CalcLaneTransformX(GetLaneCenter()), 0f, 0f));
			controller.transform.localScale = new Vector3(_noteInfo.laneEnd - _noteInfo.laneStart + 1f, 1f, 1f);
			float z = _noteInfo.direction switch
			{
				NoteDirection.Left => 15f,
				NoteDirection.Right => -15f,
				NoteDirection.Down => 180f,
				NoteDirection.DownLeft => 165f,
				NoteDirection.DownRight => 195f,
				_ => 0f
			};
			controller.transform.localEulerAngles = new Vector3(0f, 0f, z);
			Play(controller);
		}

		private void Play(ParticleSystemController controller)
		{
			controller.SetScreenMap(_screenMap);
			controller.Play(_noteInfo.style);
		}

		private void PlayEmptyLane(int lane)
		{
			if (_tapLaneEffectList == null || lane < 0 || lane >= _tapLaneEffectList.Length) return;
			ParticleSystemController controller = _tapLaneEffectList[lane];
			if (controller == null) return;
			controller.Place(new Vector3(LiveUtility.CalcLaneTransformX(lane), 0f, 0f));
			FitLaneLight(controller);
			controller.SetScreenMap(_screenMap);
			controller.Play();
		}

		private void PlayUnpickedEffect(int lane, ref LiveTouch touch)
		{
			PlayEmptyLane(lane);
			LatencyCapture.Record("empty_tap_feedback", touch.touchId, touch.fingerId, touch.phase,
				song: touch.musicTime);
			SoundManager.Instance.PlayIngameSEOneShot(LiveSoundDefine.SE_LIVE_TAP);
		}

		public void Unpicked(int lane, ref LiveTouch touch)
		{
			if (touch.phase != UnityEngine.InputSystem.TouchPhase.Began)
			{
				if (_lastFrame < Time.frameCount - 1)
				{
					return;
				}

				if (_lastTapLanes == null || touch.fingerId >= _lastTapLanes.Length)
				{
					_lastFrame = Time.frameCount;
					return;
				}

				if (_lastTapLanes[touch.fingerId] == lane)
				{
					_lastFrame = Time.frameCount;
					return;
				}
			}

			PlayUnpickedEffect(lane, ref touch);
			_lastFrame = Time.frameCount;
			if (_lastTapLanes != null && touch.fingerId >= 0 && touch.fingerId < _lastTapLanes.Length)
			{
				_lastTapLanes[touch.fingerId] = lane;
			}
		}

		public void Excute(INote note, Func<bool> checkPlayedHaptic, bool playInputFeedback = true)
		{
			if (!HasTapFeedback(note)) return;
			NoteResult result = note.Result;
			bool native = note is NoteBase { IsNextRush: true };
			bool missed = result is NoteResult.Miss or NoteResult.Bad;

			if (OpenSekai.Shared.Diagnostics.LiveTrace.IsOn(OpenSekai.Shared.Diagnostics.LiveTraceCategory.Tail))
			{
				OpenSekai.Shared.Diagnostics.LiveTrace.Write(
					OpenSekai.Shared.Diagnostics.LiveTraceCategory.Tail,
					"tapFx cat=" + note.Category + " type=" + note.Type + " res=" + result + " id=" + note.Id);
			}

			SetNoteInfo(note, native);
			if (!missed && (!native || _noteInfo.laneEnd - _noteInfo.laneStart + 1f > 0f)) PlayHitEffects();

			LatencyCapture.Record("note_effect", noteId: note.Id, result: result);
			if (playInputFeedback) PlayInputFeedback(checkPlayedHaptic);
			else if (!native && note is NoteBase { HasTimedTraceFeedback: true }) PlaySe();
		}

		/// <summary>
		/// A dynamic stage's hit (OpenSekai.NextSekai): the effects a note of <paramref name="category"/> and
		/// <paramref name="type"/> over lanes <paramref name="laneStart"/> to <paramref name="laneEnd"/> plays, carried
		/// by <paramref name="map"/> to where the stage put it. The engine plays its own sounds.
		/// </summary>
		internal void PlayDynamicHit(NoteCategory category, NoteType type, NoteDirection direction, NoteResult result,
			int style, float laneStart, float laneEnd, in HitFxScreenMap map, in HitFxScreenMap laneMap)
		{
			_noteInfo = new NoteInfo
			{
				result = result,
				category = category,
				type = type,
				direction = direction,
				style = style,
				native = true,
				laneStart = laneStart,
				laneEnd = laneEnd,
			};
			_screenMap = map;
			_laneScreenMap = laneMap;
			PlayHitEffects();
			_screenMap = HitFxScreenMap.Identity;
			_laneScreenMap = HitFxScreenMap.Identity;
		}

		/// <summary>A dynamic stage's tap on an empty lane, without the sound: the engine plays its own.</summary>
		internal void PlayDynamicEmptyLane(int lane, in HitFxScreenMap map)
		{
			_screenMap = map;
			PlayEmptyLane(lane);
			_screenMap = HitFxScreenMap.Identity;
		}

		private void PlayHitEffects()
		{
			switch (_noteInfo.category)
			{
				case NoteCategory.Connection:
					Connection();
					break;
				// A Combo point that reaches this far was drawn (an undrawn one is filtered out before
				// the presentation): it has a diamond, so it pops one. A point added in the editor is
				// exactly this case.
				case NoteCategory.Combo:
					Connection();
					break;
				case NoteCategory.Flick:
				case NoteCategory.FrictionFlick:
					PlayLaneEffect();
					TapAura();
					TapGen();
					FlickSlash();
					break;
				case NoteCategory.Friction:
				case NoteCategory.FrictionLong:
					Friction();
					break;
				default:
					PlayLaneEffect();
					TapAura();
					TapGen();
					break;
			}
		}

		private static bool HasTapFeedback(INote note)
		{
			if (note == null || note is NextRushDamageNote
				|| note.Category is NoteCategory.FrictionHide or NoteCategory.FrictionHideLong or NoteCategory.Hidden
				|| note.Result is NoteResult.None or NoteResult.Pass) return false;

			if (note.Result is NoteResult.Miss or NoteResult.Bad)
				return note is NoteBase { IsNextRush: true } native && (note.Result == NoteResult.Bad || native.HasNextRushHit);
			return true;
		}

		internal void JudgmentInputFeedback(NoteBase note, Func<bool> checkPlayedHaptic)
		{
			if (!HasTapFeedback(note)) return;
			SetNoteInfo(note, note.IsNextRush);
			PlayInputFeedback(checkPlayedHaptic, playSound: !note.HasTimedTraceFeedback);
		}

		private void SetNoteInfo(INote note, bool native)
		{
			var visual = note is LongNote { IsNextRush: true } bar
				? (bar.NativeLeft, bar.NativeRight) : (note.LaneStartF, note.LaneEndF);
			_noteInfo = new NoteInfo
			{
				result = note.Result,
				category = note.Category,
				type = note.Type,
				direction = note.Direction,
				style = note is NoteBase styled ? styled.NativeStyle : 0,
				native = native,
				laneStart = native ? visual.Item1 : note.LaneStart,
				laneEnd = native ? visual.Item2 : note.LaneEnd,
				dspTime = _controller != null ? _controller.NoteDspTime(note) : 0,
				noteId = note.Id,
				pairNoteId = note.PairNote?.Id
			};
		}

		private void PlayInputFeedback(Func<bool> checkPlayedHaptic, bool playSound = true)
		{
			if (playSound && !_noteInfo.native)
				PlaySe();
			if (checkPlayedHaptic == null || !checkPlayedHaptic())
			{
				PlayHaptic();
			}
		}

		private void PlayLaneEffect()
		{
			int first = Mathf.Max(0, _noteInfo.native ? Mathf.CeilToInt(_noteInfo.laneStart - 0.999999f)
				: Mathf.FloorToInt(_noteInfo.laneStart));
			int last = Mathf.Min(LiveConfig.JudgmentPositions.Length - 1, _noteInfo.native
				? Mathf.FloorToInt(_noteInfo.laneEnd + 0.999999f) : Mathf.CeilToInt(_noteInfo.laneEnd));
			for (int lane = first; lane <= last; lane++)
			{
				TapLane(lane);
			}
		}

		private void Connection()
		{
			if (_connectionPoolDict == null || !_connectionPoolDict.TryGetValue(_noteInfo.type, out EffectPool pool))
			{
				return;
			}

			ParticleSystemController controller = pool.Spawn();
			if (controller == null)
			{
				return;
			}

			controller.Place(new Vector3(LiveUtility.CalcLaneTransformX(GetLaneCenter()), 0f, 0f));
			Play(controller);
		}

		private void Friction()
		{
			if (_frictionPoolDict == null || !_frictionPoolDict.TryGetValue((int)_noteInfo.type, out EffectPool pool))
			{
				return;
			}

			ParticleSystemController controller = pool.Spawn();
			if (controller == null)
			{
				return;
			}

			controller.Place(new Vector3(LiveUtility.CalcLaneTransformX(GetLaneCenter()), 0f, 0f));
			Play(controller);
		}

		internal void PlayNativeCue(NoteBase note, string cue)
		{
			if (!SoundManager.Instance.ExistsLiveCue(cue)) cue = LiveSoundDefine.NextRushFallbackCue(cue);
			SubmitSe(cue, note.Id, _controller != null ? _controller.NoteDspTime(note) : 0);
		}

		private void PlaySe()
		{
			if (_tapSEDict == null || !_tapSEDict.TryGetValue(GetTapSeKey(_noteInfo.category, _noteInfo.type), out string mapped))
			{
				return;
			}

			if (_noteInfo.category == NoteCategory.Normal && _noteInfo.type == NoteType.Default)
			{
				mapped = _noteInfo.result switch
				{
					NoteResult.Auto or NoteResult.Perfect => LiveSoundDefine.SE_LIVE_PERFECT,
					NoteResult.Good => LiveSoundDefine.SE_LIVE_GOOD,
					NoteResult.Great => LiveSoundDefine.SE_LIVE_GREAT,
					_ => null
				};
			}
			if (mapped != null && !PartnerSounded(mapped == LiveSoundDefine.SE_LIVE_GREAT ? LiveSoundDefine.SE_LIVE_PERFECT : mapped))
				SubmitSe(mapped, _noteInfo.noteId, _noteInfo.dspTime);
		}

		/// <summary>True when this note's pair partner already played the same kind of sound.</summary>
		internal bool PartnerSounded(string category)
		{
			if (_noteInfo.pairNoteId is not int partner) return false;
			if (_pairSounds.Remove(partner, out string played)) return played == category;
			_pairSounds[_noteInfo.noteId] = category;
			return false;
		}

		private void PlayHaptic()
		{
			if (!_isEnableVibration)
			{
				return;
			}
		}

		internal virtual void SubmitSe(string cue, int noteId, double dspTime)
		{
			int requestSequence = LatencyCapture.RecordNoteSe(noteId, cue);
			SoundManager.Instance.PlayIngameSEOneShot(cue, requestSequence, dspTime);
		}

		private ParticleSystemController LoadTapEffect(string name)
		{
			GameObject prefab;
			using (FrameSpans.Measure("fx.prefab")) prefab = LiveHitEffectSkin.LoadPrefab(_effectBundle, name, _skin);
			if (prefab == null)
			{
				return null;
			}

			using (FrameSpans.Measure("fx.create")) return ParticleSystemController.Create(prefab, transform, _skin);
		}

		public TapEffectView()
		{
			_auraPoolDict = new Dictionary<int, EffectPool>();
			_genPoolDict = new Dictionary<int, EffectPool>();
			_flashPoolDict = new Dictionary<NoteType, EffectPool>();
			_connectionPoolDict = new Dictionary<NoteType, EffectPool>();
			_frictionPoolDict = new Dictionary<int, EffectPool>();
			_tapSEDict = new Dictionary<int, string>();
			_lastTapLanes = new int[10];
			_isEnableVibration = true;
		}

		static TapEffectView()
		{
			_laneCOUNT = LiveUtility.LANE_COUNT + 1;
		}

		private static int GetTapSeKey(NoteCategory category, NoteType type)
		{
			return (int)category + 10 * (int)type;
		}

		private static int GetTapEffectKey(NoteCategory category, NoteType type, NoteResult result)
		{
			return (int)category + 10 * (int)type + 100 * (int)result;
		}

		private EffectPool CreateEffectPool(string effectName, int poolCount)
		{
			GameObject holder = new GameObject(effectName, typeof(EffectPool));
			EffectPool pool = holder.GetComponent<EffectPool>();
			holder.transform.SetParent(transform, false);
			GameObject prefab;
			using (FrameSpans.Measure("fx.poolPrefab")) prefab = LiveHitEffectSkin.LoadPrefab(_effectBundle, effectName, _skin);
			using (FrameSpans.Measure("fx.pool")) pool.Setup(prefab, poolCount, _skin);
			return pool;
		}

		private EffectPool GetTapEffectPool(Dictionary<int, EffectPool> dictionary)
		{
			if (dictionary == null)
			{
				return null;
			}

			int key = GetTapEffectKey(_noteInfo.category, _noteInfo.type, _noteInfo.result);
			if (dictionary.TryGetValue(key, out EffectPool pool))
			{
				return pool;
			}

			key = GetTapEffectKey(_noteInfo.category, _noteInfo.type, NoteResult.Perfect);
			return dictionary.TryGetValue(key, out pool) ? pool : null;
		}

		private float GetLaneCenter()
		{
			return (_noteInfo.laneEnd - _noteInfo.laneStart) * 0.5f + _noteInfo.laneStart;
		}
	}
}
