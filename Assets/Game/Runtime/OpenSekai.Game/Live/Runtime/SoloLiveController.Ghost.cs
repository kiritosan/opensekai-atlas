using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using Sekai.Live;
using UnityEngine;

namespace Sekai.Core.Live
{
    public partial class SoloLiveController
    {
        private GhostRecorder _ghostRecorder;
        private GameObject _ghostHud;

        private void BeginGhost()
        {
            if (_ghostHud != null) Destroy(_ghostHud);
            _ghostHud = null;
            _ghostRecorder = null;
            if (BootData is not FreeLiveBootData free || free.IsAuto || free.DanSong != null || free.Practice != null
                || free.ConstantScroll || free.Death || free.Perfect || free.CustomMusicScoreKey?.Length != 64)
                return;

            _ghostRecorder = new GhostRecorder(TimelineEndMs);
            if (free.Ghost != null && free.CreateGhostHud != null)
                _ghostHud = free.CreateGhostHud(transform, () =>
                {
                    LiveScore player = _liveLogic?.Score ?? default;
                    var opponent = free.Ghost.At(currentMusicTimeMs);
                    return (player.totalScore - opponent.Score, opponent.Combo);
                });
        }

        private void RecordGhost()
        {
            if (_ghostRecorder == null || _liveLogic == null) return;
            LiveScore score = _liveLogic.Score;
            if (score.totalScore is < 0 or > 1000000)
            {
                _ghostRecorder = null;
                return;
            }
            _ghostRecorder.Record(currentMusicTimeMs, score.totalScore, score.combo);
        }

        private GhostReplay FinishGhost(FreeLiveBootData free, PlayResultKind kind, LiveScore score)
        {
            if (_ghostHud != null) _ghostHud.SetActive(false);
            if (_ghostRecorder == null || _forcedFinish || kind != PlayResultKind.Completed
                || score.totalScore is < 0 or > 1000000)
                return null;
            return _ghostRecorder.Finish(currentMusicTimeMs, score.totalScore, score.combo,
                free.CustomMusicScoreKey, PlaySessionContext.RULES_VERSION);
        }
    }
}
