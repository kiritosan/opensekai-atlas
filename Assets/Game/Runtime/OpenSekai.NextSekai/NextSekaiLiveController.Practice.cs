using System;
using System.Collections.Generic;
using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.UI;
using Sekai;
using Sekai.Core.Live;
using UnityEngine;
using UnityEngine.EventSystems;

namespace OpenSekai.NextSekai.Live
{
    public sealed partial class NextSekaiLiveController
    {
        private PracticePlan PracticePlan => _boot?.Practice;
        private PracticePlayback _practice;
        private readonly List<GameObject> _practiceViews = new List<GameObject>();
        private double _rateLow = 1d;
        private double _rateHigh = 1d;
        private double _practiceMinimum;
        private double _practiceMaximum;

        internal IPracticeControls PracticeControls => _practice;

        private void StartPractice()
        {
            ClearPracticeViews();
            _practice = new PracticePlayback(PracticePlan, _practiceMinimum, _practiceMaximum,
                () => _timeline - _boot.BgmOffset,
                PracticeJump, PracticeRate, PracticeBoundary, PracticeHold, PracticeContinue, QuitPractice,
                RESUME_COUNTDOWN_SECONDS, () => _views?.CountDown());
            _rateLow = double.PositiveInfinity;
            _rateHigh = double.NegativeInfinity;
            _practice.Restart();
            int before = transform.childCount;
            PracticePlan.CreateControls(transform, _practice);
            for (int i = before; i < transform.childCount; i++) _practiceViews.Add(transform.GetChild(i).gameObject);
            if (_input != null) _input.PracticeInputArea = GetComponentInChildren<IPracticeInputArea>();
        }

        private void AlignPracticeRange()
        {
            if (PracticePlan == null) return;
            // The clip editor uses the complete audio file, including silence beyond the normal result effect.
            if (!PracticePlan.RecordResult && _boot.PracticeMaximum > _boot.PracticeMinimum)
            {
                _practiceMinimum = _boot.PracticeMinimum;
                _practiceMaximum = _boot.PracticeMaximum;
                return;
            }

            _practiceMinimum = _timelineSpan.StartSeconds - _boot.BgmOffset;
            _practiceMaximum = Math.Max(_practiceMinimum, _timelineSpan.ResultEffectSeconds - _boot.BgmOffset);
        }

        private void ClearPracticeViews()
        {
            foreach (GameObject view in _practiceViews)
            {
                if (view != null) Destroy(view);
            }

            _practiceViews.Clear();
            if (_input != null) _input.PracticeInputArea = null;
        }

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
            if (_phase == Phase.Finished) return;
            _practice.TogglePause();
            if (PracticePlan.Kind != PracticePlanKind.Clip) return;

            _pauseMenu ??= LivePauseMenus.Create(transform);
            LivePauseInfo info = _views != null ? _views.PauseInfo() : new LivePauseInfo { Title = _boot.Title, IsAuto = _boot.IsAuto };
            _pauseMenu.Show(info, ResumePractice, Retry, () =>
            {
                _pauseMenu.Hide();
                _practice?.Quit();
            });
        }

        private void ResumePractice()
        {
            _pauseMenu?.Hide();
            if (_practice != null && _practice.Paused) _practice.TogglePause();
        }

        private void OnPracticeBackKey()
        {
            if (_phase == Phase.Finished || _practice == null) return;
            if (PracticePlan.Kind == PracticePlanKind.Pick)
            {
                var cancel = new BaseEventData(EventSystem.current);
                foreach (GameObject view in _practiceViews)
                {
                    if (view != null && ExecuteEvents.Execute(view, cancel, ExecuteEvents.cancelHandler)) return;
                }

                _practice.Quit();
            }
            else if (PracticePlan.Kind == PracticePlanKind.Clip)
            {
                if (_practice.Paused) ResumePractice();
                else PausePractice();
            }
            else
            {
                _practice.TogglePause();
            }
        }

        private void QuitPractice()
        {
            if (_phase == Phase.Finished || _practice == null) return;
            if (PracticePlan.RecordResult)
            {
                _retiredByPlayer = !_practice.Completed;
                Finish(_retiredByPlayer ? PlayResultKind.Retired : PlayResultKind.Completed);
                return;
            }

            _retiredByPlayer = true;
            Finish(PlayResultKind.Retired);
        }

        private void SkipPracticeIntro()
        {
            HideSkip();
            double target = _timelineSpan.IntroSkipTargetSeconds;
            if (_phase != Phase.Active || _practice == null || !_practice.IsPlaying || _timeline >= target) return;
            PracticeJump(target - _boot.BgmOffset, true);
        }

        private void UpdatePracticeSkip()
        {
            if (!PracticePlan.RecordResult || _practice == null) return;
            double from = _timelineSpan.OutroSkipAvailableSeconds;
            bool due = _timelineSpan.HasOutroSkip && _practice.IsPlaying
                && _timeline >= from && _timeline < _timelineSpan.ResultEffectSeconds;
            if (due && !_skipShown)
            {
                ShowSkip(SkipPracticeOutro, _timelineSpan.ResultEffectSeconds, isIntro: false);
                _practiceOutroSkip = _skipShown;
            }
            else if (!due && _practiceOutroSkip)
            {
                HideSkip();
            }
        }

        private void SkipPracticeOutro()
        {
            HideSkip();
            if (_phase != Phase.Active || _practice == null || !_practice.IsPlaying) return;
            SoundManager.Instance.StopIngame();
            _retiredByPlayer = false;
            Finish(PlayResultKind.Completed);
        }
    }
}
