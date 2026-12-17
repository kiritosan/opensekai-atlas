using System;
using OpenSekai.Shared.Localization;
using UnityEngine;
using Sekai;

namespace Sekai.Live
{
	public enum MVQualityType
	{
		Low = 0,
		Middle = 1,
		High = 2
	}

	public static class ScreenConfig
	{
		public enum ResolutionQuality
		{
			High = 0,
			Middle = 1,
			Low = 2,
			Default = 3
		}

		public struct ScreenSize
		{
			public int width;
			public int height;

			public ScreenSize(int width, int height)
			{
				this.width = width;
				this.height = height;
			}
		}

		public static readonly int MinHeight = 640;
		public static readonly int MaxHeight = 1080;
		public static readonly int MinHeightForIngame3DMV = 560;
		public static readonly int MaxHeightForIngame3DMV = 1080;
		private static readonly float _targetLowDpi = 350f;
		private static readonly float _targetHighDpi = 500f;
		private static readonly float _targetLowRenderingScaleForIngame3DMV = 0.6f;
		private static readonly float _targetHighRenderingScaleForIngame3DMV = 0.8f;
		private static readonly float _virtualLiveDefaultTargetDpi = 350f;
		public static readonly ScreenSize DefaultSize = new ScreenSize(Screen.width, Screen.height);
		public static readonly float Aspect = DefaultSize.height > 0 ? (float)DefaultSize.width / DefaultSize.height : 16f / 9f;
		public static readonly ScreenSize LowDPISize = CalculateDpiSize(_targetLowDpi, MinHeight, MaxHeight, true);
		public static readonly ScreenSize HighDPISize = CalculateDpiSize(_targetHighDpi, MinHeight, MaxHeight, false);
		public static readonly ScreenSize LowDPISizeForIngame3DMV = CalculateScaleSize(_targetLowRenderingScaleForIngame3DMV, MinHeightForIngame3DMV, MaxHeightForIngame3DMV, true);
		public static readonly ScreenSize HighDPISizeForIngame3DMV = CalculateScaleSize(_targetHighRenderingScaleForIngame3DMV, MinHeightForIngame3DMV, MaxHeightForIngame3DMV, false);
		public static readonly ScreenSize VirtualLiveDefaultDPISize = CalculateDpiSize(_virtualLiveDefaultTargetDpi, MinHeight, MaxHeight, true);

		/// <summary>Render resolution setting that sizes the screen from its density (the quality's DPI size).</summary>
		public const int RESOLUTION_AUTO = 0;

		/// <summary>Render resolution setting that keeps the native screen size.</summary>
		public const int RESOLUTION_NATIVE = -1;

		/// <summary>
		/// Choices for LiveSettingData.RenderResolution. Positive values cap the screen's short edge in pixels.
		/// Keep this in sync with the settings UI.
		/// </summary>
		public static readonly int[] SupportedResolutions = { RESOLUTION_AUTO, RESOLUTION_NATIVE, 1440, 1080, 720 };

		public static ResolutionQuality CurrentResolutionQuality { get; private set; } = ResolutionQuality.Default;

		public static int SanitizeResolution(int resolution)
		{
			return Array.IndexOf(SupportedResolutions, resolution) >= 0 ? resolution : RESOLUTION_AUTO;
		}

		public static string GetResolutionLabel(int resolution)
		{
			return resolution == RESOLUTION_AUTO ? L.T("自动") : resolution == RESOLUTION_NATIVE ? L.T("原生") : resolution + "p";
		}

		/// <summary>
		/// Applies the player's live render resolution. Auto keeps the density-based size of
		/// <paramref name="autoQuality"/>; a cap shrinks the screen until its short edge fits and never enlarges it.
		/// ResetResolution restores the native size.
		/// </summary>
		public static void ApplyLiveResolution(int resolution, ResolutionQuality autoQuality)
		{
			resolution = SanitizeResolution(resolution);
			if (resolution == RESOLUTION_AUTO)
			{
				DownResolution(autoQuality);
				return;
			}

			CurrentResolutionQuality = autoQuality;
			ScreenSize size = CapShortEdge(DefaultSize, resolution);
			if (ShouldApplyMobileResolution())
			{
				Screen.SetResolution(size.width, size.height, Screen.fullScreenMode);
			}
		}

