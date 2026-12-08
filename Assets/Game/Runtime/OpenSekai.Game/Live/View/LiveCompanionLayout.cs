using UnityEngine;

namespace Sekai.Live
{
    /// <summary>Screen-space bounds for a model beside the lane, shared by live and the settings preview.</summary>
    public static class LiveCompanionLayout
    {
        public static Rect ModelFrame(Rect safeArea, Vector2 size, LiveSettingData settings,
            Vector2? judgeRight, Vector2? laneTop)
        {
            if (size.x <= 0f || size.y <= 0f) return default;
            float inset = Mathf.Max(6f, safeArea.height * .025f);
            float bottom = safeArea.yMin + safeArea.height * (.38f + settings.CompanionOffsetY);
            float left = safeArea.xMin + safeArea.width * .73f;
            if (judgeRight is Vector2 judge)
            {
                bottom = Mathf.Max(bottom, judge.y + inset);
                float lineRight = judge.x;
                if (laneTop is Vector2 top)
                {
                    // The approach narrows above the line. Leave room for effects outside its edge.
                    float taper = Mathf.InverseLerp(judge.y, top.y, bottom) * .8f;
                    lineRight = Mathf.Lerp(lineRight, top.x, taper);
                }
                left = Mathf.Max(left, lineRight + inset);
            }

            float right = safeArea.xMax - inset;
            float availableHeight = Mathf.Min(safeArea.yMin + safeArea.height * .82f - bottom, (right - left) * size.y / size.x);
            if (availableHeight < safeArea.height * .12f) return default;
            float height = Mathf.Min(availableHeight, Mathf.Min(availableHeight, safeArea.height * .33f) * settings.CompanionScale);

            float width = height * size.x / size.y;
            float targetX = safeArea.xMin + safeArea.width * (.865f + settings.CompanionOffsetX);
            float x = Mathf.Clamp(targetX - width * .5f, left, right - width);
            return new Rect(x, bottom, width, height);
        }
    }
}
