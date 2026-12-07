using UnityEngine;

namespace Sekai.Live
{
	/// <summary>
	/// The node the stage's views (lane, notes, note-show-rate line, judgement text and combo) hang from when the
	/// settings move or scale the stage. It lays them out by <see cref="LiveStageFrame"/> for the front camera,
	/// publishes the frame for the input, and tells the note shader where the lane's middle went. The score, life,
	/// pause button and full-screen views stay where they are.
	/// </summary>
	/// <remarks>
	/// The live root's own space is the stage's base place: the touches are mapped back into it, so everything that
	/// works in it (judging, note positions, the effects' lane mapping) is unchanged. Not made at all for the
	/// designed stage, so the default settings run exactly as before.
	/// </remarks>
	internal sealed class LiveStageRoot
	{
		private static readonly int _originXId = Shader.PropertyToID("_LiveStageOriginX");
		private static readonly int _clipId = Shader.PropertyToID("_LiveStageClip");

		private readonly Transform _liveRoot;
		private readonly LiveSettingData _settings;

		private LiveStageRoot(Transform liveRoot, LiveSettingData settings, Transform root)
		{
			_liveRoot = liveRoot;
			_settings = settings;
			Root = root;
		}

		internal Transform Root { get; }

		/// <summary>The settings leave the stage where it was designed.</summary>
		internal static bool IsDesigned(LiveSettingData settings) =>
			settings == null || (settings.StageScale == 1f && settings.StageOffsetX == 0f && settings.StageOffsetY == 0f);

		/// <summary>
		/// Moves <paramref name="views"/> under a new stage node in <paramref name="liveRoot"/>, keeping their local
		/// places; null, and nothing moved, when the settings leave the stage where it was designed.
		/// </summary>
		internal static LiveStageRoot Create(Transform liveRoot, LiveSettingData settings, Transform[] views)
		{
			if (liveRoot == null || IsDesigned(settings))
			{
				return null;
			}

			Transform root = new GameObject("Stage") { layer = liveRoot.gameObject.layer }.transform;
			root.SetParent(liveRoot, false);
			foreach (Transform view in views)
			{
				if (view != null)
				{
					view.SetParent(root, false);
				}
			}

			return new LiveStageRoot(liveRoot, settings, root);
		}

		/// <summary>
		/// Lays the stage out for <paramref name="camera"/> (the front camera, orthographic) as it is now, about the
		/// middle of the judgement line, and publishes the frame. Again whenever the screen changes size.
		/// </summary>
		internal void Apply(Camera camera)
		{
			if (camera == null || !camera.orthographic || LiveConfig.JudgmentPositions == null || LiveConfig.JudgmentPositions.Length == 0)
			{
				return;
			}

			Vector3 judgment = _liveRoot.TransformPoint(new Vector3(0f, LiveConfig.JudgmentPositions[0].y, 0f));
			Vector3 pivot = camera.WorldToViewportPoint(judgment);
			LiveStageFrame frame = LiveStageFrame.FromSettings(_settings, new Vector2(pivot.x, pivot.y), camera.aspect);
			LiveStageFrame.Publish(frame);

			// The live root's origin, where the frame draws it: the camera's middle stays the middle of the view.
			Vector3 center = camera.transform.position;
			Vector3 origin = _liveRoot.position;
			Vector2 shift = frame.NdcShift;
			float halfHeight = camera.orthographicSize;
			var framed = new Vector3(
				center.x + frame.Scale * (origin.x - center.x) + shift.x * halfHeight * camera.aspect,
				center.y + frame.Scale * (origin.y - center.y) + shift.y * halfHeight,
				origin.z);
			Vector3 local = _liveRoot.InverseTransformPoint(framed);
			Root.localPosition = new Vector3(local.x, local.y, 0f);
			Root.localScale = new Vector3(frame.Scale, frame.Scale, 1f);
			Shader.SetGlobalFloat(_originXId, Root.position.x);
			// The hit effects take the frame last, with y up, after a Next SEKAI stage's map. Framed into their
			// projection instead, the shift followed the platform's y flip and went the wrong way on the phone, and
			// the map's perspective was put about the wrong place.
			Shader.SetGlobalVector(_clipId, frame.ShaderClip);
		}

		/// <summary>Back to the designed stage, for whatever is drawn after this live.</summary>
		internal static void Clear()
		{
			LiveStageFrame.Clear();
			Shader.SetGlobalFloat(_originXId, 0f);
			Shader.SetGlobalVector(_clipId, Vector4.zero);
		}
	}
}
