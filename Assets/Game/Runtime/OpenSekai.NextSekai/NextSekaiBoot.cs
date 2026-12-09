using Sekai;

namespace OpenSekai.NextSekai.Live
{
    /// <summary>What the dynamic-stage live needs from the library: the level, the music and the player's settings.</summary>
    public sealed class NextSekaiBootData
    {
        public SonolusLevel Level { get; set; }

        /// <summary>The registered in-game BGM cue (SongPackage.AudioCueName); null plays without music.</summary>
        public string MusicCueName { get; set; }

        /// <summary>The audio-file time of level second zero (LevelData bgmOffset).</summary>
        public double BgmOffset { get; set; }

        public bool IsAuto { get; set; }
        public bool IsMirror { get; set; }

        /// <summary>The player's built-in note skin, 0 or 1; the stage draws with that skin's art.</summary>
        public int NoteSkinIndex { get; set; }

        /// <summary>The player's long-note body opacity, 0 to 1 (LiveSettingData.LongNoteBodyOpacity).</summary>
        public float LongNoteOpacity { get; set; } = 1f;

        /// <summary>
        /// The player's note show rate, 0 to 1 (LiveSettingData.NoteShowRate): 1 shows the whole lane, smaller values
        /// cover that share of the top of the stage (upstream's #STAGE_COVER_VERTICAL = 1 - NoteShowRate).
        /// </summary>
        public float NoteShowRate { get; set; } = 1f;

        /// <summary>The player's note speed, 1 to 12; the engine's #NOTE_SPEED option.</summary>
        public double NoteSpeed { get; set; } = 6;

        public float AudioLatencyMs { get; set; }
        public float VisualLatencyMs { get; set; }
        public float JudgeOffsetMs { get; set; }

        /// <summary>The player's frame rate limit (FramerateUtility); 0 follows the display.</summary>
        public int FrameRateLimit { get; set; }

        /// <summary>The player's live render resolution (ScreenConfig.SupportedResolutions); 0 sizes it from the screen density.</summary>
        public int RenderResolution { get; set; }

        /// <summary>
        /// The boot the original live's views are set up with around the stage (its background, score, combo,
        /// judgement text and result effect, with the resource pack's skins); it carries no chart. The live takes
        /// it over and releases its skins. Null draws the stage alone.
        /// </summary>
        public FreeLiveBootData Views { get; set; }

        public string PackageDirectory { get; set; }
        public string Title { get; set; }
        public string Difficulty { get; set; }
        public int PlayLevel { get; set; }
        public string ChartHash { get; set; }

        public OpenSekai.Shared.Playback.PracticePlan Practice { get; set; }
        public OpenSekai.Shared.Playback.DanLiveSong DanSong { get; set; }
        public bool ConstantScroll { get; set; }
        public bool Death { get; set; }
        public bool Perfect { get; set; }
        public double PracticeMinimum { get; set; }
        public double PracticeMaximum { get; set; }

        /// <summary>Where the live goes when it ends; None stays in the scene (tests read the result there).</summary>
        public SceneManager.Scene ReturnScene { get; set; } = SceneManager.Scene.Library;
    }

    /// <summary>
    /// The handover slot between the library and the dynamic-stage scene: the App writes it before the scene
    /// change and the scene takes it on start, like FreeLiveBootData for the original engine.
    /// </summary>
    public static class NextSekaiBoot
    {
        private static NextSekaiBootData _current;

        public static void Publish(NextSekaiBootData data) => _current = data;

        public static NextSekaiBootData Peek() => _current;

        /// <summary>Restores a retained handoff if the scene has not taken this one.</summary>
        /// <returns>True when <paramref name="pending"/> was still waiting and has been withdrawn.</returns>
        public static bool RestoreIfPending(NextSekaiBootData pending, NextSekaiBootData previous)
        {
            if (pending == null || !ReferenceEquals(_current, pending)) return false;
            _current = previous;
            return true;
        }

        /// <summary>
        /// Withdraws <paramref name="pending"/> when the scene never took it (the hand-over was abandoned after the
        /// start had returned) and releases the resource pack skins its views were holding for the live.
        /// </summary>
        /// <returns>False when the scene already took it: the live owns it and its cleanup then.</returns>
        public static bool Abandon(NextSekaiBootData pending, NextSekaiBootData previous)
        {
            if (!RestoreIfPending(pending, previous)) return false;
            pending.Views?.ReleaseMaterialAudio();
            pending.Views = null;
            return true;
        }

        /// <summary>Drops whatever is waiting, releasing its views' skins; for a hand-over nobody will take.</summary>
        public static void Clear()
        {
            NextSekaiBootData stale = _current;
            _current = null;
            if (stale == null) return;
            stale.Views?.ReleaseMaterialAudio();
            stale.Views = null;
        }

        public static NextSekaiBootData Take()
        {
            var data = _current;
            _current = null;
            return data;
        }
    }
}
