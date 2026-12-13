using System;
using System.Linq;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Scoring;
using Sekai;
using Sekai.Live;

namespace OpenSekai.App.UI
{
    internal sealed class CompanionPreferences
    {
        internal sealed class Interaction
        {
            public LiveCompanionPose Pose { get; set; }
            public int Voice { get; set; }
            public string Line { get; set; }
        }

        public bool FreePosition { get; set; }
        public float X { get; set; } = .85f;
        public float Y { get; set; } = .4f;
        public int Size { get; set; }
        public int Transparency { get; set; }
        public bool Mirrored { get; set; }
        public bool Zoned { get; set; }
        public Interaction[] Zones { get; set; } =
        {
            new() { Pose = LiveCompanionPose.Hello, Voice = 4 },
            new() { Pose = LiveCompanionPose.Celebrate, Voice = 1 },
            new() { Pose = LiveCompanionPose.Coach, Voice = 5 }
        };

        internal int EventAt(float y) => Zoned ? y >= .67f ? 4 : y >= .33f ? 5 : 6 : 1;
        internal const int IDLE = 7;
        internal const int RESULTS = 10;
        public bool IdleEnabled { get; set; }
        public Interaction[] Extras { get; set; } =
        {
            new() { Pose = LiveCompanionPose.Hello, Voice = 4 },
            new() { Pose = LiveCompanionPose.Celebrate, Voice = 1 },
            new() { Pose = LiveCompanionPose.Coach, Voice = 5 },
            new() { Pose = LiveCompanionPose.AllPerfect, Voice = 6 },
            new() { Pose = LiveCompanionPose.FullCombo, Voice = 2 },
            new() { Pose = LiveCompanionPose.Celebrate, Voice = 1 },
            new() { Pose = LiveCompanionPose.Coach, Voice = 5 },
            new() { Pose = LiveCompanionPose.Clear, Voice = 1 },
            new() { Pose = LiveCompanionPose.Failure, Voice = 3 },
            new() { Pose = LiveCompanionPose.Coach, Voice = 5 }
        };

        internal Interaction ActionAt(int index) => index < 4 ? Events[index] :
            index < IDLE ? Zones[index - 4] : Extras[index - IDLE];

        internal void ResetLayout()
        {
            FreePosition = Mirrored = false;
            Size = Transparency = 0;
            X = .85f;
            Y = .4f;
        }

        public bool Pinned { get; set; }
        public int Quality { get; set; }
        public Interaction[] Events { get; set; } =
        {
            new() { Pose = LiveCompanionPose.Hello },
            new() { Pose = LiveCompanionPose.Celebrate, Voice = 1 },
            new() { Pose = LiveCompanionPose.Coach, Voice = 5 },
            new() { Pose = LiveCompanionPose.Memory, Voice = 6 }
        };

        internal bool Valid => (uint)Quality < 3 && Events?.Length == 4 &&
            Zones?.Length == 3 && Extras?.Length == 10 && (uint)Size < 4 && (uint)Transparency < 4 &&
            X >= 0 && X <= 1 && Y >= 0 && Y <= 1 && Events.Concat(Zones).Concat(Extras).All(e => e != null && (uint)e.Pose <= (uint)LiveCompanionPose.Memory && (uint)e.Voice <= 6 && !(e.Line?.Length > 30));

        internal bool Light(int memory, int processors) => Quality == 2 ||
            (Quality == 0 && ((memory > 0 && memory <= 4096) || (processors > 0 && processors <= 4)));

        internal static string Feedback(TrainingProgress log, DateTime day)
        {
            if (log.MasteryDay == day && log.MasteredToday > 0)
                return $"今天已经掌握 {log.MasteredToday} 个片段，试试放回整曲吧。";
            var recent = log.Recent.FirstOrDefault();
            if (recent == null) return "完成一次普通手动演奏，我就能给你训练建议。";
            if (recent.TimingCount >= 30 && Math.Abs(recent.Mean) >= 5)
                return $"上一局平均偏{(recent.Mean < 0 ? "早" : "晚")} {Math.Abs(recent.Mean):F1} ms，先看看偏移趋势吧。";
            var problem = log.Problems().FirstOrDefault(x => !x.Latest.Mastered && x.Times > 1);
            return problem.Latest == null ? "看看今天的训练清单，选一个目标吧。" :
                $"有片段已入选错题本 {problem.Times} 次，试试自适应练习吧。";
        }
    }

    internal sealed class CompanionIdle
    {
        private float _elapsed;
        private int _step;

        internal int Advance(float seconds, bool reset, System.Random random)
        {
            if (reset || seconds > 2)
            {
                _elapsed = 0;
                _step = 0;
                return -1;
            }
            _elapsed += seconds;
            if (_step >= 3 || _elapsed < (_step == 2 ? 180 : 45 * (_step + 1))) return -1;
            return ++_step == 3 ? CompanionPreferences.IDLE + 2 : CompanionPreferences.IDLE + random.Next(2);
        }
    }

    internal sealed class CompanionPreset
    {
        public MaterialPackConfiguration Packs { get; set; }
        public CompanionPreferences Preferences { get; set; }
        public LiveSettingData.CompanionDisplayType Display { get; set; }
        public LiveSettingData.CompanionLayerType Layer { get; set; }
        public float Scale { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public bool Voice { get; set; }
        public float Volume { get; set; }

        internal static CompanionPreset Capture(MaterialPackConfiguration packs, CompanionPreferences preferences,
            LiveSettingData live) => new()
        {
            Packs = packs.Copy(), Preferences = preferences, Display = live.CompanionDisplay,
            Layer = live.CompanionLayer, Scale = live.CompanionScale, X = live.CompanionPositionX,
            Y = live.CompanionPositionY, Voice = live.CompanionVoiceEnabled, Volume = live.CompanionVoiceVolume
        };

        internal void Apply(LiveSettingData live)
        {
            live.CompanionDisplay = Display;
            live.CompanionLayer = Layer;
            live.CompanionScale = Scale;
            live.CompanionPositionX = X;
            live.CompanionPositionY = Y;
            live.CompanionVoiceEnabled = Voice;
            live.CompanionVoiceVolume = Volume;
        }
    }
}
