using LitMotion;
using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed partial class DjSession
    {
        private MotionHandle _resultReveal;
        private Sprite _resultCover;
        private int _resultBest;
        private bool _newRecord;

        private void ShowLiveResult(DjTheme art)
        {
            ClearPage();
            _page = Surface("MixResult");
            _page.GetComponent<Image>().color = new Color32(18, 18, 20, 255);
            var white = Color.white;
            var black = new Color32(10, 10, 12, 255);
            var purple = new Color32(136, 74, 247, 255);
            var manifest = Current.Entry.Manifest;
            int misses = _run.Count(DjGrade.Miss);
            int score = _run.Score;
            bool full = misses == 0 && score > 0;
            string rank = DjPortrait.Rank(score);
            TextMeshProUGUI Type(string text, float x, float y, float right, float top, float size,
                Color32 color, TextAlignmentOptions align = TextAlignmentOptions.Left)
            {
                var label = Label(_page, text, x, y, right, top, size, color, align);
                label.fontStyle = FontStyles.Bold | FontStyles.Italic;
                label.enableAutoSizing = true;
                label.fontSizeMin = 8;
                label.fontSizeMax = size;
                label.overflowMode = TextOverflowModes.Overflow;
                return label;
            }

            const float FLOOR = .085f;
            const float CEILING = .919f;
            for (int i = 1; i < 16; i++)
            {
                float x = i / 16f;
                Strip(_page, x, FLOOR, x + .0006f, CEILING, new Color32(255, 255, 255, 14));
            }
            Type("SOUND", .12f, .74f, .92f, .97f, 210, new Color32(255, 255, 255, 25), TextAlignmentOptions.Center);
            _page.gameObject.AddComponent<RectMask2D>();
            Type("RESULT", -.13f, .195f, 1.13f, .827f, 560, white, TextAlignmentOptions.Center);
            var window = LibraryUi.CreateRect("ResultActors", _page);
            Area(window, 0, FLOOR, 1, CEILING);
            _portrait = new DjPortrait(art, window, true, DjPortrait.Grade(score, misses));

            // Keep the score readable on light costumes while the characters move.
            for (int i = 0; i < 24; i++)
                Strip(_page, 0, FLOOR + i * .012f, 1, FLOOR + (i + 1) * .012f,
                    new Color32(5, 3, 14, (byte)(172 - 7 * i)));
            Strip(_page, 0, CEILING, 1, 1, black);
            Strip(_page, 0, 0, 1, FLOOR, Color.black);
            Strip(_page, .018f, .936f, .021f, .985f, purple);
            Type(_auto ? "AUTO" : _radio ? $"RADIO   {_index + 1} / {_daily.Length}" : "SINGLE",
                .03f, .951f, .2f, .997f, 29, white);
            Type($"{_keys}K   /   MIX STATION", .03f, .923f, .225f, .96f, 18, _muted);
            if (_resultCover != null)
            {
                var jacket = LibraryUi.CreateImage("Jacket", _page, white);
                jacket.sprite = _resultCover;
                jacket.preserveAspect = true;
                Area(jacket.rectTransform, .341f, .927f, .401f, .992f);
            }
            Type(LibraryModel.BuildTitle(Current), .411f, .948f, .729f, .998f, 35, white);
            Type(manifest.composer, .411f, .921f, .729f, .958f, 19, _muted);
            Strip(_page, .744f, .936f, .745f, .983f, _muted);
            Type($"Lv. {manifest.playLevel}", .757f, .923f, .9f, .996f, 41, white);
            Type("//////     MAKE SOME NOISE", .025f, .84f, .265f, .896f, 18, white);
            Type("PLAY", .145f, .683f, .263f, .738f, 35, white);
            Type("RESULT", .166f, .636f, .291f, .696f, 35, white);
            Strip(_page, .911f, .852f, .98f, .892f, white);
            Strip(_page, .912f, .854f, .979f, .89f, black);
            Type("RESULT", .913f, .852f, .978f, .892f, 22, white, TextAlignmentOptions.Center);
            bool flawless = full && _run.Count(DjGrade.Perfect) == _run.Judged;
            var sheet = full ? art[flawless ? "dj-rig/result/flawless.png" : "dj-rig/result/combo.png"] : null;
            RawImage banner = null;
            if (sheet != null)
            {
                var area = LibraryUi.CreateRect("ClearBanner", _page);
                Area(area, .726f, .73f, .995f, .794f);
                banner = area.gameObject.AddComponent<RawImage>();
                banner.raycastTarget = false;
                banner.texture = sheet;
                banner.uvRect = BannerFrame(0);
            }
            else Type(full ? "FULL COMBO" : $"COMBO  {_run.MaxCombo}", .742f, .714f, .984f, .812f,
                57, white, TextAlignmentOptions.Right);
            for (int i = 0; i < 10; i++)
            {
                float x = .125f + i * .006f;
                float y = .345f + i % 2 * .011f;
                Strip(_page, x, y, x + .006f, y + .011f, white);
            }
            Strip(_page, .214f, .355f, .35f, .356f, white);
            Type("( RESULT )", .373f, .333f, .52f, .38f, 17, white);
            void Tag(string caption, float x)
            {
                Strip(_page, x, .271f, x + .062f, .304f, white);
                Type(caption, x, .27f, x + .062f, .306f, 23, black, TextAlignmentOptions.Center);
            }
            Tag("RANK", .05f);
            Tag("SCORE", .156f);
            var rankLabel = Type(rank, .033f, .088f, .145f, .294f, 181, white);
            var digits = Type(score.ToString("N0"), .146f, .098f, .596f, .29f, 178, white);
            digits.textWrappingMode = TextWrappingModes.NoWrap;
            Type("RATE", .619f, .179f, .768f, .222f, 22, white);
            Type($"{_run.Rate:0.00}%", .611f, .103f, .802f, .197f, 63, white);
            CanvasGroup record = null;
            if (_newRecord)
            {
                Strip(_page, .464f, .134f, .588f, .171f, purple);
                var badge = (RectTransform)_page.GetChild(_page.childCount - 1);
                record = badge.gameObject.AddComponent<CanvasGroup>();
                var text = Label(badge, "NEW RECORD", 0, 0, 1, 1, 23, white);
                text.fontStyle = FontStyles.Bold | FontStyles.Italic;
            }
            var breakdown = LibraryUi.CreateRect("Breakdown", _page);
            LibraryUi.Stretch(breakdown);
            var stats = breakdown.gameObject.AddComponent<CanvasGroup>();
            Strip(breakdown, .817f, .105f, .99f, .341f, new Color32(0, 0, 0, 164));
            void Row(string name, int count, float y)
            {
                Label(breakdown, name, .83f, y, .923f, y + .032f, 20, white, TextAlignmentOptions.Left);
                Label(breakdown, count.ToString(), .923f, y, .979f, y + .032f, 20, white, TextAlignmentOptions.Right);
            }
            Row("Perfect", _run.Count(DjGrade.Perfect), .301f);
            Row("Great", _run.Count(DjGrade.Great), .269f);
            Row("Good", _run.Count(DjGrade.Good), .237f);
            Row("Miss", misses, .205f);
            Strip(breakdown, .83f, .196f, .979f, .1975f, white);
            Row("Fast", _run.Fast, .155f);
            Row("Slow", _run.Slow, .123f);
            Type($"BEST  {_resultBest:N0}     /     MAX COMBO  {_run.MaxCombo}" +
                (_radio ? $"     /     TOTAL  {_total + score:N0}" : ""), .025f, .01f, .61f, .078f, 21, _muted);
            void ActionButton(string name, string title, float x, UnityAction action)
            {
                var panel = LibraryUi.CreateImage(name, _page, black);
                Area(panel.rectTransform, x, .002f, x + .116f, .082f);
                panel.raycastTarget = true;
                var button = panel.gameObject.AddComponent<Button>();
                button.targetGraphic = panel;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                button.onClick.AddListener(action);
                UiSound.Bind(button, UiCue.Press);
                Label(panel.transform, title, .02f, 0, .98f, 1, 26, white);
            }
            var reveal = LibraryUi.CreateImage("Reveal", _page, Color.black);
            LibraryUi.Stretch(reveal.rectTransform);
            reveal.raycastTarget = false;
            int previous = -1;
            void Reveal(float time)
            {
                reveal.color = Color.Lerp(Color.black, Color.clear, time / .18f);
                stats.alpha = Mathf.Clamp01((time - .76f) / .28f);
                float progress = Mathf.Clamp01((time - .13f) / .75f);
                int displayed = Mathf.RoundToInt(score * (1 - Mathf.Pow(1 - progress, 3)));
                if (displayed != previous)
                {
                    digits.text = displayed.ToString("N0");
                    previous = displayed;
                }
                float pop = Mathf.Clamp01((time - .56f) / .28f);
                rankLabel.rectTransform.localScale = Vector3.one * (pop + .32f * Mathf.Sin(pop * Mathf.PI));
                rankLabel.alpha = pop;
                if (banner != null) banner.uvRect = BannerFrame(Mathf.FloorToInt((time - .22f) * 60));
                if (record != null) record.alpha = Mathf.Clamp01((time - .87f) / .16f);
            }

            ActionButton("Exit", L.T("退出"), .625f, Back);
            ActionButton("Retry", L.T("重试"), .75f, StartSong);
            if (HasNextSong) ActionButton("Next", L.T("下一首"), .875f, AdvanceSong);
            else ActionButton("Done", L.T("完成"), .875f, Menu);
            if (_skipReveal) { Reveal(1.25f); return; }
            Reveal(0);
            _resultReveal = LMotion.Create(0f, 1.25f, 1.25f).WithScheduler(HomeMotion.Scheduler).Bind(Reveal);
        }

        internal static Rect BannerFrame(int index)
        {
            int frame = Mathf.Clamp(index, 0, 60);
            return new Rect(frame % 4 * .25f, (15 - frame / 4) / 16f, .25f, 1 / 16f);
        }
    }
}
