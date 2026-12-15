using System.Globalization;
using OpenSekai.Shared.Playback;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Covers the seek between clip passes with the song info page's ground. The finished pass's
    /// rate fades in with the cover; once it is opaque and the next rate is taken, the old figure
    /// rolls up and away as the new one rolls in. The next pass is revealed before its count-in.
    /// </summary>
    internal sealed class ClipPassOverlay : MonoBehaviour
    {
        internal const float ROLL_SECONDS = 0.28f;
        private const float ROLL_DISTANCE = 72f;

        private OpenSekai.Shared.Scoring.AdaptivePractice _progress;
        private TextMeshProUGUI _feedback;
        private IPracticeControls _controls;
        private CanvasGroup _group;
        private TextMeshProUGUI _rate;
        private TextMeshProUGUI _previous;
        private double _shownRate = double.NaN;
        private float _roll = 1f;

        internal static void Create(Transform parent, IPracticeControls controls) => Create(parent, controls, null);

        internal static void Create(Transform parent, IPracticeControls controls, OpenSekai.Shared.Scoring.AdaptivePractice progress)
        {
            var root = new GameObject("ClipPassOverlay", typeof(RectTransform));
            root.transform.SetParent(parent, false);
            var overlay = root.AddComponent<ClipPassOverlay>();
            overlay._progress = progress;
            overlay.Build(controls);
        }

        private void Build(IPracticeControls controls)
        {
            _controls = controls;
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 180;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            _group = gameObject.AddComponent<CanvasGroup>();
            _group.alpha = 0f;
            _group.blocksRaycasts = false;
            _group.interactable = false;

            Image dim = LibraryUi.CreateImage("Dim", transform, LibraryTheme.Colors.Ground);
            dim.raycastTarget = false;
            LibraryUi.Stretch(dim.rectTransform);
            _rate = RateLabel("Rate");
            _previous = RateLabel("PreviousRate");
            if (_progress != null)
            {
                _feedback = LibraryWidgets.Label("PassFeedback", transform, "", 32f, LibraryTheme.Colors.TextSecondary,
                    alignment: TextAlignmentOptions.Center);
                LibraryWidgets.Place(_feedback.rectTransform, Vector2.one * .5f, Vector2.one * .5f,
                    new Vector2(0, -136), new Vector2(1100, 64));
            }
            Refresh();
        }

        private TextMeshProUGUI RateLabel(string name)
        {
            TextMeshProUGUI label = LibraryWidgets.Label(name, transform, string.Empty, 96f, LibraryTheme.Colors.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.Center);
            label.raycastTarget = false;
            LibraryUi.Stretch(label.rectTransform);
            return label;
        }

        private void LateUpdate() => Refresh(Time.unscaledDeltaTime);

        internal void Refresh(float seconds = 0f)
        {
            if (_controls == null) return;
            if (!_controls.Switching) _shownRate = double.NaN;
            else if (double.IsNaN(_shownRate))
            {
                // A switch opens on the rate just played, already in place.
                _shownRate = _controls.Rate;
                _rate.text = Format(_shownRate);
                _previous.text = string.Empty;
                if (_progress != null)
                {
                    string status = !_progress.Passed ? L.T("未达标") : _progress.Streak == 0
                        ? L.T("连续达标 2 遍，提速") : L.N("连续达标 {0} 遍", "连续达标 {0} 遍", _progress.Streak);
                    string pass = L.N("第 {0} 遍", "第 {0} 遍", _progress.Passes);
                    _feedback.text = L.T("{0}  ·  {1}  ·  {2}", pass,
                        _progress.LastAccuracy.GetValueOrDefault().ToString("P1", CultureInfo.InvariantCulture), status);
                }
                _roll = 1f;
            }
            else if (_controls.Rate != _shownRate)
            {
                _shownRate = _controls.Rate;
                _previous.text = _rate.text;
                _rate.text = Format(_shownRate);
                _roll = 0f;
            }
            else _roll = Mathf.Min(1f, _roll + seconds / ROLL_SECONDS);

            float t = _roll * _roll * (3f - 2f * _roll);
            _previous.rectTransform.anchoredPosition = new Vector2(0f, ROLL_DISTANCE * t);
            _previous.alpha = 1f - t;
            _rate.rectTransform.anchoredPosition = new Vector2(0f, -ROLL_DISTANCE * (1f - t));
            _rate.alpha = t;
            _group.alpha = _controls.SwitchOpacity;
        }

        private static string Format(double rate) =>
            ((float)rate).ToString("0.###", CultureInfo.InvariantCulture) + "x";
    }
}
