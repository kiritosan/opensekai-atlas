using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Sonolus;
using UnityEngine.TestTools;

namespace OpenSekai.Tests.EditMode.Sonolus
{
    /// <summary>
    /// What is asked of a server for a preview when its answers are not what they should be (review-final, batch 2).
    /// Every test counts the requests: whatever a server answers must not make the game ask more.
    /// </summary>
    public sealed class SonolusPreviewDownloadsTests
    {
        private const int CHUNK = SonolusPreviewSlice.CHUNK_BYTES;

        private string _root;
        private string _clip;
        private List<string> _asked;
        private SonolusPreviewCache _cache;
        private SonolusPreviewDownloads _downloads;
        private SonolusServerAddress _address;
        private SonolusSrl _preview;
        private Func<string, string> _previousResponder;
        private SonolusRequestGateTests.LocalServer _server;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "OpenSekai-PreviewDownloads-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            // Only the header is looked at here.
            _clip = "RIFF1234WAVE" + new string('x', 3 * CHUNK);
            _asked = new List<string>();
            _cache = new SonolusPreviewCache(Path.Combine(_root, "cache"));
            _downloads = new SonolusPreviewDownloads(default);
            _address = SonolusServerAddress.Parse("downloads.test");
            _preview = SonolusSrl.From(new JObject { ["url"] = "/preview/" + Guid.NewGuid().ToString("N") });
            _previousResponder = SonolusClient.CaptureResponder;
        }

        [TearDown]
        public void TearDown()
        {
            SonolusClient.CaptureResponder = _previousResponder;
            _server?.Dispose();
            _server = null;
            Directory.Delete(_root, true);
        }

        [UnityTest]
        public IEnumerator APartThatDoesNotSayWhereItIsIsNotAskedForAgain(
            [Values("", "Content-Range: bytes 5-65540/196620\r\n", "Content-Range: bytes 0-65535\r\n")] string header) => UniTask.ToCoroutine(async () =>
        {
            Serve((from, to) => "HTTP/1.1 206 Partial Content\r\n" + header + "Content-Length: " + CHUNK + "\r\n\r\n" + _clip.Substring(0, CHUNK));
            for (int play = 0; play < 2; play++)
            {
                Assert.That((await Next(null)).Failure, Is.EqualTo("服务器返回的分段与请求不符。"));
            }

            Assert.That(_asked, Has.Count.EqualTo(1));
        });

        [UnityTest]
        public IEnumerator APartLongerThanAskedForIsCutOffAndNotAskedForAgain() => UniTask.ToCoroutine(async () =>
        {
            Serve((from, to) => Part(from, from + 2 * CHUNK - 1, _clip.Length.ToString()));
            for (int play = 0; play < 2; play++)
            {
                Assert.That((await Next(null)).Failure, Is.EqualTo("服务器返回的分段与请求不符。"));
            }

            Assert.That(_asked, Has.Count.EqualTo(1));
        });

        // The rest of a clip too short to play, of which the server gives only a part: what came in is kept.
        [UnityTest]
        public IEnumerator ARestThatComesInPartIsKeptAndEndsTheDownload() => UniTask.ToCoroutine(async () =>
        {
            Serve((from, to) => Part(from, to < 0 ? from + 99 : to, _clip.Length.ToString()));
            SonolusPreviewPiece first = await Next(null);
            SonolusPreviewPiece more = await Next(first, rest: true);
            Assert.That((more.Failure, more.Whole, more.Length), Is.EqualTo(((string)null, (string)null, CHUNK + 100)));
            Assert.That(File.ReadAllText(_cache.FindPart(_address, _preview)), Is.EqualTo(_clip.Substring(0, CHUNK + 100)));
            Assert.That((await Next(more, rest: true)).Failure, Is.Not.Null);
            Assert.That((await Next(more)).Failure, Is.Not.Null);
            Assert.That(_asked, Is.EqualTo(new[] { "0-65535", "65536-" }));
        });

        // check-8: what one play found out about a clip holds for the next one, which starts over from the cache.
        [UnityTest]
        public IEnumerator AClipThatComesInTooSlowlyIsTakenInOneGoByEveryPlay() => UniTask.ToCoroutine(async () =>
        {
            Serve((from, to) => Part(from, to < 0 ? _clip.Length - 1 : to, _clip.Length.ToString()));
            SonolusPreviewPiece first = await Next(null);
            _downloads.TakeRestNext(_address, _preview);
            Assert.That((await Next(SonolusPreviewPiece.Part(first.Bytes, first.Length, first.Extension))).Whole, Is.Not.Null);
            Assert.That(_asked, Is.EqualTo(new[] { "0-65535", "65536-" }));
        });

