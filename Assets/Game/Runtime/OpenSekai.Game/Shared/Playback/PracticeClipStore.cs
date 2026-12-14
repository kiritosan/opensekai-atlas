using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Storage;
using UnityEngine;

namespace OpenSekai.Shared.Playback
{
    public sealed class PracticeClip
    {
        public string Id;
        public string ChartKey;
        public string Song;
        public double From;
        public double? To;
        public PracticeTemplate Template;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool UseClipLeadIn;
    }

    public sealed class PracticeClipStore
    {
        private static readonly object _fileLock = new object();
        private readonly string _path;
        public PracticeClipStore(string path) => _path = path;
        public static PracticeClipStore Shared => new PracticeClipStore(PracticeFiles.PathFor("practice-clips.json"));

        public List<PracticeClip> Load() { lock (_fileLock) return ReadClips(out _); }

        /// <summary>
        /// The clips that can be played. A record missing its id, chart or sequence is left out with a
        /// warning, so one bad record does not hide the rest or block saving (X-G9); a file that is not
        /// a list of clips at all still fails.
        /// </summary>
        private List<PracticeClip> ReadClips(out int skipped)
        {
            skipped = 0;
            if (!File.Exists(_path)) return new List<PracticeClip>();
            var clips = JsonConvert.DeserializeObject<List<PracticeClip>>(File.ReadAllText(_path));
            if (clips == null) throw new InvalidDataException(L.T("无法读取已保存的剪辑。"));
            skipped = clips.RemoveAll(c => c?.Template == null || string.IsNullOrEmpty(c.Id) || string.IsNullOrEmpty(c.ChartKey));
            if (skipped > 0) Debug.LogWarning("[Clips] Left out " + skipped + " unreadable clip(s) in " + _path);
            return clips;
        }

        /// <summary>Writes <paramref name="clips"/>, first keeping the file as it was beside it when it held records left out.</summary>
        private void Write(List<PracticeClip> clips, int skipped)
        {
            if (skipped > 0) File.Copy(_path, _path + ".bad", overwrite: true);
            AtomicFile.WriteAllText(_path, JsonConvert.SerializeObject(clips, Formatting.Indented));
        }

        public void Save(PracticeClip clip)
        {
            lock (_fileLock)
            {
                var clips = ReadClips(out int skipped);
                int index = clips.FindIndex(c => c.Id == clip.Id);
                if (index < 0) clips.Add(clip);
                else clips[index] = clip;
                Write(clips, skipped);
            }
        }

        /// <summary>Removes the clip with <paramref name="id"/>; the file is left alone when there is none.</summary>
        public void Delete(string id)
        {
            lock (_fileLock)
            {
                var clips = ReadClips(out int skipped);
                if (clips.RemoveAll(c => c.Id == id) == 0) return;
                Write(clips, skipped);
            }
        }
    }
}
