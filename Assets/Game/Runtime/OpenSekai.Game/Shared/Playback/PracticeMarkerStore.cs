using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using OpenSekai.Shared.Storage;
using UnityEngine;

namespace OpenSekai.Shared.Playback
{
    /// <summary>
    /// The places a player marked on a chart's practice bar, in chart seconds, kept per chart hash
    /// so the next practice of the same chart shows them again.
    /// </summary>
    public sealed class PracticeMarkerStore
    {
        /// <summary>A chart keeps at most this many; past it the markers only overlap on the bar.</summary>
        public const int MAX_MARKS = 64;
        private static readonly object _fileLock = new object();
        private readonly string _path;
        public PracticeMarkerStore(string path) => _path = path;
        public static PracticeMarkerStore Shared => new PracticeMarkerStore(PracticeFiles.PathFor("practice-markers.json"));

        /// <summary>The chart's markers in ascending order; empty when it has none.</summary>
        public List<double> Load(string chartHash)
        {
            lock (_fileLock)
            {
                var marks = ReadAll().TryGetValue(chartHash ?? string.Empty, out List<double> saved) && saved != null
                    ? new List<double>(saved) : new List<double>();
                marks.RemoveAll(seconds => !double.IsFinite(seconds));
                marks.Sort();
                if (marks.Count > MAX_MARKS) marks.RemoveRange(MAX_MARKS, marks.Count - MAX_MARKS);
                return marks;
            }
        }

        /// <summary>Replaces the chart's markers; an empty list forgets the chart.</summary>
        public void Save(string chartHash, IReadOnlyCollection<double> marks)
        {
            if (string.IsNullOrEmpty(chartHash)) return;
            lock (_fileLock)
            {
                Dictionary<string, List<double>> all = ReadAll();
                if (marks == null || marks.Count == 0)
                {
                    if (!all.Remove(chartHash)) return;
                }
                else
                {
                    all[chartHash] = new List<double>(marks);
                }
                AtomicFile.WriteAllText(_path, JsonConvert.SerializeObject(all, Formatting.Indented));
            }
        }

        // Markers are a convenience. A file that cannot be read starts over instead of
        // taking the pause controls down with it.
        private Dictionary<string, List<double>> ReadAll()
        {
            try
            {
                if (File.Exists(_path))
                    return JsonConvert.DeserializeObject<Dictionary<string, List<double>>>(File.ReadAllText(_path))
                        ?? new Dictionary<string, List<double>>();
            }
            catch (JsonException) { }
            catch (IOException) { }
            return new Dictionary<string, List<double>>();
        }
    }
}
