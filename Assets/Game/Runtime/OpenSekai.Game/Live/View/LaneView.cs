using OpenSekai.MaterialPacks;
using UnityEngine;
using Sekai.Live;

namespace Sekai
{
	public class LaneView : MonoBehaviour
	{
		[UnityEngine.Serialization.FormerlySerializedAs("_defaultLaneBase")]
		[SerializeField]
		private SpriteRenderer defaultLaneBase;

		[UnityEngine.Serialization.FormerlySerializedAs("_defaultLaneLine")]
		[SerializeField]
		private SpriteRenderer defaultLaneLine;

		[UnityEngine.Serialization.FormerlySerializedAs("_defaultJudgeLine")]
		[SerializeField]
		private SpriteRenderer defaultJudgeLine;

		private SpriteRendererBaseline _baseBaseline;
		private SpriteRendererBaseline _dividerBaseline;
		private SpriteRendererBaseline _judgeBaseline;

		internal Bounds? JudgeLineBounds => defaultJudgeLine != null && defaultJudgeLine.enabled
			? defaultJudgeLine.bounds : (Bounds?)null;
		internal Bounds? LaneBounds => defaultLaneBase != null ? defaultLaneBase.bounds : (Bounds?)null;

		public void Setup(LiveSettingData liveSetting, LiveSpriteSkin skin = null)
		{
			if (liveSetting == null) return;
			Apply(defaultLaneBase, ref _baseBaseline, MaterialLaneSlots.BASE, liveSetting.LaneTransparent, skin);
			Apply(defaultLaneLine, ref _dividerBaseline, MaterialLaneSlots.DIVIDERS, LiveConfig.JudgeLineAlpha, skin);
			Apply(defaultJudgeLine, ref _judgeBaseline, MaterialLaneSlots.JUDGE_LINE, LiveConfig.JudgeLineAlpha, skin);
		}

		/// <summary>
		/// The three layers as <see cref="Setup"/> would draw them with <paramref name="skin"/>, without changing
		/// the renderers: for a page that draws the lane itself, such as the timing preview. Positions and sizes are
		/// in the live's units, from this view's root.
		/// </summary>
		public LanePart[] Describe(LiveSpriteSkin skin, float laneAlpha, float lineAlpha)
		{
			return new[]
			{
				Describe(defaultLaneBase, MaterialLaneSlots.BASE, laneAlpha, skin),
				Describe(defaultLaneLine, MaterialLaneSlots.DIVIDERS, lineAlpha, skin),
				Describe(defaultJudgeLine, MaterialLaneSlots.JUDGE_LINE, lineAlpha, skin)
			};
		}

		private LanePart Describe(SpriteRenderer renderer, string slot, float alpha, LiveSpriteSkin skin)
		{
			if (renderer == null || renderer.sprite == null) return default;
			Transform part = renderer.transform;
			Transform root = transform.root;
			Vector2 scale = part.lossyScale;
			MaterialGlyph glyph = skin?.Resolve(slot, renderer.sprite);
			if (glyph != null)
			{
				Vector3 position = part.parent.TransformPoint(glyph.Place(part.localPosition));
				return new LanePart(glyph.Sprite, root.InverseTransformPoint(position), Vector2.Scale(glyph.Size, scale), true, alpha);
			}

			bool sliced = renderer.drawMode != SpriteDrawMode.Simple;
			Vector2 size = sliced ? renderer.size : (Vector2)renderer.sprite.bounds.size;
			return new LanePart(renderer.sprite, root.InverseTransformPoint(part.position), Vector2.Scale(size, scale), sliced, alpha);
		}

		private static void Apply(SpriteRenderer renderer, ref SpriteRendererBaseline baseline, string slot,
			float alpha, LiveSpriteSkin skin)
		{
			if (renderer == null) return;
			if (skin != null || baseline != null)
			{
				baseline ??= new SpriteRendererBaseline(renderer);
				baseline.Draw(renderer, skin?.Resolve(slot, baseline.Sprite), baseline.Sprite, preservePrefabScale: true);
			}
			renderer.color = new Color(1f, 1f, 1f, alpha);
			renderer.enabled = alpha > 0f;
		}
	}
}
