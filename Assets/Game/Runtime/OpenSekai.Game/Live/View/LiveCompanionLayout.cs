using UnityEngine;

namespace Sekai.Live
{
    /// <summary>The live companion and its preview share the same screen-space layout.</summary>
    public static class LiveCompanionLayout
    {
        private const float STANDARD_HEIGHT = .33f;
        private const float INSET_RATIO = .025f;

        public static Rect Frame(Rect safeArea, Vector2 size, LiveSettingData settings)
        {
            if (size.x <= 0f || size.y <= 0f || safeArea.width <= 0f || safeArea.height <= 0f) return default;

            Rect area = Inset(safeArea);
            float aspect = size.x / size.y;
            float requestedHeight = safeArea.height * STANDARD_HEIGHT * settings.CompanionScale;
            float height = Mathf.Min(requestedHeight, Mathf.Min(area.height, area.width / aspect));
            float width = height * aspect;
            return new Rect(Mathf.Lerp(area.xMin, area.xMax - width, settings.CompanionPositionX),
                Mathf.Lerp(area.yMin, area.yMax - height, settings.CompanionPositionY), width, height);
        }

        public static Vector2 PositionAt(Rect safeArea, Vector2 frameSize, Vector2 center)
        {
            Rect area = Inset(safeArea);
            Vector2 half = frameSize * .5f;
            return new Vector2(Mathf.InverseLerp(area.xMin + half.x, area.xMax - half.x, center.x),
                Mathf.InverseLerp(area.yMin + half.y, area.yMax - half.y, center.y));
        }

        private static Rect Inset(Rect area)
        {
            float inset = Mathf.Min(area.width, area.height) * INSET_RATIO;
            return Rect.MinMaxRect(area.xMin + inset, area.yMin + inset, area.xMax - inset, area.yMax - inset);
        }
    }
}
