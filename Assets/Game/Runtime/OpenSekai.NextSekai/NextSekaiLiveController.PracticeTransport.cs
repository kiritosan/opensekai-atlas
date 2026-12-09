using System;
using OpenSekai.Shared.Playback;
using Sekai;
using Sekai.Core.Live;
using UnityEngine;

namespace OpenSekai.NextSekai.Live
{
    public sealed partial class NextSekaiLiveController
    {
        private bool _practiceHeld;
        private double _practiceEndChart = double.PositiveInfinity;
        private double _practiceEndTimelineSeconds = double.PositiveInfinity;
        private double _practiceDspEnd = double.PositiveInfinity;
        private double _practiceOvershoot;

        internal void PracticeRate(double rate)
        {
            if (!(rate >= PracticeStep.MIN_SPEED && rate <= PracticeStep.MAX_SPEED))
                throw new ArgumentOutOfRangeException(nameof(rate));

            _rateLow = Math.Min(_rateLow, rate);
            _rateHigh = Math.Max(_rateHigh, rate);

            bool judgmentFollows = PracticePlan.JudgmentFollows;
            bool speedFollows = PracticePlan.SpeedFollows;
            double newTimeScale = judgmentFollows ? 1.0 : rate;
            double newScrollMultiplier = judgmentFollows == speedFollows ? 1.0 : (speedFollows ? rate : 1.0 / rate);

            double previousViewOffset = ViewOffsetFromTimelineSeconds;
            double previousViewLead = ViewLeadSeconds;
            _playbackRate = rate;
            _rateHistory ??= new PracticeRateHistory(rate);
            _rateHistory.Change(Time.realtimeSinceStartupAsDouble, rate);

            double engineRate = rate / newTimeScale;
            _soundOutput.EngineRate = engineRate;
            _sounds.EngineRate = engineRate;
            if (_hasMusic) SoundManager.Instance.SetIngameBgmPitch((float)rate);

            if (Math.Abs(newTimeScale - _timeScale) > 1e-9 || Math.Abs(newScrollMultiplier - _scrollMultiplier) > 1e-9
                || Math.Abs(ViewOffsetFromTimelineSeconds - previousViewOffset) > 1e-9
                || Math.Abs(ViewLeadSeconds - previousViewLead) > 1e-9)
            {
                SonolusJudgmentTally previousTally = _tally;
                var despawned = new bool[_runtime.LevelEntityCount];
                for (int e = 0; e < despawned.Length; e++)
                    despawned[e] = _runtime.StateOf(e) == SonolusPlayRuntime.STATE_DESPAWNED;

                _renderer.ClearParticles();
                BuildRuntime(newTimeScale, newScrollMultiplier, captureSnapshot: true);
                double seekChart = _timeline - _boot.BgmOffset - (_practiceHeld ? 0.0 : CurrentLogicDelaySeconds);
                SeekRuntimeAt(seekChart, _practiceEndChart, preview: _practiceHeld,
                    previousTally: previousTally, skipDespawned: despawned);
                if (_practiceHeld)
                {
                    _views?.MusicSeek(_timeline);
                    _views?.Draw(_timeline);
                }
            }

            ArmPracticeCut();
        }

        private void ResetPracticeRate()
        {
            _playbackRate = 1.0;
            _timeScale = 1.0;
            _scrollMultiplier = 1.0;
            _rateHistory = null;
            SoundManager.Instance.StopIngame();
            _practiceDspEnd = double.PositiveInfinity;
            _practiceEndTimelineSeconds = double.PositiveInfinity;
            _practiceEndChart = double.PositiveInfinity;
            _practiceHeld = false;
        }

        private void PracticeBoundary(double endChartSeconds)
        {
            _practiceEndChart = endChartSeconds;
            _practiceEndTimelineSeconds = double.IsPositiveInfinity(endChartSeconds)
                ? double.PositiveInfinity
                : endChartSeconds + _boot.BgmOffset;
            ArmPracticeCut();
        }

        private void ArmPracticeCut()
        {
            _practiceDspEnd = double.PositiveInfinity;
            if (_practiceHeld || _clockPhase != ClockPhase.Playing || !_hasMusic) return;
            double musicLengthSec = MusicLengthMs() / 1000.0;
            double end = double.IsPositiveInfinity(_practiceEndTimelineSeconds) ? musicLengthSec : _practiceEndTimelineSeconds;
            double stop = SoundManager.Instance.ScheduleIngameEnd(Math.Min(end, musicLengthSec));
            if (!double.IsPositiveInfinity(_practiceEndTimelineSeconds) && end <= musicLengthSec)
                _practiceDspEnd = stop;
        }