        // check-7: a play stopped while the rest comes in, and the next one asking for the chunk at the same place.
        [UnityTest]
        public IEnumerator AChunkAndTheRestFromTheSamePlaceAreOneRequest([Values(false, true)] bool restFirst) => UniTask.ToCoroutine(async () =>
        {
            Serve((from, to) => Part(from, to < 0 ? _clip.Length - 1 : to, _clip.Length.ToString()));
            SonolusPreviewPiece first = await Next(null);
            UniTask<SonolusPreviewPiece> one = Next(first, restFirst);
            UniTask<SonolusPreviewPiece> other = Next(first, !restFirst);
            Assert.That((await one).Failure, Is.Null);
            Assert.That((await other).Failure, Is.Null);
            Assert.That(_asked, Has.Count.EqualTo(2));
        });

        [UnityTest]
        public IEnumerator ARestOfUnknownLengthIsTheEnd() => UniTask.ToCoroutine(async () =>
        {
            Serve((from, to) => Part(from, to < 0 ? _clip.Length - 1 : to, "*"));
            SonolusPreviewPiece whole = await Next(await Next(null), rest: true);
            Assert.That(File.ReadAllText(whole.Whole), Is.EqualTo(_clip));
        });

        // A 416 is the end only of a clip whose length was not given: otherwise the cut clip would be kept as the whole one.
        [UnityTest]
        public IEnumerator PastTheEndIsTheEndOnlyWhenTheLengthWasNotGiven([Values(true, false)] bool given) => UniTask.ToCoroutine(async () =>
        {
            Serve((from, to) => from == 0 ? Part(from, to, given ? _clip.Length.ToString() : "*")
                : "HTTP/1.1 416 Range Not Satisfiable\r\nContent-Length: 0\r\n\r\n");
            SonolusPreviewPiece first = await Next(null);
            for (int play = 0; play < 2; play++)
            {
                SonolusPreviewPiece next = await Next(first);
                Assert.That(next.Failure, given ? Is.Not.Null : Is.Null);
                Assert.That(next.Whole, given ? Is.Null : Is.Not.Null);
            }

            Assert.That(_cache.Find(_address, _preview), given ? Is.Null : Is.Not.Null);
            Assert.That(_cache.FindPart(_address, _preview), given ? Is.Not.Null : Is.Null);
            Assert.That(_asked, Has.Count.EqualTo(2));
        });

        // check-3: a length once given still says where the end is when a later answer leaves it out.
        [UnityTest]
        public IEnumerator ALengthGivenOnceIsNotForgotten([Values(CHUNK, 100)] int given) => UniTask.ToCoroutine(async () =>
        {
            _clip = _clip.Substring(0, 2 * CHUNK);
            Serve((from, to) => from == 0 ? Part(from, to, _clip.Length.ToString()) : Part(from, from + given - 1, "*"));
            SonolusPreviewPiece next = await Next(await Next(null));
            if (given == CHUNK)
            {
                Assert.That(File.ReadAllText(next.Whole), Is.EqualTo(_clip), "the last chunk ends the clip without another request");
            }
            else
            {
                Assert.That((next.Whole, next.Length), Is.EqualTo(((string)null, CHUNK + given)), "a chunk cut short is not the end");
                Assert.That((await Next(next)).Failure, Is.Not.Null);
            }

            Assert.That(_asked, Has.Count.EqualTo(2));
        });

        // With no known length, nothing but the limit says when to stop.
        [UnityTest]
        public IEnumerator NothingIsAskedForPastTheLimit() => UniTask.ToCoroutine(async () =>
        {
            int limit = (int)SonolusPreviewPlayer.MAX_BYTES;
            _clip = "RIFF1234WAVE" + new string('x', limit);
            Serve((from, to) => Part(from, to, "*"));
            var bytes = new byte[limit - 10];
            SonolusPreviewPiece last = await Next(SonolusPreviewPiece.Part(bytes, bytes.Length, ".wav"));
            Assert.That(last.Length, Is.EqualTo(limit));
            for (int play = 0; play < 2; play++)
            {
                Assert.That((await Next(last)).Failure, Does.Contain("试听文件超过"));
            }

            Assert.That(_asked, Is.EqualTo(new[] { (limit - 10) + "-" + (limit - 1) }));
        });

