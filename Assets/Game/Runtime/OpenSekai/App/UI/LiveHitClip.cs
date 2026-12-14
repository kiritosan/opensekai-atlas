using System;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Localization;
using UnityEngine;
using UnityEngine.Networking;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// A live hit sound read into a clip of its own, for the menu pages: the slot of the resource pack
    /// configuration a live would get now, or else the game's own file (<c>StreamingAssets/sound</c>, which
    /// a delivered sound pack replaces). The caller owns the clip.
    /// </summary>
    internal static class LiveHitClip
    {
        private const string BUILTIN_FOLDER = "sound/live/tap_se/live_se_key/";

        /// <summary>
        /// Pack slot <paramref name="slot"/> (such as <c>audio.perfect</c>), or the built-in cue
        /// <paramref name="cue"/>; null when neither can be read or <paramref name="abandoned"/> turns true.
        /// </summary>
        internal static async UniTask<AudioClip> LoadAsync(string slot, string cue, string logTag, Func<bool> abandoned)
        {
            AudioClip clip = await FromPackAsync(slot, logTag, abandoned) ?? await BuiltinAsync(cue, logTag, abandoned);
            if (clip != null && abandoned())
            {
                UnityEngine.Object.Destroy(clip);
                return null;
            }

            return clip;
        }

        private static async UniTask<AudioClip> FromPackAsync(string slot, string logTag, Func<bool> abandoned)
        {
            MaterialPackStore store = null;
            bool captured = false;
            try
            {
                store = await MaterialPackStore.OpenSharedAsync();
                if (abandoned()) return null;
                // Held while the file is read, as a live holds it: no write can change it meanwhile.
                MaterialPackBindings bindings = store.Capture();
                captured = true;
                MaterialAudioBinding binding = bindings.Audio.FirstOrDefault(b => b.Slot == slot && b.Source != null);
                if (binding == null) return null;

                string path = binding.Path;
                MaterialAudioSlot media = binding.Media;
                var (wave, samples) = await Task.Run(() =>
                {
                    byte[] bytes = MaterialPackArchive.ReadVerified(path, media.Hash);
                    MaterialPackWave read = MaterialPackWave.Read(bytes);
                    return (read, read.Decode(bytes, media.Start, media.End));
                });
                if (abandoned()) return null;
                AudioClip clip = AudioClip.Create(media.File, samples.Length / wave.Channels, wave.Channels, wave.Rate, false);
                if (!clip.SetData(samples, 0))
                {
                    UnityEngine.Object.Destroy(clip);
                    throw new InvalidOperationException(L.T("无法写入音效采样。"));
                }

                return clip;
            }
            catch (Exception e)
            {
                // Nothing awaits this load, so every failure ends here rather than going unseen.
                Debug.LogWarning(logTag + " 无法读取资源包的 " + slot + "，改用内置音效：" + e.Message);
                return null;
            }
            finally
            {
                if (captured) store.Release();
            }
        }

        private static async UniTask<AudioClip> BuiltinAsync(string cue, string logTag, Func<bool> abandoned)
        {
            if (abandoned()) return null;
            string path = Application.streamingAssetsPath.TrimEnd('/', '\\') + "/" + BUILTIN_FOLDER + cue + ".wav";
            // On Android the file sits inside the package and is read through its jar: URL.
            string url = path.Contains("://") ? path : new Uri(path).AbsoluteUri;
            try
            {
                using (UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(url, AudioType.WAV))
                {
                    UnityWebRequestAsyncOperation operation = request.SendWebRequest();
                    while (!operation.isDone)
                    {
                        await UniTask.Yield(PlayerLoopTiming.Update);
                    }

                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        throw new InvalidOperationException(request.error);
                    }

                    return DownloadHandlerAudioClip.GetContent(request);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning(logTag + " 无法读取内置音效 " + cue + "：" + e.Message);
                return null;
            }
        }
    }
}