		/// <summary>
		/// <paramref name="native"/> scaled so its short edge is at most <paramref name="maxShortEdge"/>, keeping
		/// the aspect. A size that already fits, or a cap of zero or less, comes back unchanged.
		/// </summary>
		public static ScreenSize CapShortEdge(ScreenSize native, int maxShortEdge)
		{
			int shortEdge = Mathf.Min(native.width, native.height);
			if (maxShortEdge <= 0 || shortEdge <= maxShortEdge)
			{
				return native;
			}

			float scale = (float)maxShortEdge / shortEdge;
			return new ScreenSize(Mathf.RoundToInt(native.width * scale), Mathf.RoundToInt(native.height * scale));
		}

		/// <summary>
		/// Resolves the live background RenderTexture size for the current screen and the player's
		/// RenderResolution setting. Auto keeps the DPI-based <paramref name="autoSize"/> fitted to the
		/// screen aspect; Native or an explicit short-edge cap scales the texture to match the live
		/// render resolution so both static and moving stages honor the setting.
		/// </summary>
		public static ScreenSize ResolveBackgroundRenderTextureSize(int resolution, ScreenSize autoSize, ScreenSize screenSize)
		{
			resolution = SanitizeResolution(resolution);
			if (screenSize.width <= 0 || screenSize.height <= 0)
			{
				return autoSize;
			}

			if (resolution != RESOLUTION_AUTO)
			{
				return CapShortEdge(screenSize, resolution);
			}

			if (autoSize.width <= 0 || autoSize.height <= 0)
			{
				return autoSize;
			}

			float screenAspect = (float)screenSize.width / screenSize.height;
			int width = Mathf.Max(1, Mathf.RoundToInt(autoSize.height * screenAspect));
			return new ScreenSize(width, autoSize.height);
		}

		public static void DownResolution(MVQualityType qualityType)
		{
			DownResolution(ToResolutionQuality(qualityType));
		}

		public static void ApplyLiveResolution(int resolution, MVQualityType qualityType)
		{
			ApplyLiveResolution(resolution, ToResolutionQuality(qualityType));
		}

		private static ResolutionQuality ToResolutionQuality(MVQualityType qualityType)
		{
			return qualityType == MVQualityType.High ? ResolutionQuality.High : qualityType == MVQualityType.Middle ? ResolutionQuality.Middle : ResolutionQuality.Low;
		}

		public static void DownResolution(ResolutionQuality resolutionQuality)
		{
			CurrentResolutionQuality = resolutionQuality;
			var size = resolutionQuality == ResolutionQuality.Low ? LowDPISize :
				resolutionQuality == ResolutionQuality.Middle ? VirtualLiveDefaultDPISize :
				HighDPISize;
			if (ShouldApplyMobileResolution())
			{
				Screen.SetResolution(size.width, size.height, Screen.fullScreenMode);
			}
		}

		public static void ResetResolution()
		{
			CurrentResolutionQuality = ResolutionQuality.Default;
			if (ShouldApplyMobileResolution())
			{
				Screen.SetResolution(DefaultSize.width, DefaultSize.height, Screen.fullScreenMode);
			}
		}

		private static ScreenSize CalculateDpiSize(float targetDpi, int minHeight, int maxHeight, bool clampMaxHeight)
		{
			float dpi = Screen.dpi;
			float scale = dpi > 0f ? targetDpi / dpi : float.PositiveInfinity;
			return CalculateScaleSize(scale, minHeight, maxHeight, clampMaxHeight);
		}

		private static ScreenSize CalculateScaleSize(float scale, int minHeight, int maxHeight, bool clampMaxHeight)
		{
			float height = Mathf.Max(DefaultSize.height, 1);
			float minScale = Mathf.Min(minHeight / height, 1f);
			float maxScale = clampMaxHeight ? Mathf.Min(maxHeight / height, 1f) : 1f;
			float clampedScale = Mathf.Clamp(scale, minScale, maxScale);
			return new ScreenSize((int)(DefaultSize.width * clampedScale), (int)(DefaultSize.height * clampedScale));
		}

		private static bool ShouldApplyMobileResolution()
		{
#if UNITY_ANDROID || UNITY_IOS
			return true;
#else
			return false;
#endif
		}


	}
}
