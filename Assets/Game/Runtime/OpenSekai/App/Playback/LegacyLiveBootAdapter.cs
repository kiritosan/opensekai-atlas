using System;
using Sekai;
using Sekai.Live;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Playback;

namespace OpenSekai.App.Playback
{
    /// <summary>Maps package metadata and already-converted notes into the retained Live boot types.</summary>
    internal static class LegacyLiveBootAdapter
    {
        /// <summary>
        /// <paramref name="deckId"/> comes from the caller: this adapter is pure mapping, and reading the
        /// player-data singleton here was the last static the start path reached for.
        /// </summary>
        internal static FreeLiveBootData Create(PlaySession session, int deckId)
        {
            PlayRequest request = session.Request;
            SongPackage entry = session.Package;
            MusicScore score = session.Chart.Score;
            LiveSettingData settings = session.Settings;
            MasterMusicDifficulty difficulty = CreateDifficulty(entry, score);
            MusicCategory category = ResolveCategory(settings);
            var boot = new FreeLiveBootData(entry.MusicId, difficulty.musicDifficulty, 0, deckId,
                LivePlayMode.Free, LiveMusicData.CollaborationModeState.Off, category)
            {
                LiveEventData = new LiveEventData(Array.Empty<IngameLotterySkill>(), Array.Empty<IngameComboCutin>(), deckId, request.IsAuto),
                LiveSettingData = settings,
                MaterialAudio = session.MaterialAudio,
                ComboSkin = session.ComboSkin,
                JudgmentSkin = session.JudgmentSkin,
                HitFxSkin = session.HitFxSkin,
                BackgroundSkin = session.BackgroundSkin,
                ResultFxSkin = session.ResultFxSkin,
                HudSkin = session.HudSkin,
                LaneSkin = session.LaneSkin,
                NoteSkin = session.NoteSkin,
                MVQualityType = settings.QualityType,
                MusicCategory = category,
                IsAuto = request.IsAuto,
                Practice = request.Practice,
                IsCustomMusicScore = true,
                IsOfficialMusicScore = false,
                ReturnScreenType = MenuScreenType.MusicScoreMakerTop,
                ReturnScene = request.ReturnScene,
                canSkipDisplayMusicInfo = false,
                ReleaseTransitionBeforeMusicStart = true,
                CustomMusicScoreId = entry.Manifest.id,
                CustomMusicScorePath = entry.RootDirectory,
                TemporaryJacketData = request.TemporaryPackage?.CoverData,
                CustomMusicScoreTitle = entry.Manifest.scoreTitle,
                CustomMusicScoreAuthorName = entry.Manifest.userName,
                CustomMusicScoreCollaborationLabel = entry.Manifest.collaborationLabel
            };
            boot.MusicData.Music = CreateMusic(entry);
            boot.MusicData.Difficulty = difficulty;
            boot.MusicData.Vocal = CreateVocal(entry);
            boot.MusicData.Score = new MasterPlayLevelScore
            {
                liveType = LiveType.solo.ToString(),
                playLevel = entry.Manifest.playLevel
            };
            boot.MusicData.IsTestPlay = false;
            boot.MusicData.IsUseCustomScore = true;
            boot.MusicData.CustomPlayLevel = entry.Manifest.playLevel;
            boot.MusicData.MusicScore = score;
            boot.MusicData.StartMusicTimeMs = 0L;
            boot.MusicData.NativeBgmOffsetSeconds = session.Chart.NextRush?.BgmOffset;
            boot.MusicData.PlayStartEffectEnabled = !settings.SkipsCustomMusicScoreMusicInfo &&
                (request.Practice == null || request.Practice.Kind != PracticePlanKind.Pick);
            return boot;
        }

