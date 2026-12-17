using System;
using System.Security.Cryptography;
using System.Text;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Looks at the clipboard as the game opens and each time it comes back to the front. When the
    /// player is on the home page, in 段位 or in 服务器 and the clipboard holds a shared 段位 or a
    /// Sonolus level link they do not have yet, a <see cref="ClipboardPrompt"/> says what was found
    /// and asks whether to go there; taking it, the owner opens 段位's 粘贴段位 card or the server's
    /// level page on it. Each clipboard text is offered once, and text the game copied itself
    /// (<see cref="Copy"/>) is never offered. The 识别剪贴板 setting turns it off.
    /// </summary>
    internal sealed class ClipboardImport : MonoBehaviour
    {
        internal enum Place
        {
            /// <summary>Somewhere that is not offered to, or a card is open there: keep the look for a place that is.</summary>
            Elsewhere,

            /// <summary>On its way to a page (the splash, a page opening): look again next frame.</summary>
            Waiting,
            Home,
            Dan,
            Server
        }

        private const string SEEN_KEY = "clipboard.seen";

        /// <summary>Reads the clipboard; a test puts its own text here.</summary>
        internal static Func<string> Read = () => GUIUtility.systemCopyBuffer;

        private static bool _launchLooked;

        /// <summary>Where the player is now.</summary>
        internal Func<Place> Where;

        /// <summary>True when a 段位 with this id is already saved.</summary>
        internal Func<DanDefinition, bool> IsSaved;

        /// <summary>A shared 段位 to offer, from where the player is.</summary>
        internal Action<Place, string> OfferDan;

        /// <summary>A level (server and level name) to offer, from where the player is.</summary>
        internal Action<Place, SonolusServerAddress, string> OfferLevel;

        private bool _pending;
        private ClipboardPrompt _prompt;

        /// <summary>The prompt, once something was found; for tests.</summary>
        internal ClipboardPrompt Prompt => _prompt;

        /// <summary>The Android back key: closes the prompt. False when it is not open.</summary>
        internal bool TryHandleBack()
        {
            if (_prompt == null || !_prompt.IsOpen) return false;
            UiSound.Play(UiCue.Close);
            _prompt.Close();
            return true;
        }

        /// <summary>Copies <paramref name="text"/> to the clipboard; coming back to the game does not offer it.</summary>
        internal static void Copy(string text)
        {
            GUIUtility.systemCopyBuffer = text;
            MarkSeen(text);
        }

        /// <summary>Takes <paramref name="text"/> as offered already: coming back to the game does not offer it again.</summary>
        internal static void MarkSeen(string text) => PlayerPrefs.SetString(SEEN_KEY, Fingerprint(text));

        /// <summary>
        /// The first Sonolus level link in <paramref name="text"/> (on its own or among other words): the link as
        /// written, its server and the level's name. False when there is none. What the clipboard is offered on, and
        /// what the server part's 粘贴谱面链接 card reads.
        /// </summary>
        internal static bool TryFindLevel(string text, out string link, out SonolusServerAddress address, out string levelName)
        {
            foreach (string found in DanCopy.LevelLinks(text))
            {
                if (!SonolusServerAddress.TryParse(found, out address, out levelName, out _)) continue;
                link = found;
                return true;
            }

            link = null;
            address = null;
            levelName = null;
            return false;
        }

        /// <summary>Forgets what was offered and that the game has opened, for tests.</summary>
        internal static void ResetForTests()
        {
            PlayerPrefs.DeleteKey(SEEN_KEY);
            _launchLooked = false;
        }

        /// <summary>Looks at the clipboard at the next chance, as when the game comes back to the front.</summary>
        internal void LookSoon() => _pending = true;

        private void Start()
        {
            // The first home of a run is the game opening; later ones are returns from a live.
            if (_launchLooked) return;
            _launchLooked = true;
            _pending = true;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (focused) _pending = true;
        }

        private void Update()
        {
            if (!_pending || Where == null || (_prompt != null && _prompt.IsOpen)) return;
            Place place = Where();
            // A link copied while the library or the shop was in front is offered once the player is back
            // where it can be (X-G9), not dropped.
            if (place == Place.Waiting || place == Place.Elsewhere) return;
            _pending = false;
            // Off in the settings, the clipboard is not read at all.
            if (Sekai.ApplicationLocalSettings.LoadFromStorage().DetectClipboard) Look();
        }

        private void Look()
        {
            string text;
            try
            {
                text = Read();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Clipboard] Could not read the clipboard: " + e.Message);
                return;
            }

            if (string.IsNullOrWhiteSpace(text)) return;
            string fingerprint = Fingerprint(text);
            if (PlayerPrefs.GetString(SEEN_KEY, string.Empty) == fingerprint) return;
            PlayerPrefs.SetString(SEEN_KEY, fingerprint);

            if (DanCopy.IsShareText(text))
            {
                DanDefinition definition;
                try
                {
                    definition = DanDefinition.Parse(text);
                }
                catch (FormatException)
                {
                    return;
                }

                if (IsSaved != null && IsSaved(definition)) return;
                Ask(L.T("检测到段位"), L.T("「{0}」  ·  {1}", definition.Label, DanCopy.Shape(definition)),
                    L.T("剪贴板里有一份段位分享文本。要打开「粘贴段位」查看曲目和规则，并保存到本机吗？"), L.T("查看段位"), LibraryIcon.Download,
                    at => OfferDan?.Invoke(at, text));
                return;
            }

            if (!TryFindLevel(text, out _, out SonolusServerAddress address, out string name)) return;
            if (SonolusLevelInstaller.Shared.FindPlayableInstalled(address, name) != null) return;
            Ask(L.T("检测到谱面链接"), address.Host + "  ·  " + name,
                L.T("剪贴板里有一个 Sonolus 谱面链接。要打开它的谱面页面吗？可以在那里试听、临时游玩或下载到曲库。"), L.T("打开谱面"), LibraryIcon.Play,
                at => OfferLevel?.Invoke(at, address, name));
        }

        /// <summary>Shows the prompt; taking it goes from wherever the player is then.</summary>
        private void Ask(string title, string subtitle, string message, string go, LibraryIcon icon, Action<Place> offer)
        {
            _prompt ??= new ClipboardPrompt(transform);
            _prompt.Show(title, subtitle, message, go, icon, () =>
            {
                Place now = Where();
                if (now == Place.Home || now == Place.Dan || now == Place.Server) offer(now);
            });
        }

        private void OnDestroy() => _prompt?.Dispose();

        private static string Fingerprint(string text)
        {
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes((text ?? string.Empty).Trim()));
            var builder = new StringBuilder(16);
            for (int i = 0; i < 8; i++) builder.Append(hash[i].ToString("x2"));
            return builder.ToString();
        }
    }
}
