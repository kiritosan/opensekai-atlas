using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using OpenSekai.Shared.Localization;
using UnityEngine;
using UnityEngine.Networking;

namespace OpenSekai.Infrastructure.Sonolus
{
    /// <summary>Why a request to a Sonolus server failed, worded for the player.</summary>
    public sealed class SonolusException : Exception
    {
        public SonolusException(string message, long status = 0) : base(message)
        {
            Status = status;
        }

        /// <summary>HTTP status when available, otherwise 0.</summary>
        public long Status { get; }

        internal bool IsNetworkFailure { get; private set; }
        internal bool IsInvalidResponse { get; private set; }

        /// <summary>
        /// The server answered, but not with Sonolus data (not JSON, or JSON without what every Sonolus answer has).
        /// Unlike a limit, a busy server or a refused request, this says the address is not a Sonolus server.
        /// </summary>
        internal bool IsNotSonolusData { get; private set; }

        /// <summary>
        /// Refused here, unsent: the host asked for a pause (a 429 or 503 a moment ago) that has not run out. Nothing
        /// reached the server, so nothing that waits on a server's answer starts waiting (P2-17).
        /// </summary>
        internal bool IsLocalRefusal { get; private set; }

        /// <summary>The answer was larger than the request allowed, so it was cut off and not kept.</summary>
        internal bool IsTooLarge { get; private set; }

        /// <summary>The bytes are not MP3, OGG or WAV.</summary>
        internal bool IsNotAudio { get; private set; }

        internal static SonolusException ConnectionFailure(string error) =>
            new SonolusException(L.T("无法连接服务器，请检查网络（{0}）。", error)) { IsNetworkFailure = true };

        internal static SonolusException InvalidResponse(string message) =>
            new SonolusException(message) { IsInvalidResponse = true };

        internal static SonolusException Paused(double seconds) =>
            new SonolusException(L.N("服务器要求暂停请求，请 {0} 秒后再试（429）。", "服务器要求暂停请求，请 {0} 秒后再试（429）。",
                (long)Math.Ceiling(seconds)), 429)
            {
                IsLocalRefusal = true
            };

        internal static SonolusException TooLarge(long maxBytes) =>
            new SonolusException(L.T("资源超过大小限制（{0}）。", SonolusClient.FormatBytes(maxBytes))) { IsInvalidResponse = true, IsTooLarge = true };

        internal static SonolusException WrongPart() => InvalidResponse(L.T("服务器返回的分段与请求不符。"));

        internal static SonolusException NotAudio() =>
            new SonolusException(L.T("音乐格式无法识别（仅支持 MP3 / OGG / WAV）。")) { IsInvalidResponse = true, IsNotAudio = true };

        internal static SonolusException NotSonolusData() =>
            new SonolusException(L.T("服务器返回的不是 Sonolus 数据，请确认地址。")) { IsInvalidResponse = true, IsNotSonolusData = true };

        /// <summary>
        /// What a server page shows when a load fails: a request's own message, or, for anything else
        /// (data the parser let through that a page then could not use), a plain notice. The latter is
        /// logged, since it is a gap to close rather than the server's doing alone.
        /// </summary>
        internal static string MessageOf(Exception exception)
        {
            if (exception is SonolusException sonolus)
            {
                return sonolus.Message;
            }

            Debug.LogException(exception);
            return L.T("服务器返回了无法识别的数据。");
        }
    }

    /// <summary>What a range request brought back: some bytes of a resource and where they start in it.</summary>
    internal readonly struct SonolusRange
    {
        internal SonolusRange(byte[] bytes, long start, long total, string url = null)
        {
            Bytes = bytes;
            Start = start;
            Total = total;
            Url = url;
        }

        internal byte[] Bytes { get; }

        /// <summary>Where <see cref="Bytes"/> start in the resource: 0 for a server that sent the whole of it.</summary>
        internal long Start { get; }

        /// <summary>The whole resource's length; -1 when the server did not say.</summary>
        internal long Total { get; }

        /// <summary>The address that answered, after any redirects: the next range can be asked for there directly.</summary>
        internal string Url { get; }

        /// <summary>Whether these bytes run to the end of the resource.</summary>
        internal bool ReachesEnd => Total >= 0 && Start + Bytes.Length >= Total;
    }

    /// <summary>
    /// Reads a Sonolus server's level endpoints anonymously: the server card, the level home page
    /// with its sections and search forms, paged lists and searches, one level's details, its
    /// community comments and leaderboards, and resource bytes. Every call can be cancelled and
    /// times out; failures surface as <see cref="SonolusException"/> with a Chinese message.
    /// Requests run on Unity's thread through <see cref="UnityWebRequest"/>.
    /// </summary>
    public sealed class SonolusClient
    {
        /// <summary>Asked of the server for text it localizes, in the interface's language; servers fall back to English.</summary>
        public static string Localization => L.Language.SonolusCode ?? Languages.ENGLISH;

