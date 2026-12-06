using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed class GhostHud : MonoBehaviour
    {
        private Func<int> _read;
        private TextMeshProUGUI _label;
        private float _nextUpdate;

        internal static GameObject Create(Transform parent, Func<int> read)
        {
            var root = LibraryUi.CreateRect("GhostHud", parent);
            var canvas = root.gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = root.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1f;
            Color32 background = LibraryTheme.Colors.Surface;
            background.a = 215;
            var card = LibraryWidgets.Panel("GhostScore", root, LibraryTheme.Radius.ROW, background);
            LibraryWidgets.Place(card.rectTransform, new Vector2(0.5f, 0.68f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(180, 52));
            var hud = root.gameObject.AddComponent<GhostHud>();
            hud._read = read;
            hud._label = LibraryWidgets.Label("Difference", card.transform, string.Empty, 32f,
                LibraryTheme.Colors.TextPrimary, FontStyles.Bold, TextAlignmentOptions.Center);
            LibraryUi.Stretch(hud._label.rectTransform);
            return root.gameObject;
        }

        private void Update()
        {
            if (_read == null || Time.unscaledTime < _nextUpdate) return;
            _nextUpdate = Time.unscaledTime + 0.5f;
            int delta = _read();
            _label.color = delta > 0 ? LibraryTheme.Colors.Success
                : delta < 0 ? LibraryTheme.Colors.Danger : LibraryTheme.Colors.TextPrimary;
            _label.SetText(delta > 0 ? "+{0:0}" : "{0:0}", (float)delta);
        }
    }
}