        /// <summary>
        /// The boot a dynamic-stage live sets the original live's views up with: the background, the HUD and the
        /// result effect, with the resource pack's skins (<paramref name="material"/>, which it takes over; null
        /// for the built-in ones). It has no chart: the stage engine plays the level and feeds the views its score.
        /// </summary>
        internal static FreeLiveBootData CreateStageViews(PlayRequest request, SongPackage entry, LiveSettingData settings,
            MaterialAudioPreparation material, int deckId)
        {
            MusicCategory category = ResolveCategory(settings);
            var difficulty = new MasterMusicDifficulty
            {
                id = MasterMusicDifficulty.INVALID_ID,
                musicId = entry.MusicId,
                musicDifficulty = DifficultyName(entry),
                playLevel = entry.Manifest.playLevel,
            };
            var boot = new FreeLiveBootData(entry.MusicId, difficulty.musicDifficulty, 0, deckId,
                LivePlayMode.Free, LiveMusicData.CollaborationModeState.Off, category)
            {
                LiveEventData = new LiveEventData(Array.Empty<IngameLotterySkill>(), Array.Empty<IngameComboCutin>(), deckId, request.IsAuto),
                LiveSettingData = settings,
                MaterialAudio = material?.Audio,
                ComboSkin = material?.Combo,
                JudgmentSkin = material?.Judgment,
                HitFxSkin = material?.HitFx,
                BackgroundSkin = material?.Background,
                ResultFxSkin = material?.ResultFx,
                HudSkin = material?.Hud,
                LaneSkin = material?.Lane,
                NoteSkin = material?.Notes,
                MVQualityType = settings.QualityType,
                MusicCategory = category,
                IsAuto = request.IsAuto,
                Practice = request.Practice,
                DanSong = request.DanSong,
                IsCustomMusicScore = true,
                IsOfficialMusicScore = false,
                ReturnScene = request.ReturnScene,
                canSkipDisplayMusicInfo = false,
                CustomMusicScoreId = entry.Manifest.id,
                CustomMusicScorePath = entry.RootDirectory,
                TemporaryJacketData = request.TemporaryPackage?.CoverData,
                CustomMusicScoreTitle = entry.Manifest.scoreTitle,
                CustomMusicScoreAuthorName = entry.Manifest.userName,
                CustomMusicScoreCollaborationLabel = entry.Manifest.collaborationLabel
            };
            boot.MusicData.Music = CreateMusic(entry);
            boot.MusicData.Difficulty = difficulty;
            boot.MusicData.Vocal = CreateVocal(entry);
            boot.MusicData.Score = new MasterPlayLevelScore
            {
                liveType = LiveType.solo.ToString(),
                playLevel = entry.Manifest.playLevel
            };
            boot.MusicData.IsUseCustomScore = true;
            boot.MusicData.CustomPlayLevel = entry.Manifest.playLevel;
            // The song's info page, as before an ordinary live (except the clip range picker); the stage's run-in starts once it is gone.
            boot.MusicData.PlayStartEffectEnabled = !settings.SkipsCustomMusicScoreMusicInfo &&
                (request.Practice == null || request.Practice.Kind != PracticePlanKind.Pick);
            return boot;
        }

        internal static MusicCategory ResolveCategory(LiveSettingData settings)
        {
            return settings?.UsesCustomMusicScore2DMVBackground == true ? MusicCategory.mv_2d : MusicCategory.image;
        }

        internal static MasterMusicDifficulty CreateDifficulty(SongPackage entry, MusicScore score)
        {
            return new MasterMusicDifficulty
            {
                id = MasterMusicDifficulty.INVALID_ID,
                musicId = entry.MusicId,
                musicDifficulty = DifficultyName(entry),
                playLevel = entry.Manifest.playLevel,
                totalNoteCount = LiveUtility.CalculateTotalComboCount(score)
            };
        }

        private static string DifficultyName(SongPackage entry)
        {
            string difficulty = entry.Manifest.musicDifficultyType;
            return string.IsNullOrWhiteSpace(difficulty) || string.Equals(difficulty, "none", StringComparison.OrdinalIgnoreCase)
                ? "master" : difficulty.ToLowerInvariant();
        }

        internal static MasterMusic CreateMusic(SongPackage entry)
        {
            return new MasterMusic
            {
                id = entry.MusicId,
                title = entry.Manifest.title,
                lyricist = entry.Manifest.lyricist,
                composer = entry.Manifest.composer,
                arranger = entry.Manifest.arranger,
                assetbundleName = entry.AudioCueName,
                fillerSec = entry.Manifest.fillerSec,
                secForMusicScoreMaker = entry.MusicDurationSec,
                isAvailableForMusicScoreMaker = true
            };
        }

        internal static MasterMusicVocal CreateVocal(SongPackage entry)
        {
            return new MasterMusicVocal
            {
                id = 0,
                musicId = entry.MusicId,
                musicVocalType = MusicVocalType.original_song.ToString(),
                caption = entry.Manifest.singer,
                assetbundleName = entry.AudioCueName
            };
        }
    }
}
