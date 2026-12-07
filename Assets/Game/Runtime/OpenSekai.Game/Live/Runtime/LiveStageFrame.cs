using UnityEngine;

namespace Sekai.Live
{
	/// <summary>
	/// Where the stage sits on the screen (<see cref="LiveSettingData.StageScale"/>, <see cref="LiveSettingData.StageOffsetX"/>,
	/// <see cref="LiveSettingData.StageOffsetY"/>): a scale about a pivot followed by a shift, in viewport units (0 to 1
	/// across the screen). The stage is laid out as designed (its base place) and then moved on screen by this frame;
	/// touches go the other way, from the screen back to the base place, before any lane is worked out. So the
	/// hit areas follow what is drawn and the judging never sees the frame.
	/// </summary>
	/// <remarks>
	/// The live's front view works the pivot out (the middle of the judgement line) and publishes the frame in
	/// <see cref="Current"/> for the input; it is the identity outside a live and when the settings ask for none.
	/// </remarks>
	public readonly struct LiveStageFrame
	{
		public static readonly LiveStageFrame Identity = new LiveStageFrame(1f, new Vector2(0.5f, 0.5f), Vector2.zero);

		public LiveStageFrame(float scale, Vector2 pivot, Vector2 offset)
		{
			Scale = scale > 0f && float.IsFinite(scale) ? scale : 1f;
			Pivot = pivot;
			Offset = offset;
		}

		/// <summary>The frame the live in progress draws with; <see cref="Identity"/> when there is none.</summary>
		public static LiveStageFrame Current { get; private set; } = Identity;

		public float Scale { get; }

		/// <summary>The viewport point that stays put when the stage is scaled.</summary>
		public Vector2 Pivot { get; }

		/// <summary>The shift after the scale, in viewport units.</summary>
		public Vector2 Offset { get; }

		public bool IsIdentity => Scale == 1f && Offset == Vector2.zero;

		/// <summary>
		/// The frame the settings ask for, with the offsets in screen heights turned into viewport units by the
		/// screen's <paramref name="aspect"/> (width over height).
		/// </summary>
		public static LiveStageFrame FromSettings(LiveSettingData settings, Vector2 pivot, float aspect)
		{
			if (settings == null || aspect <= 0f || !float.IsFinite(aspect))
			{
				return Identity;
			}

			var offset = new Vector2(settings.StageOffsetX / aspect, settings.StageOffsetY);
			return new LiveStageFrame(settings.StageScale, pivot, offset);
		}

		internal static void Publish(LiveStageFrame frame) => Current = frame;

		internal static void Clear() => Current = Identity;

		/// <summary>Where a viewport point of the stage's base place is drawn.</summary>
		public Vector2 ToFramedViewport(Vector2 viewport) => Pivot + (viewport - Pivot) * Scale + Offset;

		/// <summary>The base place of what is drawn at a viewport point.</summary>
		public Vector2 ToBaseViewport(Vector2 viewport) => Pivot + (viewport - Pivot - Offset) / Scale;

		/// <summary>The screen pixel of the base place under a touch at <paramref name="pixels"/>.</summary>
		public Vector2 ScreenToBase(Vector2 pixels, float width, float height)
		{
			if (IsIdentity || width <= 0f || height <= 0f)
			{
				return pixels;
			}

			Vector2 viewport = ToBaseViewport(new Vector2(pixels.x / width, pixels.y / height));
			return new Vector2(viewport.x * width, viewport.y * height);
		}

		/// <summary>
		/// The frame in normalised device coordinates (-1 to 1): <c>ndc' = Scale * ndc + NdcShift</c>.
		/// </summary>
		public Vector2 NdcShift => (1f - Scale) * (2f * Pivot - Vector2.one) + 2f * Offset;

		/// <summary>The base place of what is drawn at a normalised device point (Sonolus screen units, before the aspect).</summary>
		public Vector2 ToBaseNdc(Vector2 ndc) => (ndc - NdcShift) / Scale;

		/// <summary>
		/// The frame as the hit effect shader takes it (<c>_LiveStageClip</c>): (Scale - 1, NdcShift), so that all zero,
		/// an unset global's value, is the designed stage. The shader applies it last, to the clip position with y up:
		/// <c>xy' = Scale * xy + NdcShift * w</c>, which holds for perspective projections too.
		/// </summary>
		public Vector4 ShaderClip
		{
			get
			{
				Vector2 shift = NdcShift;
				return new Vector4(Scale - 1f, shift.x, shift.y, 0f);
			}
		}
	}
}
