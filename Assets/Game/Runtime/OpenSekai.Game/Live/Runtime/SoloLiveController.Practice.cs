using System.Collections.Generic;
using OpenSekai.Shared.Playback;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Sekai.Core.Live
{
    public partial class SoloLiveController
    {
        private PracticePlan PracticePlan => (BootData as FreeLiveBootData)?.Practice;
        private PracticePlayback _practice;
        // The same three counts an ordinary live shows when it leaves its pause.
        private const double RESUME_COUNTDOWN_SECONDS = 3d;
        // What the plan built for this take; a clip that starts over builds it again.
        private readonly List<GameObject> _practiceViews = new List<GameObject>();
        // The rates this take went through, for the result page.
        private double _rateLow = 1d;
        private double _rateHigh = 1d;

        private void StartPractice()
        {
            ClearPracticeViews();
            var music = BootData.MusicData;
            var boot = (FreeLiveBootData)BootData;
            var plan = PracticePlan;
            double start = plan.UseClipLeadIn
                ? ChartPatternAnalysis.StartBeforeHolds(music.MusicScore, plan.StartSeconds)
                : plan.StartSeconds;
            _practice = new PracticePlayback(plan, boot.PracticeMinimum, boot.PracticeMaximum,
                () => music.AudioToChartTime(currentMusicTimeMs / 1000d),
                PracticeJump, PracticeRate, PracticeBoundary, PracticeHold, PracticeContinue, QuitPractice,
                RESUME_COUNTDOWN_SECONDS, () => LiveViewExt.Countdown(_liveViews), PracticeJump, start);
            _rateLow = double.PositiveInfinity;
            _rateHigh = double.NegativeInfinity;
            _practice.Restart();
            int before = transform.childCount;
            plan.CreateControls(transform, _practice);
            for (int i = before; i < transform.childCount; i++) _practiceViews.Add(transform.GetChild(i).gameObject);
            _liveLogic.Input.PracticeInputArea = GetComponentInChildren<IPracticeInputArea>();
        }

        /// <summary>
        /// A practice bar starts where an ordinary live's info page goes away and ends where its
        /// result effect plays, on the same millisecond clock, so both modes cover the same span.
        /// </summary>
        internal void AlignPracticeRange()
        {
            if (PracticePlan == null || BootData is not FreeLiveBootData boot) return;
            // Keep the validated full-file bounds for saved clips and their picker.
            if (!PracticePlan.RecordResult && boot.PracticeMaximum > boot.PracticeMinimum) return;
            var music = BootData.MusicData;
            boot.AlignPracticeRange(music.AudioToChartTime(TimelineStartMs / 1000d),
                music.AudioToChartTime(ResultEffectMs / 1000d));
        }

        private void ClearPracticeViews()
        {
            foreach (GameObject view in _practiceViews)
                if (view != null) Destroy(view);
            _practiceViews.Clear();
        }

        // Ends the take in hand before the live starts over: its rate, its audio and its views.
        private void EndPracticeTake()
        {
            if (_practice == null) return;
            ResetPracticeRate();
            ClearPracticeViews();
            _practice = null;
        }

        private void PausePractice()
        {
            if (PracticePlan.Kind == PracticePlanKind.Pick || _practice.Paused || _practice.Completed) return;
            // Once the take has left (a skipped outro, a quit) the result effect plays; nothing opens over it.
            if (state == LiveControllerState.Finish) return;
            _practice.TogglePause();
            if (PracticePlan.Kind != PracticePlanKind.Clip) return;
            // A clip is played as written, so it pauses like any live: resume, start over, leave.
            _pauseOverlay ??= OpenSekai.Shared.UI.LivePauseMenus.Create(transform);
            _pauseOverlay.Show(BuildPauseInfo(), ResumePractice, Retry, () =>
            {
                _pauseOverlay.Hide();
                _practice?.Quit();
            });
        }

        private void ResumePractice()
        {
            _pauseOverlay?.Hide();
            if (_practice.Paused) _practice.TogglePause();
        }

        protected override void OnBackKey()
        {
            if (_practice == null) base.OnBackKey();
            else if (state == LiveControllerState.Finish) return;
            else if (PracticePlan.Kind == PracticePlanKind.Pick)
            {
                var cancel = new BaseEventData(EventSystem.current);
                foreach (GameObject view in _practiceViews)
                    if (ExecuteEvents.Execute(view, cancel, ExecuteEvents.cancelHandler)) return;
                _practice.Quit();
            }
            else if (PracticePlan.Kind == PracticePlanKind.Clip)
            {
                if (_practice.Paused) ResumePractice();
                else PausePractice();
            }
            else _practice.TogglePause();
        }

        private void QuitPractice()
        {
            if (state == LiveControllerState.Finish) return;
            if (PracticePlan.RecordResult)
            {
                _retiredByPlayer = !_practice.Completed;
                result = _retiredByPlayer ? 1 : 3;
                // A finished take holds its result effect as an ordinary live does before the fade.
                PreExit(0f, _retiredByPlayer ? 0f : RESULT_EFFECT_HOLD_SECONDS);
                return;
            }
            state = LiveControllerState.Finish;
            if (PracticePlan.Kind == PracticePlanKind.Clip)
            {
                result = 1;
                SetFinish(0f, 0f, FINISH_FADE_SECONDS, null);
                return;
            }
            Exit();
        }
    }
}