        private const int JSON_TIMEOUT_SECONDS = 20;
        private const int DOWNLOAD_TIMEOUT_SECONDS = 180;
        // Per endpoint, checked before parsing: a JSON DOM takes several times its text (P1-2). Lists and home pages
        // measured 50–75 KB on UntitledCharts and Sbuga (2026-12-07), so 2 MiB leaves over 25 times that; a level's
        // details keep the old ceiling, as they are kept whole in the package's sonolus-source.json.
        private const int MAX_JSON_BYTES = 2 * 1024 * 1024;
        private const int MAX_DETAILS_JSON_BYTES = 8 * 1024 * 1024;
        internal const double DETAILS_LIFETIME_SECONDS = 300;
        internal const int MAX_KEPT_DETAILS = 64;

        /// <summary>Redirects followed for one request.</summary>
        internal const int MAX_REDIRECTS = 5;

        private readonly Dictionary<string, KeptDetails> _details = new Dictionary<string, KeptDetails>(StringComparer.Ordinal);
        private readonly Func<double> _now;
        private long _uses;

        public SonolusClient(SonolusServerAddress address)
            : this(address, null)
        {
        }

        internal SonolusClient(SonolusServerAddress address, Func<double> now)
        {
            Address = address ?? throw new ArgumentNullException(nameof(address));
            _now = now ?? (() => Time.realtimeSinceStartupAsDouble);
        }

        public SonolusServerAddress Address { get; }

        private IReadOnlyList<KeyValuePair<string, string>> _configuration = Array.Empty<KeyValuePair<string, string>>();

        /// <summary>
        /// The server settings the player chose, sent with every API request this client makes except <c>/info</c>
        /// (so the settings card can always be read, whatever was saved) and file downloads, as the Sonolus app does. A
        /// parameter the request names itself wins. Setting different values forgets the kept level details, since the
        /// server may answer differently; setting the same ones changes nothing.
        /// </summary>
        internal IReadOnlyList<KeyValuePair<string, string>> Configuration
        {
            get => _configuration;
            set
            {
                IReadOnlyList<KeyValuePair<string, string>> next = value ?? Array.Empty<KeyValuePair<string, string>>();
                if (SameFields(_configuration, next)) return;
                _configuration = next;
                _details.Clear();
            }
        }

        /// <summary>
        /// Characters the server settings may add to each request's query at most, escaped. The fields, their defaults
        /// and their choices all come from the server, so without a limit one card could make every later request too
        /// long to send.
        /// </summary>
        internal const int MAX_CONFIGURATION_QUERY = 2048;

        internal static string ConfigurationTooLong => L.T("服务器设置太长，没有保存。请少改几项后再试。");

        /// <summary>Whether <paramref name="fields"/> stay within <see cref="MAX_CONFIGURATION_QUERY"/> once escaped.</summary>
        internal static bool FitsConfiguration(IReadOnlyList<KeyValuePair<string, string>> fields)
        {
            long length = 0;
            foreach (KeyValuePair<string, string> field in fields)
            {
                // A field this long cannot fit; it is not escaped to find out.
                length += (field.Key?.Length ?? 0) + (field.Value?.Length ?? 0) + 2;
                if (length > MAX_CONFIGURATION_QUERY) return false;
            }

            length = 0;
            foreach (KeyValuePair<string, string> field in fields)
            {
                length += Uri.EscapeDataString(field.Key ?? string.Empty).Length + Uri.EscapeDataString(field.Value ?? string.Empty).Length + 2;
            }

            return length <= MAX_CONFIGURATION_QUERY;
        }

        internal static bool SameFields(IReadOnlyList<KeyValuePair<string, string>> a, IReadOnlyList<KeyValuePair<string, string>> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].Key != b[i].Key || a[i].Value != b[i].Value) return false;
            }

            return true;
        }

#if UNITY_EDITOR
        /// <summary>
        /// Installed by the editor's sample content: gives the local file that answers a request, or
        /// null to send it. Null in normal use.
        /// </summary>
        internal static Func<string, string> CaptureResponder { get; set; }