        private void PracticeJump(double chartSeconds, bool playing)
        {
            _timeline = chartSeconds + _boot.BgmOffset;
            _practiceOvershoot = 0.0;
            _rateHistory?.Reset(_playbackRate);
            _practiceHeld = !playing;
            _views?.ClearPracticeFrame();
            _renderer?.ClearParticles();
            _input?.Reset();

            SeekRuntimeAt(chartSeconds, _practiceEndChart, preview: !playing);
            // Held, the stage shows the exact position (SeekRuntimeAt draws it at chartSeconds); playing, it runs on
            // the view clock. The views draw at the same time as the stage.
            double viewTimeline = playing ? ViewTimelineSeconds : _timeline;
            _views?.MusicSeek(viewTimeline);
            _views?.Draw(viewTimeline);

            if (playing) PracticeContinue();
            else PracticeHold();
        }

        private void SeekRuntimeAt(double chartSeconds, double endChartSeconds, bool preview,
            SonolusJudgmentTally previousTally = null, bool[] skipDespawned = null)
        {
            double seekEngine = chartSeconds / _timeScale;
            double endEngine = double.IsPositiveInfinity(endChartSeconds)
                ? double.PositiveInfinity
                : endChartSeconds / _timeScale;

            double drawChart = preview ? chartSeconds : _timeline - _boot.BgmOffset + ViewOffsetFromTimelineSeconds;
            _runtime.Seek(seekEngine, endEngine, skipDespawned: skipDespawned, drawTime: drawChart / _timeScale);
            BindTally(previousTally != null
                ? new SonolusJudgmentTally(_runtime, previousTally, endEngine)
                : CreateTally(endEngine));
            if (previousTally == null) _views?.ResetHud(_tally.Score);
            _sounds.SeekScheduled(seekEngine, endEngine);
            _autoplay?.Seek(seekEngine, endEngine);
            _logicTime = double.NegativeInfinity;
            _justSeeked = true;

            if (preview)
                StepFrame(chartSeconds - ViewLeadSeconds, Time.realtimeSinceStartupAsDouble,
                    preview: true, force: true, cutoffWall: false, drawChart: drawChart);
        }

        private void PracticeHold()
        {
            _practiceHeld = true;
            _practiceDspEnd = double.PositiveInfinity;
            EnableGc();
            if (_hasMusic) SoundManager.Instance.Pause();
            _sounds.Pause();
            _views?.PauseViews();
        }

        private void PracticeContinue()
        {
            DisableGcForPlay(collectFirst: false);
            _practiceHeld = false;
            _lastWallTime = Time.realtimeSinceStartupAsDouble;
            _rateHistory?.Reset(_playbackRate);
            _sounds.Resume();
            _views?.ResumeViews(ViewTimelineSeconds);

            double musicLengthSec = MusicLengthMs() / 1000.0;
            if (!_hasMusic || _timeline >= musicLengthSec)
            {
                if (_hasMusic) SoundManager.Instance.StopIngame();
                _clockPhase = ClockPhase.Ended;
                return;
            }

            _clockPhase = _timeline < 0.0 ? ClockPhase.RunIn : ClockPhase.Playing;
            double playbackStart = Math.Max(0.0, _timeline);
            _preparedMusicStartMs = (long)Math.Round(playbackStart * 1000.0);
            _musicStartMs = _preparedMusicStartMs;
            SoundManager.Instance.PrepareIngameBGM(_boot.MusicCueName, (float)playbackStart);
            SoundManager.Instance.SetIngameBgmPitch((float)_playbackRate);
            if (_clockPhase == ClockPhase.Playing)
            {
                SoundManager.Instance.ResumePreparedPlaybackIngame();
                ArmPracticeCut();
            }
        }

        private void UpdatePracticeClock()
        {
            if (_practiceHeld) return;
            ClockPhase previous = _clockPhase;
            AdvanceClockCore();
            if (previous == ClockPhase.RunIn && _clockPhase == ClockPhase.Playing) ArmPracticeCut();
            _practiceOvershoot = double.IsPositiveInfinity(_practiceEndTimelineSeconds)
                ? 0.0
                : Math.Max(0.0, (_timeline - _practiceEndTimelineSeconds) / _playbackRate);
            if (!double.IsPositiveInfinity(_practiceEndTimelineSeconds))
            {
                _timeline = double.IsPositiveInfinity(_practiceDspEnd)
                    ? Math.Min(_practiceEndTimelineSeconds, _timeline)
                    : (AudioSettings.dspTime >= _practiceDspEnd
                        ? _practiceEndTimelineSeconds
                        : Math.Min(_practiceEndTimelineSeconds - 0.001, _timeline));
            }
        }

        private void FinishPracticeFrame()
        {
            double wallNow = Time.realtimeSinceStartupAsDouble;
            double late = double.IsPositiveInfinity(_practiceDspEnd)
                ? Math.Max(_practiceOvershoot, (_timeline - _practiceEndTimelineSeconds) / _playbackRate)
                : Math.Max(0.0, AudioSettings.dspTime - _practiceDspEnd);
            double cutoff = wallNow - late;
            double logicChart = _practiceEndChart - CurrentLogicDelaySeconds;
            StepFrame(logicChart, cutoff, preview: false, force: true, cutoffWall: true);
            _views?.Draw(_practiceEndTimelineSeconds + ViewOffsetFromTimelineSeconds);
        }
    }
}
