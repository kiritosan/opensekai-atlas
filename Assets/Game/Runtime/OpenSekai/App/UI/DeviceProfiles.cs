using System;
using Newtonsoft.Json;
using OpenSekai.Shared.Live.Simulation;
using Sekai;
using UnityEngine;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    internal sealed class DeviceProfile
    {
        public float Audio { get; set; }
        public float Visual { get; set; }
        public float Judge { get; set; }
        public float Speed { get; set; }
        public float ShowRate { get; set; }
        public float Scale { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public int FrameRate { get; set; }

        internal static DeviceProfile Capture(LiveSettingData data) => new()
        {
            Audio = data.AudioLatencyMs, Visual = data.VisualLatencyMs, Judge = data.JudgeOffsetMs,
            Speed = data.NoteSpeed, ShowRate = data.NoteShowRate, Scale = data.StageScale,
            X = data.StageOffsetX, Y = data.StageOffsetY, FrameRate = data.FrameRateLimit
        };

        internal void Apply(LiveSettingData data)
        {
            data.AudioLatencyMs = TimingCompensation.ClampAudioLatency(Audio);
            data.VisualLatencyMs = TimingCompensation.ClampVisualLatency(Visual);
            data.JudgeOffsetMs = TimingCompensation.ClampJudgeOffset(Judge);
            data.NoteSpeed = float.IsFinite(Speed) ? Math.Clamp(Speed, .5f, 12f) : 6;
            data.NoteShowRate = float.IsFinite(ShowRate) ? Math.Clamp(ShowRate, 0, 1) : 1;
            data.StageScale = Scale;
            data.StageOffsetX = X;
            data.StageOffsetY = Y;
            data.FrameRateLimit = FrameRate;
        }
    }

    internal static class DeviceProfiles
    {
        private const string KEY = "atlas.device.v1.";
        internal static string[] Names { get; } = new[] { L.Mark("手机"), L.Mark("平板"), L.Mark("有线"), L.Mark("蓝牙") };

        internal static DeviceProfile Read(int index)
        {
            try { return JsonConvert.DeserializeObject<DeviceProfile>(PlayerPrefs.GetString(KEY + index)); }
            catch (JsonException) { return null; }
        }

        internal static void Save(int index, LiveSettingData data)
        {
            PlayerPrefs.SetString(KEY + index, JsonConvert.SerializeObject(DeviceProfile.Capture(data)));
            PlayerPrefs.Save();
        }
    }
}
