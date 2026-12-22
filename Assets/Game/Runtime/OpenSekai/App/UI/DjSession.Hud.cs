using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed partial class DjSession
    {
        private TextMeshProUGUI _combo;
        private RectTransform _verdict;

        private void BuildHud(RectTransform highway, DjLayout layout)
        {
            _combo = null;
            _verdict = null;
            if (_theme["dj.lane.hud"] == null)
            {
                Label(_stage, L.Keep("SCORE   /   COMBO"), .46f, .949f, .8f, .992f, 18, _muted);
                _score = Label(_stage, "0     /     0", .46f, .872f, .8f, .951f, 37, Color.white);
                _feedback = Label(highway, "", layout.Left, .65f, layout.Right, .78f, 35, DjBoard.Mint);
                return;
            }

            void Art(Transform parent, string slot, float x, float y, float right, float top)
            {
                var texture = _theme[slot];
                if (texture == null) return;
                var rect = LibraryUi.CreateRect(slot, parent);
                Area(rect, x, y, right, top);
                var image = rect.gameObject.AddComponent<RawImage>();
                image.raycastTarget = false;
                image.texture = texture;
                if (slot == "dj.lane.badge" || slot == "dj.lane.gem")
                {
                    var fit = rect.gameObject.AddComponent<AspectRatioFitter>();
                    fit.aspectRatio = texture.width / (float)texture.height;
                    fit.aspectMode = AspectRatioFitter.AspectMode.WidthControlsHeight;
                }
            }

            TextMeshProUGUI Counter(float x, float right, string title, string motif, Color32 tint)
            {
                var root = LibraryUi.CreateRect(title, _stage);
                Area(root, x, .878f, right, .991f);
                Art(root, motif, 0, .23f, .15f, .75f);
                Art(root, "dj.lane.hud", .15f, .025f, .99f, .085f);
                Label(root, title, .15f, .63f, 1, 1, 18, tint);
                var value = Label(root, "0", .15f, .06f, 1, .69f, 39, Color.white);
                Gradient(value, tint);
                return value;
            }

            _score = Counter(.455f, .646f, L.Keep("SCORE"), "dj.lane.gem", new Color32(144, 220, 255, 255));
            _combo = Counter(.654f, .796f, L.Keep("COMBO"), "dj.lane.badge", new Color32(255, 160, 239, 255));
            var plate = LibraryWidgets.Panel("Verdict", _stage, 24, new Color32(42, 31, 65, 225));
            plate.raycastTarget = false;
            _verdict = plate.rectTransform;
            Area(_verdict, .201f, .885f, .441f, .983f);
            Art(_verdict, "dj.lane.hud", .09f, .02f, .91f, .105f);
            Art(_verdict, "dj.lane.trim", .025f, .21f, .092f, .81f);
            Art(_verdict, "dj.lane.trim", .908f, .21f, .975f, .81f);
            Art(_verdict, "dj.lane.badge", .105f, .31f, .20f, .73f);
            _feedback = Label(_verdict, "", .21f, .08f, .90f, .98f, 42, Color.white);
            _feedback.fontStyle = FontStyles.Bold | FontStyles.Italic;
            _verdict.gameObject.SetActive(false);
        }

        private static void Gradient(TextMeshProUGUI label, Color32 tint)
        {
            label.enableVertexGradient = true;
            label.colorGradient = new VertexGradient(Color.white, Color.white, tint, tint);
        }

        private void RefreshHud()
        {
            if (_combo == null)
            {
                _score.SetText("{0}     /     {1}", (float)_run.Score, (float)_run.Combo);
                _feedback.color = _run.Last == DjGrade.Miss ? DjBoard.Pink : DjBoard.Mint;
                return;
            }
            _score.SetText("{0}", (float)_run.Score);
            _combo.SetText("{0}", (float)_run.Combo);
            _verdict.gameObject.SetActive(true);
            Gradient(_feedback, _run.Last switch
            {
                DjGrade.Perfect => new Color32(255, 153, 252, 255),
                DjGrade.Great => new Color32(126, 216, 255, 255),
                DjGrade.Good => new Color32(151, 248, 221, 255),
                _ => new Color32(255, 99, 122, 255)
            });
        }
    }
}
