using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed partial class DjSession
    {
        private double _lastNoteAt = double.NegativeInfinity;
        private double _outroStart;
        private double _outroVisual;
        private double _fadeStart;
        private bool _skipReveal;
        private bool _suppressAdvance;
        private Image _finalLight;
        private Image _curtain;
        private Image _trackShade;
        private Image _edge;
        private CanvasGroup _finishTitle;

        private void PrepareFinalLight()
        {
            _finalLight = LibraryUi.CreateImage("FinalHit", _stage, Color.clear);
            _finalLight.sprite = LibraryShapes.Glow();
            _finalLight.raycastTarget = false;
            _finalLight.enabled = false;
        }

        private void SignalLastNote()
        {
            _board.LastJudged();
            if (_run.Last == DjGrade.Miss) return;
            _lastNoteAt = Time.unscaledTimeAsDouble;
            _finalLight.enabled = true;
        }

        private void DrawFinalLight(double now)
        {
            if (double.IsNegativeInfinity(_lastNoteAt)) return;
            float t = Mathf.Clamp01((float)(now - _lastNoteAt) / .42f);
            var layout = _board.Layout;
            float height = .05f + t * .19f;
            Area(_finalLight.rectTransform, layout.Left, layout.Line - height, layout.Right, layout.Line + height);
            Color color = _run.Count(DjGrade.Miss) == 0 ? _rose : _violet;
            color.a = .85f * (1 - t) * (1 - t);
            _finalLight.color = color;
            if (t < 1) return;
            _finalLight.enabled = false;
            _lastNoteAt = double.NegativeInfinity;
        }

        private void BeginOutro(double time)
        {
            _phase = Phase.Outro;
            _outroStart = Time.unscaledTimeAsDouble;
            _outroVisual = time + _timing.VisualLatencyMs / 1000d;
            _fadeStart = double.PositiveInfinity;
            _skipReveal = _suppressAdvance = false;
            _board.Brake();
            _mixer.Stop();
            _input.ResetPointers();
            SaveScore();

            // Warm result assets while the stage still owns the performance skeletons.
            ReleaseMenuArt();
            _resultArt = true;
            _menuLoad = new CancellationTokenSource();
            LoadMenuArt(_menuLoad.Token).Forget();

            _trackShade = LibraryUi.CreateImage("ClosingTrack", _stage, _ink);
            BuildFinishTitle();
            _edge = LibraryUi.CreateImage("ClosingEdge", _stage, _rose);
            _curtain = LibraryUi.CreateImage("Fade", _stage, Color.clear);
            LibraryUi.Stretch(_curtain.rectTransform);
            _curtain.raycastTarget = true;
            var skip = LibraryWidgets.PillButton("SkipOutro", _stage, L.T("跳过"), () => CompleteOutro(true),
                160, 64, _panel, Color.white, 25, FontStyles.Bold);
            Area((RectTransform)skip.transform, .873f, .888f, .98f, .978f);
            TickOutro();
        }

        private void BuildFinishTitle()
        {
            var body = LibraryUi.CreateRect("FinishTitle", _trackShade.transform);
            LibraryUi.Stretch(body);
            _finishTitle = body.gameObject.AddComponent<CanvasGroup>();
            var glow = LibraryUi.CreateImage("Halo", body, new Color32(112, 65, 225, 92));
            glow.sprite = LibraryShapes.Glow();
            Area(glow.rectTransform, 0, .05f, 1, .95f);
            bool full = _run.Count(DjGrade.Miss) == 0 && _run.Score > 0;
            bool flawless = full && _run.Count(DjGrade.Perfect) == _run.Judged;
            string title = flawless ? L.Keep("ALL FLAWLESS") : full ? L.Keep("FULL COMBO") : L.Keep("FINISH");
            Label(body, L.Keep("ONE MORE MIX"), .12f, .696f, .88f, .778f, 22, _muted);
            var headline = Label(body, title, .047f, .45f, .953f, .68f, 82, Color.white);
            headline.fontStyle = FontStyles.Bold | FontStyles.Italic;
            Gradient(headline, _rose);
            Strip(body, .38f, .414f, .62f, .423f, _rose);
            Label(body, $"MAX COMBO    {_run.MaxCombo}", .08f, .21f, .92f, .368f, 32, Color.white);
        }

        internal static bool CanFade(double elapsed, bool complete) =>
            elapsed >= 3.2 || (elapsed >= .72 && complete);

        private void TickOutro()
        {
            double now = Time.unscaledTimeAsDouble;
            double elapsed = now - _outroStart;
            _board.Draw(_outroVisual + elapsed, 0, 1);
            DrawFinalLight(now);
            var layout = _board.Layout;
            float close = Mathf.SmoothStep(0, 1, (float)elapsed / .64f);
            float edge = Mathf.Lerp(1, layout.Line, close);
            Area(_trackShade.rectTransform, layout.Left, edge, layout.Right, 1);
            _finishTitle.alpha = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.45f, .94f, close));
            Area(_edge.rectTransform, layout.Left, edge, layout.Right, edge + .006f);
            _edge.color = Color.Lerp(_rose, _violet, close);
            if (double.IsPositiveInfinity(_fadeStart) && CanFade(elapsed, _board.FinaleComplete))
                _fadeStart = now;
            float fade = Mathf.Clamp01((float)(now - _fadeStart) / .28f);
            _curtain.color = new Color(0, 0, 0, fade);
            if (fade >= 1) CompleteOutro(false);
        }

        private void CompleteOutro(bool skip)
        {
            if (_phase != Phase.Outro) return;
            _phase = Phase.Result;
            _skipReveal = skip;
            _stage.gameObject.SetActive(false);
            StopSong();
            if (_menuArt?.Left != null) ShowLiveResult(_menuArt);
            else Result(_resultBest);
            if (!_suppressAdvance && _radio && HasNextSong) _next = Time.unscaledTimeAsDouble + 8;
        }
    }
}
