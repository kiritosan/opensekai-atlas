using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed class GhostHud : MonoBehaviour
    {
        private Func<(int Delta, int Combo)> _read;
        private TextMeshProUGUI _label;
        private float _nextUpdate;

        internal static GameObject Create(Transform parent, Func<(int Delta, int Combo)> read)
        {
            var root = LibraryUi.CreateRect("GhostHud", parent);
            var canvas = root.gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = root.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            var card = LibraryWidgets.Panel("GhostScore", root, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Surface);
            LibraryWidgets.Place(card.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f),
                new Vector2(28, -148), new Vector2(215, 80));
            card.raycastTarget = false;
            var hud = root.gameObject.AddComponent<GhostHud>();
            hud._read = read;
            hud._label = LibraryWidgets.Label("Difference", card.transform, string.Empty, 24f,
                LibraryTheme.Colors.TextPrimary, FontStyles.Bold, TextAlignmentOptions.Center);
            LibraryUi.Stretch(hud._label.rectTransform);
            return root.gameObject;
        }

        private void Update()
        {
            if (_read == null || Time.unscaledTime < _nextUpdate) return;
            _nextUpdate = Time.unscaledTime + 0.5f;
            var stats = _read();
            _label.SetText(stats.Delta > 0 ? "幽灵 +{0:0}\n{1:0} COMBO" : "幽灵 {0:0}\n{1:0} COMBO",
                (float)stats.Delta, (float)stats.Combo);
        }
    }
}
