using System;
using System.Collections;
using System.IO;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.NextSekai.Live;
using Sekai;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.EditorTools.Screenshots
{
    /// <summary>
    /// Live shots of charts the Next SEKAI engine plays (dynamic stages, and charts the original engine refuses).
    /// PlayService sends them to the NextSekaiLive scene; the driver holds that live's clock as it holds the original
    /// live's: the music never plays, the timeline moves by whole milliseconds, fast-forwarded in 100 ms steps up to
    /// <c>lead</c> seconds before each time and stepped at <c>fps</c> from there, so every frame has the same history.
    /// The hit effects are the original live's, seeded as for its shots (<see cref="StartMotionClock"/>).
    /// </summary>
    internal sealed partial class ScreenshotDriver
    {
        private bool _stageTaken;

        /// <summary>
        /// Arms the Next SEKAI live for a capture before the run starts: the driver's clock, and the shot's options
        /// set on the boot the live takes, as <see cref="StartLive"/> sets them on the original live's.
        /// </summary>
        private void ArmStageCapture(Shot shot, bool infoPage)
        {
            _stageTaken = false;
            NextSekaiLiveController.CaptureClock = true;
            NextSekaiLiveController.CaptureBoot = boot =>
            {
                _stageTaken = true;
                FreeLiveBootData views = boot.Views;
                if (views == null) return;
                views.LiveSettingData.CustomMusicScoreMusicInfoDisplayMode = infoPage
                    ? LiveSettingData.MUSIC_INFO_DISPLAY_MODE_CUSTOM_SCORE
                    : LiveSettingData.MUSIC_INFO_DISPLAY_MODE_SKIP;
                views.MusicData.PlayStartEffectEnabled = infoPage;
                ApplySharedLiveOptions(shot, views.LiveSettingData);
            };
        }

        private static void DisarmStageCapture()
        {
            NextSekaiLiveController.CaptureClock = false;
            NextSekaiLiveController.CaptureBoot = null;
        }

        private IEnumerator StageShot(Shot shot, NextSekaiLiveController live, float frame)
        {
            if (shot.to.HasValue) throw new InvalidOperationException("Sequences of a Next SEKAI live are not supported; list the times.");
            yield return WaitUntil(() => live == null || live.CaptureStarted, "the Next SEKAI live to start");
            if (live == null) throw new InvalidOperationException("The Next SEKAI live ended before it started.");
            // Park the timeline on a whole millisecond, as StartLiveClock parks the original live's.
            long nowMs = (long)Math.Ceiling(live.CaptureTimelineSeconds * 1000.0 - 1e-6);
            live.CaptureTimelineSeconds = nowMs / 1000.0;
            LiveMotion.CaptureSongSeconds = nowMs / 1000f;
            yield return new WaitForEndOfFrame();
            long startMs = nowMs;
            double frameMs = 1000d * frame;
            foreach (double seconds in CaptureTimes(shot, 30f))
            {
                long targetMs = (long)Math.Round(seconds * 1000d);
                long leadMs = (long)Math.Round(Mathf.Max(0f, shot.lead) * 1000d);
                long playFromMs = Math.Max(targetMs - leadMs, nowMs);
                string note = targetMs < startMs
                    ? "the live starts at " + (startMs / 1000d).ToString("0.000") + " s (first note minus the lead-in); this is its first frame"
                    : null;
                int frameIndex = 0;
                while (nowMs < targetMs)
                {
                    if (live == null || live.CaptureFinished && live.IsFinished)
                        throw new InvalidOperationException("The chart was over before " + seconds + " s.");
                    long next = nowMs < playFromMs
                        ? Math.Min(nowMs + (long)(FAST_FORWARD_STEP * 1000f), playFromMs)
                        : Math.Min(targetMs, Math.Max(nowMs + 1, playFromMs + (long)Math.Round(++frameIndex * frameMs)));
                    yield return StageStep(live, nowMs, next);
                    nowMs = next;
                }

                CaptureFrame(shot, FileStem(shot, (float)seconds), "music " + (nowMs / 1000d).ToString("0.000") + "s (Next SEKAI)",
                    note, nowMs / 1000f);
            }
        }

        /// <summary>One frame from <paramref name="fromMs"/> to <paramref name="toMs"/> on the audio file's timeline.</summary>
        private static IEnumerator StageStep(NextSekaiLiveController live, long fromMs, long toMs)
        {
            Time.captureDeltaTime = Math.Max(1L, toMs - fromMs) / 1000f;
            live.CaptureTimelineSeconds = toMs / 1000.0;
            LiveMotion.CaptureSongSeconds = toMs / 1000f;
            yield return new WaitForEndOfFrame();
        }

        /// <summary>
        /// The player's way to a pack: import its ZIP and apply the preset it brings (预设 mode), with the request's
        /// note speed and brightness. The reference the editor's request (<see cref="PrepareEditorPreview"/>) is
        /// held against.
        /// </summary>
        /// <summary>
        /// A scratch library for one run. Kept short: an installed pack sits under its 64-character digest, and a pack's
        /// own deep names (notes-1/textures/noteskin/notes_flick_arrow_crtcl_06_diagonal.png) passed Windows' 260-character
        /// path limit under the editor's temporary cache folder.
        /// </summary>
        private static string NewPreviewStoreRoot() =>
            Path.Combine(Path.GetTempPath(), "osp", Guid.NewGuid().ToString("N").Substring(0, 12));

        private async UniTask<MaterialPackStore> PreparePlayerPack(ShotRequest.PlayerPack player)
        {
            _previewStoreRoot = NewPreviewStoreRoot();
            var store = new MaterialPackStore(_previewStoreRoot);
            var pack = await store.ImportAsync(player.File);
            store.ApplyPreset(pack.PackId, pack.Digest, store.List().Revision);
            _previewDigest = pack.Digest;
            return store;
        }
    }
}
