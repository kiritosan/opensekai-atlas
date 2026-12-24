using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Charts;
using OpenSekai.Infrastructure.Charts;
using OpenSekai.Infrastructure.Packages;
using Sekai;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.App.UI
{
    internal sealed partial class DjSession
    {
        private CancellationTokenSource _tempoLoad;
        private MusicScoreInfo[] _menuTempo;
        private DjSoloClock _menuClock;
        private double _previewOffset;
        private double _respondAfter;
        private bool _partnerTurn;

        private void RespondToSelection()
        {
            double now = Time.unscaledTimeAsDouble;
            if (now < _respondAfter) return;
            var actor = _partnerTurn ? _partner : _portrait;
            if (actor == null) return;
            actor.Pose(_partnerTurn ? "body_happy" : "body_uphand");
            _partnerTurn = !_partnerTurn;
            _respondAfter = now + .72;
        }

        private void CancelTempo()
        {
            _tempoLoad?.Cancel();
            _tempoLoad?.Dispose();
            _tempoLoad = null;
            _menuTempo = null;
            _menuClock = default;
        }

        private void FollowTempo(SongPackageItem item)
        {
            CancelTempo();
            _tempoLoad = new CancellationTokenSource();
            ReadTempo(item, _tempoLoad.Token).Forget();
        }

        private async UniTask ReadTempo(SongPackageItem item, CancellationToken token)
        {
            try
            {
                // Skip intermediate selections when paging quickly. Never read charts on the UI thread.
                await UniTask.Delay(240, ignoreTimeScale: true, cancellationToken: token);
                var config = new ChartConversionSettings(ResourceCatalog.LiveBundleConfig.Load());
                var result = await UniTask.RunOnThreadPool(() =>
                {
                    var package = item.Entry;
                    if (RuntimeChartLoader.IsNextRushChart(package))
                    {
                        var chart = RuntimeChartLoader.Load(package, config, false, false);
                        return (Tempo: chart.Score.musicScoreInfoArray,
                            Offset: (double)(chart.NextRush?.BgmOffset ?? package.Manifest.fillerSec));
                    }
                    var document = ChartFileReader.Read(package, config);
                    return (Tempo: ChartTimeline.ConvertMusicScoreInfo(document?.MusicScoreEventDataList),
                        Offset: (double)package.Manifest.fillerSec);
                }, cancellationToken: token);
                token.ThrowIfCancellationRequested();
                _previewOffset = result.Offset;
                _menuTempo = result.Tempo;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e) { Debug.LogWarning($"DJ preview tempo: {e.Message}"); }
        }

        internal static double PreviewBeat(ref DjSoloClock clock, MusicScoreInfo[] tempo, double seconds)
        {
            clock.ShowLeft(seconds, tempo);
            // Extrapolate the first tempo through the audio lead-in, including negative beats.
            return seconds < 0 ? seconds * clock.Bpm / 60 : clock.Position;
        }

        internal static float Pulse(double beat)
        {
            if (double.IsNaN(beat)) return 0;
            float tail = 1 - (float)(beat - Math.Floor(beat));
            return tail * tail * tail;
        }

        private void TickLobby()
        {
            if (_phase == Phase.Live) return;
            double beat = double.NaN;
            if (_phase == Phase.Menu)
            {
                if (_preview.IsAudible && _menuTempo != null)
                    beat = PreviewBeat(ref _menuClock, _menuTempo, _preview.PlaybackSeconds - _previewOffset);
                AnimateRecords(Pulse(beat));
            }
            _portrait?.Tick(Time.unscaledDeltaTime, beat, _menuClock.Bpm);
            _partner?.Tick(Time.unscaledDeltaTime, beat, _menuClock.Bpm);
        }
    }
}
