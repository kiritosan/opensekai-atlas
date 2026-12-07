using System.Collections.Generic;
using OpenSekai.Shared.Playback;
using UnityEngine;
using UnityEngine.InputSystem;
using Sekai.Live;
using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Diagnostics;
using InputTouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Sekai.Core.Live
{
	/// <summary>
	/// The per-finger bookkeeping the live loop needs before it can judge anything: what sample was
	/// seen last, where the finger was, and how far it moved since.
	///
	/// It is deliberately separate from <see cref="LiveLogic"/>: everything here answers "what did the
	/// finger do", nothing here answers "what does that mean for a note".
	/// </summary>
	internal sealed class LiveInputCollector
	{
		private readonly TouchDeduplication _deduplication;
		private readonly Dictionary<int, bool> _practiceContacts = new Dictionary<int, bool>();
		internal double SampleEndTime { get; set; } = double.PositiveInfinity;
		internal IPracticeInputArea PracticeInputArea { private get; set; }
		private readonly Dictionary<int, (double time, Vector2 position)> _positions;

		public LiveInputCollector(int fingerCapacity)
		{
			_deduplication = new TouchDeduplication(fingerCapacity);
			_positions = new Dictionary<int, (double time, Vector2 position)>(fingerCapacity);
		}

		/// <summary>
		/// Forgets every finger, for a fresh take of the same song.
		/// </summary>
		public void Reset()
		{
			_deduplication.Clear();
			_positions.Clear();
		}

		/// <summary>Hands one finished touch to the judging side. It owns what the touch means.</summary>
		public delegate void TouchSink(in SimTouch touch, bool residentSample, ref int activeInputCount);

		/// <summary>
		/// Turns this frame's raw samples into touches: drops the ones that repeat or arrive out of
		/// order, keeps the newest position per finger, and forwards the rest to <paramref name="sink"/>.
		/// The editor's mouse is fed through the same path so the two cannot drift apart.
		/// </summary>
		public void Collect(
			ILiveTouchSource source,
			Camera calcCamera,
			System.Func<double, float> resolveMusicTime,
			TouchSink sink,
			ref int activeInputCount)
		{
			// Read indexed samples directly; no per-frame array or collection copy.
			int touchCount = source.Count;

			for (int i = 0; i < touchCount; i++)
			{
				LiveTouchSample touch = source[i];
				bool process = ShouldProcess(in touch);
				if (!process && (touch.phase == InputTouchPhase.Began || IsEndedOrCanceled(touch.phase)))
					LatencyCapture.Record("filtered", touch.touchId, touch.fingerId, touch.phase,
						source: touch.time, detail: "dedup");
				// Trace the samples exposed by the touch source, before gameplay filters them.
				if (OpenSekai.Shared.Diagnostics.LiveTrace.IsOn(OpenSekai.Shared.Diagnostics.LiveTraceCategory.RawTouch))
				{
					OpenSekai.Shared.Diagnostics.LiveTrace.Write(OpenSekai.Shared.Diagnostics.LiveTraceCategory.RawTouch,
						string.Concat("rawTouch finger=", touch.fingerId, " touch=", touch.touchId,
							" phase=", touch.phase, " x=", touch.worldPosition.x.ToString("F1"),
							" y=", touch.worldPosition.y.ToString("F1"),
							" t=", touch.time.ToString("F3"),
							" process=", process));
				}

				if (process)
				{
					if (!IsPracticeControlTouch(touch.touchId, touch.phase, touch.startScreenPosition))
						TouchExecution(in touch, resolveMusicTime, sink, ref activeInputCount);
					Commit(in touch);
				}
			}

			for (int i = 0; i < touchCount; i++)
			{
				LiveTouchSample touch = source[i];
				CachePosition(in touch);
			}

#if UNITY_EDITOR
			ProcessMouseFallback(calcCamera, resolveMusicTime, sink, ref activeInputCount);
#endif
		}

		private void TouchExecution(
			in LiveTouchSample touch,
			System.Func<double, float> resolveMusicTime,
			TouchSink sink,
			ref int activeInputCount)
		{
			int touchId = touch.touchId;
			InputTouchPhase phase = touch.phase;
			double time = touch.time;
			if (time >= SampleEndTime) return;
			// The device can report a contact that is still down with its previous event timestamp.
			bool residentSample = phase == InputTouchPhase.Stationary
				|| !IsEndedOrCanceled(phase) && _positions.TryGetValue(touchId, out var last) && last.time == time;
			if (IsRepeat(touchId, time))
			{
				if (phase == InputTouchPhase.None)
				{
					LatencyCapture.Record("filtered", touchId, touch.fingerId, phase,
						source: time, detail: "repeated_timestamp");
					return;
				}

				if (phase == InputTouchPhase.Began || phase == InputTouchPhase.Stationary)
				{
					phase = InputTouchPhase.Moved;
				}
			}

			float musicTime = resolveMusicTime(time);
			Vector2 delta = TakeDelta(in touch);
			var simTouch = new SimTouch(touch.fingerId, touchId, delta, touch.worldPosition, phase, musicTime);
			LatencyCapture.Record("consumed", touchId, touch.fingerId, phase, source: time, song: musicTime);
			sink(in simTouch, residentSample, ref activeInputCount);
		}

#if UNITY_EDITOR
		private const int MOUSE_FALLBACK_TOUCH_ID = -1;
		private const int MOUSE_FALLBACK_FINGER_ID = 0;

		private void ProcessMouseFallback(
			Camera calcCamera,
			System.Func<double, float> resolveMusicTime,
			TouchSink sink,
			ref int activeInputCount)
		{
			Mouse mouse = Mouse.current;
			if (mouse == null)
			{
				return;
			}

			InputTouchPhase phase;
			if (mouse.leftButton.wasPressedThisFrame)
			{
				phase = InputTouchPhase.Began;
			}
			else if (mouse.leftButton.wasReleasedThisFrame)
			{
				phase = InputTouchPhase.Ended;
			}
			else if (mouse.leftButton.isPressed)
			{
				Vector2 mouseDelta = mouse.delta.ReadValue();
				phase = mouseDelta.sqrMagnitude > 0f ? InputTouchPhase.Moved : InputTouchPhase.Stationary;
			}
			else
			{
				return;
			}

			Vector2 screenPosition = mouse.position.ReadValue();
			if (IsPracticeControlTouch(MOUSE_FALLBACK_TOUCH_ID, phase, screenPosition)) return;
			double time = double.IsPositiveInfinity(SampleEndTime) ? Time.realtimeSinceStartupAsDouble : mouse.lastUpdateTime;
			if (time >= SampleEndTime) return;
			Vector2 delta = mouse.delta.ReadValue();
			if (phase == InputTouchPhase.Began)
			{
				Remember(MOUSE_FALLBACK_TOUCH_ID, time, screenPosition);
				delta = LiveUtility.Vector2Zero;
			}
			else if (TryGetPosition(MOUSE_FALLBACK_TOUCH_ID, out var cachedPosition))
			{
				delta = screenPosition - cachedPosition.position;
			}

			Vector2 basePosition = Sekai.Live.LiveStageFrame.Current.ScreenToBase(screenPosition, Screen.width, Screen.height);
			Vector3 screenPoint = new Vector3(basePosition.x, basePosition.y, 0f);
			Vector3 worldPosition = calcCamera != null
				? calcCamera.ScreenToWorldPoint(screenPoint)
				: new Vector3(screenPosition.x, screenPosition.y, 0f);
			float musicTime = resolveMusicTime(time);
			var simTouch = new SimTouch(MOUSE_FALLBACK_FINGER_ID, MOUSE_FALLBACK_TOUCH_ID, delta, worldPosition, phase, musicTime);
			LatencyCapture.Record("consumed", MOUSE_FALLBACK_TOUCH_ID, MOUSE_FALLBACK_FINGER_ID, phase,
				source: time, song: musicTime, detail: "editor_mouse");
			sink(in simTouch, phase == InputTouchPhase.Stationary, ref activeInputCount);

			if (IsEndedOrCanceled(phase))
			{
				Forget(MOUSE_FALLBACK_TOUCH_ID);
			}
			else
			{
				Remember(MOUSE_FALLBACK_TOUCH_ID, time, screenPosition);
				Commit(MOUSE_FALLBACK_TOUCH_ID, time, phase);
			}
		}
#endif

		// The gameplay collector reads devices independently of uGUI. A control press owns its
		// contact through release, even when it moves over the lanes or resets the practice take.
		internal bool IsPracticeControlTouch(int id, InputTouchPhase phase, Vector2 startPosition)
		{
			if (PracticeInputArea == null) return false;
			if (phase == InputTouchPhase.Began || !_practiceContacts.TryGetValue(id, out bool captured))
			{
				captured = PracticeInputArea.ContainsControl(startPosition);
				_practiceContacts[id] = captured;
			}
			if (IsEndedOrCanceled(phase)) _practiceContacts.Remove(id);
			return captured;
		}

		public bool ShouldProcess(in LiveTouchSample touch)
		{
			return _deduplication.ShouldProcess(in touch);
		}

		public void Commit(in LiveTouchSample touch)
		{
			_deduplication.Commit(in touch);
		}

		public void Commit(int touchId, double time, InputTouchPhase phase)
		{
			_deduplication.Commit(touchId, time, phase);
		}

		public bool IsRepeat(int touchId, double time)
		{
			return _deduplication.IsRepeat(touchId, time);
		}

		/// <summary>
		/// How far the finger travelled since the sample this frame is compared against. A press has no
		/// history, and a finger first seen mid-drag is measured against the screen origin, exactly as
		/// the legacy loop did.
		/// </summary>
		public Vector2 TakeDelta(in LiveTouchSample touch)
		{
			Vector2 screenPosition = touch.screenPosition;

			if (touch.phase == InputTouchPhase.Began)
			{
				_positions[touch.touchId] = (touch.time, screenPosition);
			}

			if (_positions.TryGetValue(touch.touchId, out var cachedPosition))
			{
				if (touch.time >= cachedPosition.time)
				{
					return screenPosition - cachedPosition.position;
				}

				return LiveUtility.Vector2Zero;
			}

			return screenPosition;
		}

		public bool TryGetPosition(int touchId, out (double time, Vector2 position) cached)
		{
			return _positions.TryGetValue(touchId, out cached);
		}

		public void Remember(int touchId, double time, Vector2 screenPosition)
		{
			_positions[touchId] = (time, screenPosition);
		}

		public void Forget(int touchId)
		{
			_positions.Remove(touchId);
			_deduplication.Forget(touchId);
		}

		/// <summary>Keeps the newest sample of a finger the judging pass has not consumed yet.</summary>
		public void CachePosition(in LiveTouchSample touch)
		{
			int touchId = touch.touchId;
			if (IsEndedOrCanceled(touch.phase))
			{
				if (_positions.TryGetValue(touchId, out var position) && touch.time >= position.time)
					_positions.Remove(touchId);
				return;
			}
			if (!_positions.TryGetValue(touchId, out var cachedPosition) || touch.time > cachedPosition.time)
				_positions[touchId] = (touch.time, touch.screenPosition);
		}

		private static bool IsEndedOrCanceled(InputTouchPhase phase)
		{
			return phase == InputTouchPhase.Ended || phase == InputTouchPhase.Canceled;
		}
	}
}
