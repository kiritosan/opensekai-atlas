using System;
using System.IO;
using UnityEngine;

namespace OpenSekai.Shared.Playback
{
    public static class PracticeFiles
    {
        public static Func<string> ActiveDirectory { get; set; }
        public static string PathFor(string file) => Path.Combine(ActiveDirectory?.Invoke() ?? Application.persistentDataPath, file);
    }
}