#endif

        public async UniTask<SonolusServerInfo> GetServerInfoAsync(CancellationToken cancellationToken)
        {
            return SonolusServerInfo.From(await GetServerCardAsync(cancellationToken));
        }

        /// <summary>
        /// <c>/info</c> as the server list keeps it (<see cref="SonolusServerInfo.CardOf"/>). Asked when a server is
        /// added, and once for a server saved before cards were kept; never with the server settings, so it can always be
        /// read whatever was saved.
        /// </summary>
        public async UniTask<JObject> GetServerCardAsync(CancellationToken cancellationToken)
        {
            return SonolusServerInfo.CardOf(await GetJsonAsync("/info", null, cancellationToken, sendConfiguration: false))
                ?? throw SonolusException.NotSonolusData();
        }

        public async UniTask<SonolusLevelsInfo> GetLevelsInfoAsync(CancellationToken cancellationToken)
        {
            return SonolusLevelsInfo.From(await GetJsonAsync("/levels/info", null, cancellationToken));
        }

        /// <summary>
        /// The posts a server leads with, for the announcements page, beside its card (<paramref name="info"/>, read
        /// already), and only when the card offers posts: one request, <c>/posts/info</c>, whose #ANNOUNCEMENT section
        /// it takes when it has one, else its first post section. A server without that page (UntitledCharts answers it
        /// 422) is asked for the first page of <c>/posts/list</c> instead, once, and the answer says so
        /// (<see cref="SonolusAnnouncements.FoundPostsList"/>, whether or not the list could be read) so the card can
        /// remember it; a card that remembers it
        /// (<see cref="SonolusServerInfo.PostsFromList"/>) asks the list alone. Any other failure, or an empty answer,
        /// asks nothing more: the card stays standing with <see cref="SonolusAnnouncements.PostsError"/> set, and the
        /// player's refresh is the only retry.
        /// </summary>
        public async UniTask<SonolusAnnouncements> GetAnnouncementsAsync(SonolusServerInfo info, CancellationToken cancellationToken)
        {
            if (info == null) throw new ArgumentNullException(nameof(info));
            if (!info.HasPosts)
            {
                return new SonolusAnnouncements(info, null, null);
            }

            try
            {
                if (info.PostsFromList)
                {
                    return new SonolusAnnouncements(info, await GetPostListAsync(cancellationToken), null);
                }

                JToken home;
                try
                {
                    home = await GetJsonAsync("/posts/info", null, cancellationToken, redirects: 0);
                }
                catch (SonolusException exception) when (!exception.IsLocalRefusal && (exception.Status == 404 || exception.Status == 422))
                {
                    // Remembered even when the list fails too: the post home page is not asked again either way.
                    try
                    {
                        return new SonolusAnnouncements(info, await GetPostListAsync(cancellationToken), null, foundPostsList: true);
                    }
                    catch (SonolusException listException)
                    {
                        return new SonolusAnnouncements(info, null, listException.Message, foundPostsList: true);
                    }
                }

                return new SonolusAnnouncements(info, SonolusAnnouncements.PostsOf(home), null);
            }
            catch (SonolusException exception)
            {
                return new SonolusAnnouncements(info, null, exception.Message);
            }
        }

        private async UniTask<IReadOnlyList<SonolusPost>> GetPostListAsync(CancellationToken cancellationToken)
        {
            var parameters = new List<KeyValuePair<string, string>>();
            AddPaging(parameters, 0, null);
            JToken list = await GetJsonAsync("/posts/list", parameters, cancellationToken, redirects: 0);
            return SonolusPost.ListFrom(list is JObject value ? value["items"] : null, SonolusAnnouncements.MAX_POSTS);
        }

        /// <summary>
        /// A post's text. Only the answer's shape is checked: a name that differs from <paramref name="name"/> is no
        /// reason to throw away what was read, since asking again would only get the same answer.
        /// </summary>
        public async UniTask<SonolusPostDetails> GetPostAsync(string name, CancellationToken cancellationToken)
        {
            return SonolusPostDetails.From(await GetJsonAsync("/posts/" + Escape(name), null, cancellationToken, redirects: 0))
                ?? throw SonolusException.InvalidResponse(L.T("服务器返回的公告内容无效。"));
        }

        /// <param name="query">Search parameters (<c>type</c> and the form's fields); null lists everything.</param>
        /// <param name="page">Zero-based page for numbered paging.</param>
        /// <param name="cursor">For cursor paging, the cursor of the previous page; null for the first.</param>
        public async UniTask<SonolusPage<SonolusLevel>> ListLevelsAsync(
            IEnumerable<KeyValuePair<string, string>> query, int page, string cursor, CancellationToken cancellationToken)
        {
            var parameters = new List<KeyValuePair<string, string>>();
            if (query != null)
            {
                parameters.AddRange(query);
            }

            AddPaging(parameters, page, cursor);
            JObject value = await GetJsonAsync("/levels/list", parameters, cancellationToken) as JObject ?? new JObject();
            return new SonolusPage<SonolusLevel>(SonolusLevel.ListFrom(value["items"]), Json.PageCount(value), Json.String(value, "cursor"));
        }

        /// <summary>
        /// A level's details, kept for <see cref="DETAILS_LIFETIME_SECONDS"/> so going back and forth
        /// between a list and its levels asks the server once. Ranked checks read them fresh
        /// (<see cref="ReadLevelDetailsAsync"/>).
        /// </summary>
        public UniTask<SonolusLevelDetails> GetLevelAsync(string name, CancellationToken cancellationToken)
        {
            if (name != null && _details.TryGetValue(name, out KeptDetails kept) && _now() - kept.At < DETAILS_LIFETIME_SECONDS)
            {
                _details[name] = new KeptDetails(kept.Details, kept.At, ++_uses);
                return UniTask.FromResult(kept.Details);
            }

            return RefreshLevelAsync(name, cancellationToken);
        }

        internal async UniTask<SonolusLevelDetails> RefreshLevelAsync(string name, CancellationToken cancellationToken)
        {
            SonolusLevelDetails details = await ReadLevelDetailsAsync(name, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (_details.Count >= MAX_KEPT_DETAILS && !_details.ContainsKey(name))
            {
                // The least recently used goes, not the whole cache (P3-19).
                string oldest = null;
                long oldestUse = long.MaxValue;
                foreach (KeyValuePair<string, KeptDetails> entry in _details)
                {
                    if (entry.Value.Used < oldestUse)
                    {
                        oldest = entry.Key;
                        oldestUse = entry.Value.Used;
                    }
                }

                _details.Remove(oldest);
            }

            _details[name] = new KeptDetails(details, _now(), ++_uses);
            return details;
        }

        private readonly struct KeptDetails
        {
            internal KeptDetails(SonolusLevelDetails details, double at, long used)
            {
                Details = details;
                At = at;
                Used = used;
            }

            internal SonolusLevelDetails Details { get; }
            internal double At { get; }

            /// <summary>When it was last read or stored, in the client's own count of uses.</summary>
            internal long Used { get; }
        }

        internal async UniTask<SonolusLevelDetails> ReadLevelDetailsAsync(string name, CancellationToken cancellationToken)
        {
            SonolusLevelDetails details = SonolusLevelDetails.From(
                await GetJsonAsync("/levels/" + Escape(name), null, cancellationToken, MAX_DETAILS_JSON_BYTES));
            if (details == null || details.Level.Name != name)
            {
                throw SonolusException.InvalidResponse(L.T("服务器返回的谱面详情无效。"));
            }

            return details;
        }

        /// <summary>The comments a level's community page leads with.</summary>
        public async UniTask<IReadOnlyList<SonolusComment>> GetTopCommentsAsync(string name, CancellationToken cancellationToken)
        {
            JObject value = await GetJsonAsync("/levels/" + Escape(name) + "/community/info", null, cancellationToken) as JObject;
            return SonolusComment.ListFrom(value?["topComments"]);
        }

        public async UniTask<SonolusPage<SonolusComment>> ListCommentsAsync(
            string name, int page, string cursor, CancellationToken cancellationToken)
        {
            var parameters = new List<KeyValuePair<string, string>>();
            AddPaging(parameters, page, cursor);
            JObject value = await GetJsonAsync("/levels/" + Escape(name) + "/community/comments/list", parameters, cancellationToken) as JObject
                ?? new JObject();
            return new SonolusPage<SonolusComment>(SonolusComment.ListFrom(value["comments"]), Json.PageCount(value), Json.String(value, "cursor"));
        }

        public async UniTask<IReadOnlyList<SonolusRecord>> GetTopRecordsAsync(
            string name, string leaderboard, CancellationToken cancellationToken)
        {
            JObject value = await GetJsonAsync(
                "/levels/" + Escape(name) + "/leaderboards/" + Escape(leaderboard), null, cancellationToken) as JObject;
            return SonolusRecord.ListFrom(value?["topRecords"]);
        }

        public async UniTask<SonolusPage<SonolusRecord>> ListRecordsAsync(
            string name, string leaderboard, int page, string cursor, CancellationToken cancellationToken)
        {
            var parameters = new List<KeyValuePair<string, string>>();
            AddPaging(parameters, page, cursor);
            JObject value = await GetJsonAsync(
                "/levels/" + Escape(name) + "/leaderboards/" + Escape(leaderboard) + "/records/list", parameters, cancellationToken) as JObject
                ?? new JObject();
            return new SonolusPage<SonolusRecord>(SonolusRecord.ListFrom(value["records"]), Json.PageCount(value), Json.String(value, "cursor"));
        }

        /// <summary>
        /// Downloads a resource the server named into memory, refusing anything larger than
        /// <paramref name="maxBytes"/> (checked against the declared length first, then the bytes
        /// actually received).
        /// </summary>
        /// <param name="progress">0–1 while the length is known; -1 when it is not.</param>
        public async UniTask<byte[]> DownloadAsync(
            SonolusSrl resource, long maxBytes, Action<float> progress, CancellationToken cancellationToken)
        {
            string url = resource != null ? Address.Resolve(resource.Url) : null;
            if (url == null)
            {
                throw new SonolusException(L.T("服务器没有提供该资源，或资源地址不是 HTTPS。"));
            }

            using UnityWebRequest request = await SendAsync(url, hop =>
            {
                UnityWebRequest get = UnityWebRequest.Get(hop);
                get.timeout = DOWNLOAD_TIMEOUT_SECONDS;
                return get;
            }, maxBytes, progress, cancellationToken);
            return request.downloadHandler.data;
        }

        /// <summary>
        /// Asks for the bytes of a resource from <paramref name="from"/> to <paramref name="to"/> (inclusive; -1 for the
        /// rest). A server that ignores the range answers with the whole resource, which comes back as it is, so
        /// <see cref="SonolusRange.Start"/> says which one arrived. <paramref name="maxBytes"/> limits the whole resource:
        /// such an answer, or <paramref name="from"/> and what follows it. A part is cut off once it is longer than asked for.
        /// </summary>
        /// <param name="answeredFrom">The <see cref="SonolusRange.Url"/> an earlier range came from, to skip the redirects that led there.</param>
        internal async UniTask<SonolusRange> DownloadRangeAsync(
            SonolusSrl resource, long from, long to, long maxBytes, CancellationToken cancellationToken, string answeredFrom = null)
        {
            string url = answeredFrom ?? (resource != null ? Address.Resolve(resource.Url) : null);
            if (url == null)
            {
                throw new SonolusException(L.T("服务器没有提供该资源，或资源地址不是 HTTPS。"));
            }

            string range = "bytes=" + from.ToString(CultureInfo.InvariantCulture) + "-"
                + (to >= 0 ? to.ToString(CultureInfo.InvariantCulture) : "");
            using UnityWebRequest request = await SendAsync(url, hop =>
            {
                UnityWebRequest get = UnityWebRequest.Get(hop);
                get.timeout = DOWNLOAD_TIMEOUT_SECONDS;
                get.SetRequestHeader("Range", range);
                return get;
            }, maxBytes, null, cancellationToken, maxPartBytes: to >= 0 ? to - from + 1 : maxBytes - from, answered: hop => url = hop);
            byte[] data = request.downloadHandler.data ?? Array.Empty<byte>();
            if (request.responseCode != 206)
            {
                return new SonolusRange(data, 0, data.Length, url);
            }

            if (!TryParseContentRange(request.GetResponseHeader("Content-Range"), out long start, out long end, out long total)
                || start != from || end - start + 1 != data.Length)
            {
                throw SonolusException.WrongPart();
            }

            return new SonolusRange(data, start, total, url);
        }

        /// <summary>Reads <c>bytes first-last/total</c>; the total is -1 when the server wrote <c>*</c>.</summary>
        internal static bool TryParseContentRange(string header, out long start, out long end, out long total)
        {
            start = end = total = -1;
            if (header == null || !header.StartsWith("bytes ", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string[] parts = header.Substring(6).Trim().Split('/');
            if (parts.Length != 2)
            {
                return false;
            }

            string[] span = parts[0].Split('-');
            if (span.Length != 2
                || !long.TryParse(span[0], NumberStyles.None, CultureInfo.InvariantCulture, out start)
                || !long.TryParse(span[1], NumberStyles.None, CultureInfo.InvariantCulture, out end)
                || end < start)
            {
                return false;
            }

            if (parts[1] == "*")
            {
                return true;
            }

            return long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out total) && total > end;
        }

        /// <summary>
        /// Downloads a resource straight into <paramref name="path"/>, so large music is never held in managed memory.
        /// The file is removed when the download fails or is cancelled.
        /// </summary>
        internal async UniTask DownloadToFileAsync(
            SonolusSrl resource, string path, long maxBytes, Action<float> progress, CancellationToken cancellationToken)
        {
            string url = resource != null ? Address.Resolve(resource.Url) : null;
            if (url == null)
            {
                throw new SonolusException(L.T("服务器没有提供该资源，或资源地址不是 HTTPS。"));
            }

            try
            {
                // Every hop writes the file afresh; a redirect's own short body is replaced by the next.
                using UnityWebRequest request = await SendAsync(url, hop => new UnityWebRequest(hop, UnityWebRequest.kHttpVerbGET,
                    new DownloadHandlerFile(path) { removeFileOnAbort = true }, null)
                {
                    timeout = DOWNLOAD_TIMEOUT_SECONDS
                }, maxBytes, progress, cancellationToken);
            }
            catch
            {
                TryDelete(path);
                throw;
            }
        }

        /// <summary>
        /// The level's music for playing without installing: one request, written to <paramref name="path"/> and
        /// decoded from there by the format its header names (Sonolus URLs are often extensionless content hashes, and
        /// FMOD cannot reliably infer the format from them, especially on mobile). The file is removed afterwards.
        /// </summary>
        internal async UniTask<(AudioClip Clip, byte[] Data)> DownloadAudioAsync(
            SonolusSrl resource, string path, long maxBytes, Action<float> progress, CancellationToken cancellationToken)
        {
            if (resource == null || Address.Resolve(resource.Url) == null)
                throw new SonolusException(L.T("服务器没有提供有效的 HTTPS 音频地址。"));

            try
            {
                await DownloadToFileAsync(resource, path, maxBytes, progress, cancellationToken);
                byte[] data = await UniTask.RunOnThreadPool(() => File.ReadAllBytes(path), cancellationToken: cancellationToken);
                AudioType type = AudioTypeOf(data);
                if (type == AudioType.UNKNOWN)
                    throw new SonolusException(L.T("音乐格式无法识别（仅支持 MP3 / OGG / WAV）。"));

                // A local file: decoded without a second request and without the server gate.
                using var request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, type);
                try
                {
                    await request.SendWebRequest().WithCancellation(cancellationToken);
                }
                catch (UnityWebRequestException)
                {
                    throw new SonolusException(L.T("无法解码服务器音频。"));
                }

                AudioClip clip = DownloadHandlerAudioClip.GetContent(request);
                if (clip == null) throw new SonolusException(L.T("无法解码服务器音频。"));
                return (clip, data);
            }
            finally
            {
                TryDelete(path);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
            }
        }

        internal static AudioType AudioTypeOf(byte[] header) => SonolusLevelInstaller.AudioExtension(header) switch
        {
            ".mp3" => AudioType.MPEG,
            ".ogg" => AudioType.OGGVORBIS,
            ".wav" => AudioType.WAV,
            _ => AudioType.UNKNOWN
        };

        private static bool Names(List<KeyValuePair<string, string>> parameters, string key)
        {
            foreach (KeyValuePair<string, string> parameter in parameters)
            {
                if (parameter.Key == key) return true;
            }

            return false;
        }

        private async UniTask<JToken> GetJsonAsync(
            string path, List<KeyValuePair<string, string>> query, CancellationToken cancellationToken, long maxBytes = MAX_JSON_BYTES,
            bool sendConfiguration = true, int redirects = MAX_REDIRECTS)
        {
            var parameters = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("localization", Localization) };
            if (query != null)
            {
                parameters.AddRange(query);
            }

            if (sendConfiguration)
            {
                foreach (KeyValuePair<string, string> setting in _configuration)
                {
                    if (!Names(parameters, setting.Key)) parameters.Add(setting);
                }
            }

            string url = Address.Endpoint(path, parameters);
            using UnityWebRequest request = await SendAsync(url, hop =>
            {
                UnityWebRequest get = UnityWebRequest.Get(hop);
                get.timeout = JSON_TIMEOUT_SECONDS;
                get.SetRequestHeader("Accept", "application/json");
                return get;
            }, maxBytes, null, cancellationToken, redirects: redirects);
            string text = request.downloadHandler.text;
            try
            {
                return JToken.Parse(text);
            }
            catch (Exception)
            {
                throw SonolusException.NotSonolusData();
            }
        }

        /// <summary>
        /// Sends a GET made by <paramref name="create"/> for <paramref name="url"/> and returns the request that
        /// answered, for the caller to read and dispose. Redirects are followed here, not by Unity (P2-3): each hop is
        /// a request of its own through the gate of the host it goes to, so a CDN a server sends us to keeps its own
        /// concurrency and rate, and a 429 or 503 pauses the host that sent it. At most <paramref name="redirects"/>
        /// hops (<see cref="MAX_REDIRECTS"/> unless the caller allows fewer), never one back to an address already asked
        /// on the way, and never from HTTPS to plain HTTP.
        /// </summary>
        /// <param name="maxPartBytes">A lower limit for a 206, whose length the caller knows better than the resource's.</param>
        /// <param name="answered">Told the address of the hop that answered.</param>
        internal static async UniTask<UnityWebRequest> SendAsync(
            string url, Func<string, UnityWebRequest> create, long maxBytes, Action<float> progress,
            CancellationToken cancellationToken, SonolusRequestGate gate = null, int redirects = MAX_REDIRECTS,
            long maxPartBytes = long.MaxValue, Action<string> answered = null)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal) { url };
            gate ??= SonolusRequestGate.Shared;
            // One allowance for the whole download, not one per hop: the bytes and the time a request may take are
            // shared by every redirect it goes through. (The editor's curl backend ends a redirect hop at its headers,
            // so only the time is spent there; the bytes count wherever a backend reads a redirect's body.)
            var allowance = new Allowance(maxBytes, maxPartBytes);
            for (int hops = 0; ; hops++)
            {
                string sent = url;
#if UNITY_EDITOR
                // Every hop, so a sample answer can stand in for where a redirect leads too.
                sent = CaptureResponder?.Invoke(url) ?? url;
#endif
                UnityWebRequest request = create(sent);
                try
                {
                    string next = await SendOnceAsync(request, gate, allowance, progress, cancellationToken);
                    if (next == null)
                    {
                        answered?.Invoke(url);
                        return request;
                    }

                    if (hops >= Math.Min(redirects, MAX_REDIRECTS) || !visited.Add(next))
                    {
                        throw SonolusException.InvalidResponse(L.T("服务器重定向次数过多。"));
                    }

                    allowance.Bytes -= (long)request.downloadedBytes;
                    url = next;
                }
                catch
                {
                    request.Dispose();
                    throw;
                }

                request.Dispose();
            }
        }

        private static readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>What is left of one download's size limit and time limit as it goes through redirects.</summary>
        private sealed class Allowance
        {
            internal Allowance(long maxBytes, long maxPartBytes)
            {
                MaxBytes = maxBytes;
                MaxPartBytes = maxPartBytes;
                Bytes = maxBytes;
            }

            /// <summary>The limit for a 206, the part that was asked for.</summary>
            internal long MaxPartBytes { get; }

            /// <summary>The limit, for messages.</summary>
            internal long MaxBytes { get; }

            /// <summary>Bytes the hops still to come may receive.</summary>
            internal long Bytes { get; set; }

            /// <summary>When the download must have finished, on <see cref="_clock"/>; 0 before the first hop starts, or with no timeout.</summary>
            internal double Deadline { get; set; }

            /// <summary>Refuses <paramref name="bytes"/> received or declared by an answer with <paramref name="status"/>.</summary>
            internal void Check(long status, long bytes)
            {
                if (bytes > Bytes)
                {
                    throw SonolusException.TooLarge(MaxBytes);
                }

                if (status == 206 && bytes > MaxPartBytes)
                {
                    throw SonolusException.WrongPart();
                }
            }

            /// <summary>
            /// Gives <paramref name="request"/> the time left: the first hop sets the deadline from its own timeout, a
            /// later one gets what remains. A hop with no time left is not sent.
            /// </summary>
            internal void Apply(UnityWebRequest request)
            {
                double now = _clock.Elapsed.TotalSeconds;
                if (Deadline <= 0)
                {
                    if (request.timeout > 0)
                    {
                        Deadline = now + request.timeout;
                    }

                    return;
                }

                double left = Deadline - now;
                if (left <= 0)
                {
                    throw SonolusException.ConnectionFailure("Request timeout");
                }

                request.timeout = (int)Math.Ceiling(left);
            }
        }

        /// <summary>One hop: the address a redirect names, or null when <paramref name="request"/> has the answer.</summary>
        private static async UniTask<string> SendOnceAsync(
            UnityWebRequest request, SonolusRequestGate gate, Allowance allowance, Action<float> progress, CancellationToken cancellationToken)
        {
            request.redirectLimit = 0;
            request.SetRequestHeader("User-Agent", "OpenSekaiAtlas/" + Application.version);
            // Every request to a server passes the one gate; a local file (the editor's sample answers) does not.
            Uri target = Uri.TryCreate(request.url, UriKind.Absolute, out Uri parsed) ? parsed : null;
            string host = target != null && (target.Scheme == Uri.UriSchemeHttps || target.Scheme == Uri.UriSchemeHttp)
                ? target.Authority
                : null;
            using IDisposable lease = host != null ? await gate.EnterAsync(host, cancellationToken) : null;
            // After the gate: the time a request waits for its turn is not the server's.
            allowance.Apply(request);
            UnityWebRequestAsyncOperation operation = request.SendWebRequest();
            while (!operation.isDone)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    request.Abort();
                    cancellationToken.ThrowIfCancellationRequested();
                }

                ulong received = request.downloadedBytes;
                string declared = request.GetResponseHeader("Content-Length");
                if (declared == null || !long.TryParse(declared, NumberStyles.Integer, CultureInfo.InvariantCulture, out long length))
                {
                    length = -1;
                }

                try
                {
                    allowance.Check(request.responseCode, Math.Max((long)received, length));
                }
                catch (SonolusException)
                {
                    request.Abort();
                    throw;
                }

                if (progress != null && TryProgress(request.responseCode, length, received, out float done))
                {
                    progress(done);
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            cancellationToken.ThrowIfCancellationRequested();
            // With redirects off, a 3xx ends as an error ("Redirect limit exceeded" on curl) that still carries its
            // status and Location, so it is read before the result is.
            if (IsRedirect(request.responseCode) && target != null)
            {
                return RedirectTarget(target, request.GetResponseHeader("Location"));
            }

            if (request.result == UnityWebRequest.Result.ConnectionError)
            {
                throw SonolusException.ConnectionFailure(request.error);
            }

            if (request.result == UnityWebRequest.Result.ProtocolError || request.responseCode >= 400)
            {
                if (host != null && request.responseCode is 429 or 503)
                {
                    gate.Backoff(host, request.GetResponseHeader("Retry-After"));
                }

                throw new SonolusException(DescribeStatus(request.responseCode), request.responseCode);
            }

            if (request.result != UnityWebRequest.Result.Success)
            {
                throw SonolusException.InvalidResponse(L.T("请求失败：{0}", request.error));
            }

            // A file download keeps no bytes in memory to measure; its received count is the size.
            long held = request.downloadHandler is DownloadHandlerFile ? 0 : request.downloadHandler.nativeData.Length;
            allowance.Check(request.responseCode, Math.Max((long)request.downloadedBytes, held));

            progress?.Invoke(1f);
            return null;
        }

        private static bool IsRedirect(long status) => status is 301 or 302 or 303 or 307 or 308;

        /// <summary>
        /// The share of this hop received, or -1 while its length is unknown. A redirect's own body is not the
        /// download, so it reports nothing: on a backend that reads it, the bar would fill and then drop back to the
        /// start of the next hop.
        /// </summary>
        internal static bool TryProgress(long status, long length, ulong received, out float value)
        {
            value = length > 0 ? Mathf.Clamp01((float)received / length) : -1f;
            return !IsRedirect(status);
        }

        /// <summary>Where a redirect from <paramref name="from"/> leads, refused when it is missing or leaves HTTPS.</summary>
        internal static string RedirectTarget(Uri from, string location)
        {
            if (string.IsNullOrWhiteSpace(location) || !Uri.TryCreate(from, location.Trim(), out Uri next) || string.IsNullOrEmpty(next.Host))
            {
                throw SonolusException.InvalidResponse(L.T("服务器的重定向没有给出地址。"));
            }

            bool secure = next.Scheme == Uri.UriSchemeHttps;
            // Plain HTTP only after plain HTTP (a local test server); a server's HTTPS address never steps down.
            if (!secure && !(next.Scheme == Uri.UriSchemeHttp && from.Scheme == Uri.UriSchemeHttp))
            {
                throw SonolusException.InvalidResponse(L.T("服务器重定向到了不安全的地址。"));
            }

            return next.AbsoluteUri;
        }

        internal static string DescribeStatus(long status)
        {
            switch (status)
            {
                case 401:
                case 403:
                    return L.T("该内容需要登录服务器，暂不支持。");
                case 404:
                    return L.T("服务器上找不到该内容（404）。");
                case 429:
                    return L.T("请求太频繁，请稍后再试（429）。");
                default:
                    return status >= 500 ? L.T("服务器出错了（{0}），请稍后再试。", status) : L.T("请求失败（HTTP {0}）。", status);
            }
        }

        internal static string FormatBytes(long bytes)
        {
            if (bytes >= 1024L * 1024L)
            {
                return (bytes / (1024d * 1024d)).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
            }

            return (bytes / 1024d).ToString("0", CultureInfo.InvariantCulture) + " KB";
        }

        private static void AddPaging(List<KeyValuePair<string, string>> parameters, int page, string cursor)
        {
            if (!string.IsNullOrEmpty(cursor))
            {
                parameters.Add(new KeyValuePair<string, string>("cursor", cursor));
            }
            else
            {
                parameters.Add(new KeyValuePair<string, string>("page", Math.Max(0, page).ToString(CultureInfo.InvariantCulture)));
            }
        }

        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                throw new SonolusException(L.T("谱面名称为空。"));
            }

            // EscapeDataString keeps dots, and a path segment of "." or ".." would lead the request to another route.
            if (value == "." || value == "..")
            {
                throw SonolusException.InvalidResponse(L.T("服务器给出的名称无效。"));
            }

            return Uri.EscapeDataString(value);
        }
    }
}
