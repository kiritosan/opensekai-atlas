using System.Runtime.CompilerServices;

// The test assemblies need the internal PlaybackSettingsSnapshot constructor and a few internal
// conversion helpers. Nothing is made public for the sake of tests.
[assembly: InternalsVisibleTo("OpenSekai.Tests.EditMode")]
[assembly: InternalsVisibleTo("OpenSekai.Tests.PlayMode")]
[assembly: InternalsVisibleTo("OpenSekai.Editor")]

// The dynamic-stage live (OpenSekai.NextSekai) runs inside the original live's sound, views and practice
// machinery. This grants it every internal member of the assembly, not only what it uses; what it uses is:
// - sound: SoundManager.ExistsLiveCue, PlayHoldLoop, PlayIngameSEOneShot, ScheduleIngameEnd;
//   LiveSoundDefine.NextRushFallbackCue;
// - views and hit effects: LiveFrontView.TapEffect, LongTapEffect, EffectCamera, ClearPracticeFrame;
//   TapEffectView.PlayDynamicHit, PlayDynamicEmptyLane; LongTapEffectView.ReserveDynamicHold,
//   RenderDynamicHold, ReleaseDynamicHold; HitFxScreenMap; LiveUtility.EFFECT_LANE_WIDTH;
//   LiveConfig.HasVisualLatency;
// - practice and the run: PracticePlayback, PracticeRateHistory, DanLiveSong.BindRetire;
// - the views' boot: FreeLiveBootData.ReleaseMaterialAudio (its skins and the pack's sounds).
// Narrowing it to a port means public facades over these in a dozen files on both sides. Until then a new use
// from OpenSekai.NextSekai goes on this list, and nothing is made public for its sake.
[assembly: InternalsVisibleTo("OpenSekai.NextSekai")]