        // An address a redirect led to that has since expired fails this play; the next one starts over from the level's own address.
        [UnityTest]
        public IEnumerator AnExpiredRedirectIsNotRetriedWithinThePlay() => UniTask.ToCoroutine(async () =>
        {
            _server = new SonolusRequestGateTests.LocalServer(head =>
            {
                string path = head.Split(' ')[1];
                _asked.Add(path);
                return path == "/clip" ? "HTTP/1.1 302 Found\r\nLocation: /cdn\r\nContent-Length: 0\r\n\r\n"
                    : head.Contains("bytes=0-") ? Part(0, CHUNK - 1, _clip.Length.ToString())
                    : "HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\n\r\n";
            }, wholeHead: true);
            SonolusClient.CaptureResponder = url => url.Contains("downloads.test") ? _server.Url("/clip") : null;
            SonolusPreviewPiece first = await Next(null);
            Assert.That((await Next(first)).Failure, Is.Not.Null);
            Assert.That(_asked, Is.EqualTo(new[] { "/clip", "/cdn", "/cdn" }));
            await Next(SonolusPreviewPiece.Part(first.Bytes, first.Length, first.Extension));
            Assert.That(_asked, Is.EqualTo(new[] { "/clip", "/cdn", "/cdn", "/clip", "/cdn" }));
        });

        // A busy server is not a refusal: the next play asks once more.
        [UnityTest]
        public IEnumerator APassingFailureIsTriedAgainByTheNextPlay() => UniTask.ToCoroutine(async () =>
        {
            Serve((from, to) => _asked.Count == 1 ? "HTTP/1.1 500 Internal Server Error\r\nContent-Length: 0\r\n\r\n" : Part(from, to, _clip.Length.ToString()));
            Assert.That((await Next(null)).Failure, Is.Not.Null);
            Assert.That((await Next(null)).Length, Is.EqualTo(CHUNK));
            Assert.That(_asked, Has.Count.EqualTo(2));
        });

        // A full disk, say: what comes in cannot be kept, so every play would pay for it again.
        [UnityTest]
        public IEnumerator WhatCannotBeKeptIsNotAskedForAgain([Values(false, true)] bool whole) => UniTask.ToCoroutine(async () =>
        {
            File.WriteAllText(_cache.Directory, "a file where the folder should be");
            Serve((from, to) => whole ? "HTTP/1.1 200 OK\r\nContent-Length: " + _clip.Length + "\r\n\r\n" + _clip : Part(from, to, _clip.Length.ToString()));
            for (int play = 0; play < 2; play++)
            {
                Assert.That((await Next(null)).Failure, Is.EqualTo("无法保存试听音乐。"));
            }

            Assert.That(_asked, Has.Count.EqualTo(1));
        });

        // A chunk that landed after its play was stopped: the next play started from the shorter part, and goes on from the longer.
        [UnityTest]
        public IEnumerator WhatTheCacheHoldsIsNotAskedFor() => UniTask.ToCoroutine(async () =>
        {
            Serve((from, to) => Part(from, Math.Min(to, _clip.Length - 1), _clip.Length.ToString()));
            SonolusPreviewPiece first = await Next(null);
            SonolusPreviewPiece second = await Next(first);
            SonolusPreviewPiece again = await Next(first);
            Assert.That(again.Length, Is.EqualTo(second.Length));
            Assert.That(_asked, Has.Count.EqualTo(2));

            // Nor is the longer part given up for a shorter one.
            _cache.StorePart(_address, _preview, first.Bytes, first.Length, first.Extension);
            Assert.That(new FileInfo(_cache.FindPart(_address, _preview)).Length, Is.EqualTo(second.Length));

            SonolusPreviewPiece third = await Next(second);
            SonolusPreviewPiece whole = await Next(third);
            Assert.That(File.ReadAllText(whole.Whole), Is.EqualTo(_clip));
            Assert.That((await Next(first)).Whole, Is.EqualTo(whole.Whole));
            Assert.That(_asked, Has.Count.EqualTo(4));
        });

        private UniTask<SonolusPreviewPiece> Next(SonolusPreviewPiece have, bool rest = false) =>
            _downloads.NextAsync(_cache, _address, _preview, have, rest);

        private string Part(int from, int to, string total) => "HTTP/1.1 206 Partial Content\r\nContent-Range: bytes " + from + "-" + to + "/" + total
            + "\r\nContent-Length: " + (to - from + 1) + "\r\n\r\n" + _clip.Substring(from, to - from + 1);

        /// <param name="answer">The answer to a range; its end is -1 when left open.</param>
        private void Serve(Func<int, int, string> answer)
        {
            _server = new SonolusRequestGateTests.LocalServer(head =>
            {
                Match range = Regex.Match(head, @"Range: bytes=(\d+)-(\d*)", RegexOptions.IgnoreCase);
                _asked.Add(range.Groups[1].Value + "-" + range.Groups[2].Value);
                return answer(int.Parse(range.Groups[1].Value), range.Groups[2].Length > 0 ? int.Parse(range.Groups[2].Value) : -1);
            }, wholeHead: true);
            SonolusClient.CaptureResponder = _ => _server.Url("/clip");
        }
    }
}
