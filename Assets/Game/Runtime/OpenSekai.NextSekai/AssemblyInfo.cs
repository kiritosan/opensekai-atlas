using System.Runtime.CompilerServices;

// The scene tests check the hit sounds the stage resolves (NextSekaiSoundOutput). Nothing is made public for tests.
[assembly: InternalsVisibleTo("OpenSekai.Tests.PlayMode")]

// The screenshot driver owns a live's clock while it captures frames (NextSekaiLiveController.CaptureClock).
[assembly: InternalsVisibleTo("OpenSekai.Editor")]
