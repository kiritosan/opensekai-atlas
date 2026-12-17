using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Scoring;
using Sekai;
using Sekai.Live;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    internal sealed class CompanionPreferences
    {
        internal sealed class Interaction
        {
            public int Weight { get; set; } = 1;
            public int Priority { get; set; }
            public int Cooldown { get; set; }
            public int MinScore { get; set; }
            public int MinAttempts { get; set; }
            public int PriorFailures { get; set; }
            public bool FirstClear { get; set; }
            public LiveCompanionPose Pose { get; set; }
            public int Voice { get; set; }
            public string Clip { get; set; }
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

        internal static int Period(int hour) => CompanionScript.TIME_START + (hour switch
        {
            < 5 => 0, < 11 => 1, < 14 => 2, < 18 => 3, < 22 => 4, _ => 5
        });

        internal int GreetingEvent(int hour, CompanionScript script, bool special)
        {
            int period = Period(hour);
            return !special && (Variants.ContainsKey(period) || script?.Events.ContainsKey(period) == true) ? period : 0;
        }

        internal Interaction ActionAt(int index) => index >= CompanionScript.TIME_START ?
            new Interaction { Pose = LiveCompanionPose.Hello } : index < 4 ? Events[index] :
            index < IDLE ? Zones[index - 4] : Extras[index - IDLE];

        private static readonly CompanionPreferences _defaults = new();
        public Dictionary<int, List<Interaction>> Variants { get; set; } = new();

        internal List<Interaction> Options(int index, CompanionScript script)
        {
            if (Variants.TryGetValue(index, out var local)) return local;
            var old = ActionAt(index);
            var original = _defaults.ActionAt(index);
            if (string.IsNullOrEmpty(old.Line) && old.Pose == original.Pose && old.Voice == original.Voice &&
                script != null && script.Events.TryGetValue(index, out var options))
                return options.Select(o => new Interaction { Pose = (LiveCompanionPose)o.Pose, Voice = o.Voice, Clip = o.Clip, Line = o.Line,
                    Weight = o.Weight, Priority = o.Priority, Cooldown = o.Cooldown, MinScore = o.MinScore,
                    MinAttempts = o.MinAttempts, PriorFailures = o.PriorFailures, FirstClear = o.FirstClear }).ToList();
            return new List<Interaction> { old };
        }

        internal List<Interaction> Edit(int index, CompanionScript script)
        {
            if (!Variants.TryGetValue(index, out var local))
                Variants[index] = local = Options(index, script).Select(o =>
                    new Interaction { Pose = o.Pose, Voice = o.Voice, Clip = o.Clip, Line = o.Line,
                    Weight = o.Weight, Priority = o.Priority, Cooldown = o.Cooldown, MinScore = o.MinScore,
                    MinAttempts = o.MinAttempts, PriorFailures = o.PriorFailures, FirstClear = o.FirstClear }).ToList();
            return local;
        }

        internal void ResetEvent(int index)
        {
            Variants.Remove(index);
            var old = ActionAt(index);
            var original = _defaults.ActionAt(index);
            old.Pose = original.Pose;
            old.Voice = original.Voice;
            old.Line = null;
        }

        internal void ResetLayout()
        {
            FreePosition = Mirrored = false;
            Size = Transparency = 0;
            X = .85f;
            Y = .4f;
        }

        internal sealed class Performance
        {
            public CompanionPerformanceMode Mode { get; set; }
            public int Start { get; set; }
            internal Performance Copy() => new() { Mode = Mode, Start = Start };
        }

        public Dictionary<string, Performance> Performances { get; set; } = new();

        internal Performance ForOutfit(string id, int stages)
        {
            var copy = Performances.TryGetValue(id, out var saved) ? saved.Copy() : new Performance();
            copy.Start = Math.Clamp(copy.Start, 0, stages);
            return copy;
        }

        public bool Pinned { get; set; }
        public CompanionVoices Voices { get; set; } = new();
        public int PreviewFps { get; set; }
        public List<string> FavoriteOutfits { get; set; } = new();
        public Interaction[] Events { get; set; } =
        {
            new() { Pose = LiveCompanionPose.Hello },
            new() { Pose = LiveCompanionPose.Celebrate, Voice = 1 },
            new() { Pose = LiveCompanionPose.Coach, Voice = 5 },
            new() { Pose = LiveCompanionPose.Memory, Voice = 6 }
        };

        internal bool Valid => Performances != null && Performances.Count <= 256 &&
            Performances.All(p => p.Key.Length is > 0 and <= 260 && p.Value != null &&
                (uint)p.Value.Mode <= 2 && (uint)p.Value.Start <= 8) && Voices?.Valid == true && PreviewFps is 0 or 15 or 30 or 60 &&
            FavoriteOutfits != null && FavoriteOutfits.Count <= 256 && FavoriteOutfits.All(id => !string.IsNullOrEmpty(id) && id.Length <= 128) &&
            Variants != null && Variants.All(v => (uint)v.Key < CompanionScript.LIMIT && v.Value?.Count is >= 1 and <= 8 &&
            v.Value.All(ValidAction)) && Events?.Length == 4 &&
            Zones?.Length == 3 && Extras?.Length == 10 && (uint)Size < 4 && (uint)Transparency < 4 &&
            X >= 0 && X <= 1 && Y >= 0 && Y <= 1 && Events.Concat(Zones).Concat(Extras).All(ValidAction);

        private static bool ValidAction(Interaction e) => e != null && (uint)e.Pose <= (uint)LiveCompanionPose.Memory &&
            e.Weight is >= 1 and <= 100 && e.Priority is >= 0 and <= 100 &&
                    (uint)e.Cooldown <= 86400 && (uint)e.MinScore <= 1000000 &&
                    (uint)e.MinAttempts <= 10000 && (uint)e.PriorFailures <= 10000 && (uint)e.Voice <= 6 && !(e.Line?.Length > 30) && (e.Clip == null || CompanionScript.IsClip(e.Clip));



        internal static string Feedback(TrainingProgress log, DateTime day)
        {
            if (log.MasteryDay == day && log.MasteredToday > 0)
                return L.T("今天已经掌握 {0} 个片段，试试放回整曲吧。", log.MasteredToday);
            var recent = log.Recent.FirstOrDefault();
            if (recent == null) return L.T("完成一次普通手动演奏，我就能给你训练建议。");
            if (recent.TimingCount >= 30 && Math.Abs(recent.Mean) >= 5)
                return L.T("上一局平均偏{0} {1} ms，先看看偏移趋势吧。",
                    recent.Mean < 0 ? L.T("早") : L.T("晚"), Math.Abs(recent.Mean).ToString("F1", CultureInfo.InvariantCulture));
            var problem = log.Problems().FirstOrDefault(x => !x.Latest.Mastered && x.Times > 1);
            return problem.Latest == null ? L.T("看看今天的训练清单，选一个目标吧。") :
                L.T("有片段已入选错题本 {0} 次，试试自适应练习吧。", problem.Times);
        }
    }

    internal sealed class CompanionPicker
    {
        private readonly Random _random = new();
        private readonly int[] _last = new int[CompanionScript.LIMIT];

        private readonly Dictionary<(int, int), double> _ready = new();
        private string _identity;

        internal CompanionPreferences.Interaction Pick(CompanionPreferences prefs, CompanionScript script, int index,
            int score = 0, int attempts = 0, int failures = 0, bool first = false, string identity = "", double now = 0)
        {
            if (_identity != identity)
            {
                _identity = identity;
                _ready.Clear();
                Array.Clear(_last, 0, _last.Length);
            }
            var options = prefs.Options(index, script);
            var pool = Enumerable.Range(0, options.Count).Where(i =>
            {
                var o = options[i];
                return score >= o.MinScore && attempts >= o.MinAttempts && failures >= o.PriorFailures &&
                    (!o.FirstClear || first) && (!_ready.TryGetValue((index, i), out double until) || now >= until);
            }).ToList();
            if (pool.Count == 0) return prefs.ActionAt(index);
            int best = pool.Max(i => options[i].Priority);
            pool.RemoveAll(i => options[i].Priority < best);
            if (pool.Count > 1) pool.Remove(_last[index] - 1);
            int roll = _random.Next(pool.Sum(i => options[i].Weight));
            int next = pool.First(i => (roll -= options[i].Weight) < 0);
            _last[index] = next + 1;
            if (options[next].Cooldown > 0) _ready[(index, next)] = now + options[next].Cooldown;
            return options[next];
        }
    }

    internal sealed class CompanionQueue
    {
        private readonly Queue<int> _waiting = new();
        private double _until;
        private int _priority;

        internal bool Request(int index, int priority, double now)
        {
            if (now < _until && priority <= _priority)
            {
                if (priority > 10 && _waiting.Count < 3 && !_waiting.Contains(index)) _waiting.Enqueue(index);
                return false;
            }
            _priority = priority;
            _until = now + 2;
            return true;
        }

        internal int Next(double now) => now >= _until && _waiting.Count > 0 ? _waiting.Dequeue() : -1;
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
        public bool Mirror { get; set; }
        public float Opacity { get; set; } = 1f;
        public float Scale { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public bool Voice { get; set; }
        public float Volume { get; set; }

        internal static CompanionPreset Capture(MaterialPackConfiguration packs, CompanionPreferences preferences,
            LiveSettingData live) => new()
        {
            Packs = packs.Copy(), Preferences = preferences, Display = live.CompanionDisplay,
            Mirror = live.CompanionMirror, Opacity = live.CompanionOpacity,
            Layer = live.CompanionLayer, Scale = live.CompanionScale, X = live.CompanionPositionX,
            Y = live.CompanionPositionY, Voice = live.CompanionVoiceEnabled, Volume = live.CompanionVoiceVolume
        };

        internal void Apply(LiveSettingData live)
        {
            live.CompanionDisplay = Display;
            live.CompanionLayer = Layer;
            live.CompanionMirror = Mirror;
            live.CompanionOpacity = Opacity;
            live.CompanionScale = Scale;
            live.CompanionPositionX = X;
            live.CompanionPositionY = Y;
            live.CompanionVoiceEnabled = Voice;
            live.CompanionVoiceVolume = Volume;
        }
    }
}
