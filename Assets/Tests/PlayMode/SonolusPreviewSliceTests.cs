using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Sonolus;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenSekai.Tests.PlayMode
{
    /// <summary>
    /// A preview downloaded in chunks of <see cref="SonolusPreviewSlice.CHUNK_BYTES"/>, each asked for only when what
    /// came in is about to run out. The clip is a ten-second 8 kHz mono WAV, so it comes in three chunks of about
    /// four, four and two seconds.
    /// </summary>
    public sealed class SonolusPreviewSliceTests
    {
        private const int RATE = 8000;

        private string _root;
        private byte[] _clip;
        private RangeServer _server;
        private Func<string, string> _previousResponder;
        private ServerScreen _screen;
        private SonolusPreviewCache _cache;
        private SonolusServerAddress _address;
        private SonolusSrl _preview;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "OpenSekai-PreviewSlice-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _clip = Wav(RATE, RATE * 10);
            _server = new RangeServer(_clip);
            _previousResponder = SonolusClient.CaptureResponder;
            // Only the level's own address: where a redirect leads is asked for as it is.
            SonolusClient.CaptureResponder = url => url.Contains("slice.test") ? _server.Url : null;
            _address = SonolusServerAddress.Parse("slice.test");
            _preview = SonolusSrl.From(new JObject { ["url"] = "/preview/" + Guid.NewGuid().ToString("N") });
            _screen = ServerScreen.Create();
            _screen.SetPresented(true, false);
            _cache = new SonolusPreviewCache(Path.Combine(_root, "cache"));
            _screen.Preview.Cache = _cache;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _screen.Preview.Stop(false);
            SonolusClient.CaptureResponder = _previousResponder;
            UnityEngine.Object.Destroy(_screen.gameObject);
            _server.Dispose();
            yield return null;
            try
            {
                Directory.Delete(_root, true);
            }
            catch (IOException)
            {
            }
        }

        [UnityTest]
        public IEnumerator ChunksAreAskedForInTurnAndTheWholeClipTakesOver()
        {
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _screen.Preview.IsPlayingPart, 5f, "the first chunk playing");
            Assert.That(_server.Ranges, Is.EqualTo(new[] { "bytes=0-65535" }));
            Assert.That(_cache.FindPart(_address, _preview), Is.Not.Null, "what came in is kept");

            bool silenced = false;
            bool waited = false;
            float end = Time.realtimeSinceStartup + 15f;
            while (_screen.Preview.IsPlayingPart && Time.realtimeSinceStartup < end)
            {
                silenced |= !_screen.Preview.IsPlaying;
                waited |= _screen.Preview.IsWaitingForChunk;
                yield return null;
            }

            Assert.That(_screen.Preview.IsPlayingPart, Is.False, "the whole clip took over");
            Assert.That(_screen.Preview.IsPlaying, Is.True);
            Assert.That(silenced, Is.False, "and the preview played on throughout");
            Assert.That(waited, Is.False, "each chunk came in before what was playing ran out");
            Assert.That(_server.Ranges, Is.EqualTo(new[] { "bytes=0-65535", "bytes=65536-131071", "bytes=131072-196607" }),
                "one chunk at a time, each asked for once");
            string whole = _cache.Find(_address, _preview);
            Assert.That(whole, Is.Not.Null);
            Assert.That(File.ReadAllBytes(whole), Is.EqualTo(_clip), "the chunks are joined in order");
            Assert.That(_cache.FindPart(_address, _preview), Is.Null, "the part is not kept beside the whole clip");
        }

        [UnityTest]
        public IEnumerator APreviewStoppedEarlyAsksForNothingMoreAndGoesOnFromTheCache()
        {
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _screen.Preview.IsPlayingPart, 5f, "the first chunk playing");
            yield return Wait(0.5f);
            _screen.Preview.Stop();
            // Past the point the next chunk would have been asked for.
            yield return Wait(4.5f);
            Assert.That(_server.Ranges, Has.Length.EqualTo(1));

            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _screen.Preview.IsPlayingPart, 5f, "playing again");
            Assert.That(_server.Ranges, Has.Length.EqualTo(1), "what came in is played from the cache");
            yield return WaitFor(() => _server.Ranges.Length == 2, 6f, "the next chunk");
            Assert.That(_server.Ranges[1], Is.EqualTo("bytes=65536-131071"), "and the download goes on from where it stopped");
        }

        [UnityTest]
        public IEnumerator AChunkThatComesLateIsWaitedFor()
        {
            _server.Delay = (index, range) => index == 1 ? 1500 : 0;
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _screen.Preview.IsPlayingPart, 5f, "the first chunk playing");
            yield return WaitFor(() => _screen.Preview.IsWaitingForChunk, 8f, "the first chunk running out");

            bool stopped = false;
            float end = Time.realtimeSinceStartup + 5f;
            while (_screen.Preview.IsWaitingForChunk && Time.realtimeSinceStartup < end)
            {
                stopped |= !_screen.Preview.IsPlaying;
                yield return null;
            }

            Assert.That(stopped, Is.False, "the wait counts as playing");
            Assert.That(_screen.Preview.IsWaitingForChunk, Is.False, "the next chunk picks up");
            Assert.That(_screen.Preview.IsPlaying, Is.True);
            Assert.That(_screen.Preview.LastFailure, Is.Null);
        }

        [UnityTest]
        public IEnumerator AChunkThatCannotBeHadEndsThePreviewWithItsReason()
        {
            _server.Fail = index => index == 1;
            var states = new List<bool>();
            _screen.Preview.StateChanged += states.Add;
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _screen.Preview.IsPlayingPart, 5f, "the first chunk playing");
            yield return WaitFor(() => !_screen.Preview.IsPlaying, 10f, "the preview ending");
            Assert.That(_screen.Preview.LastFailure, Is.Not.Null);
            Assert.That(states, Is.EqualTo(new[] { true, false }));
        }

        // review-final L1: a server that gives a byte at a time would be asked four times a second for as long as the page is open.
        [UnityTest]
        public IEnumerator AServerThatGivesAByteAtATimeIsNotAskedOn()
        {
            _server.Answer = request => request.Index == 0 ? null : RangeServer.Part(request.From, 1, _clip.Length.ToString());
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _screen.Preview.IsPlayingPart, 5f, "the first chunk playing");
            yield return WaitFor(() => !_screen.Preview.IsPlaying, 8f, "the preview ending where what came in ends");
            Assert.That(_screen.Preview.LastFailure, Is.Not.Null);
            Assert.That(_server.Ranges, Has.Length.EqualTo(2));

            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _screen.Preview.IsPlayingPart, 5f, "what came in playing again");
            yield return WaitFor(() => !_screen.Preview.IsPlaying, 8f, "ending there again");
            Assert.That(_server.Ranges, Has.Length.EqualTo(2), "and nothing is asked for this time");
        }

        // review-final L1: full chunks that add nothing to play, as after a broken frame of an MP3.
        [UnityTest]
        public IEnumerator ChunksThatAddNothingToPlayEndTheDownload()
        {
            // 20 frames of 128 kbps at 44.1 kHz are half a second; nothing after them is a frame.
            _clip = new byte[SonolusPreviewSlice.CHUNK_BYTES * 8];
            for (int frame = 0; frame < 40; frame++) new byte[] { 0xFF, 0xFB, 0x90, 0x00 }.CopyTo(_clip, frame * 417);
            _server.Body = _clip;
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _screen.Preview.IsPlayingPart, 5f, "the first chunk playing");
            yield return WaitFor(() => !_screen.Preview.IsPlaying, 8f, "the preview ending");
            Assert.That(_server.Ranges, Has.Length.EqualTo(2));
        }

        // check-7: chunks that each add a little would be asked for one right after the other. The second one here adds
        // 27 frames, 0.7 s; the rest comes in one request.
        [UnityTest]
        public IEnumerator AChunkThatAddsLittleIsTheLastAskedForAlone()
        {
            _clip = new byte[SonolusPreviewSlice.CHUNK_BYTES * 6];
            for (int frame = 0; frame < 184; frame++) new byte[] { 0xFF, 0xFB, 0x90, 0x00 }.CopyTo(_clip, frame * 417);
            _server.Body = _clip;
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _server.Ranges.Length == 3, 12f, "the rest asked for");
            Assert.That(_server.Ranges, Is.EqualTo(new[] { "bytes=0-65535", "bytes=65536-131071", "bytes=131072-" }));
            yield return WaitFor(() => _cache.Find(_address, _preview) != null, 5f, "the whole clip kept");
        }

        // review-final L2: stopping and playing again must not ask for the chunk that is already on its way.
        [UnityTest]
        public IEnumerator AChunkUnderWayIsNotAskedForAgain()
        {
            _server.Delay = (index, range) => index == 1 ? 5000 : 0;
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _server.Ranges.Length == 2, 8f, "the second chunk asked for");
            _screen.Preview.Stop();
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _server.Ranges.Length == 3, 20f, "the third chunk asked for");
            Assert.That(_server.Ranges, Is.EqualTo(new[] { "bytes=0-65535", "bytes=65536-131071", "bytes=131072-196607" }));
        }

        // review-final L2: the same for the first chunk, with the first play still to hear of it.
        [UnityTest]
        public IEnumerator AFirstChunkUnderWayIsJoined()
        {
            _server.Delay = (index, range) => index == 0 ? 1000 : 0;
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _server.Ranges.Length == 1, 5f, "the first chunk asked for");
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _screen.Preview.IsPlayingPart, 5f, "the second play starting");
            Assert.That(_screen.Preview.LastFailure, Is.Null);
            Assert.That(_server.Ranges, Has.Length.EqualTo(1));
        }

        // review-final L3, M1-P2-4: the second answer says the clip is larger than any preview.
        [UnityTest]
        public IEnumerator AClipThatTurnsOutTooLargeIsNotAskedForAgain([Values(false, true)] bool whole)
        {
            Array.Resize(ref _clip, 5 * 1024 * 1024);
            _server.Body = _clip;
            _server.Answer = request => request.Index == 0 ? RangeServer.Part(request.From, request.To - request.From + 1, "*")
                : whole ? ("HTTP/1.1 200 OK\r\nContent-Length: " + _clip.Length + "\r\nConnection: close\r\n\r\n", 0, _clip.Length)
                : RangeServer.Part(request.From, request.To - request.From + 1, "104857600");
            for (int play = 0; play < 2; play++)
            {
                _screen.Preview.Play(_address, _preview, 0f, 0f);
                yield return WaitFor(() => _screen.Preview.IsPlayingPart, 5f, "what came in playing");
                yield return WaitFor(() => !_screen.Preview.IsPlaying, 12f, "the preview ending");
                Assert.That(_screen.Preview.LastFailure, Does.Contain("试听文件超过"));
                Assert.That(_server.Ranges, Has.Length.EqualTo(2));
            }
        }

        // review-final L6: the address the first chunk ended up at serves the rest of this play.
        [UnityTest]
        public IEnumerator ARedirectIsFollowedOnceAPlay()
        {
            _server.Answer = request => request.Path == "/clip"
                ? ("HTTP/1.1 302 Found\r\nLocation: /cdn\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", 0, 0) : null;
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _screen.Preview.IsPlayingPart, 5f, "the first chunk playing");
            yield return WaitFor(() => !_screen.Preview.IsPlayingPart, 15f, "the whole clip taking over");
            Assert.That(_screen.Preview.IsPlaying, Is.True);
            Assert.That(_server.Paths, Is.EqualTo(new[] { "/clip", "/cdn", "/cdn", "/cdn" }));
        }

        // review-final L7: without a length, a first chunk that is not full is the whole clip.
        [UnityTest]
        public IEnumerator AShortClipOfUnknownLengthTakesOneRequest()
        {
            _clip = Wav(RATE, RATE);
            _server.Body = _clip;
            _server.Answer = request => RangeServer.Part(0, _clip.Length, "*");
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _screen.Preview.IsPlaying, 5f, "the clip playing");
            Assert.That(_screen.Preview.IsPlayingPart, Is.False);
            yield return Wait(1.5f);
            Assert.That(_server.Ranges, Has.Length.EqualTo(1));
        }

        // review-final L7: a clip exactly one chunk long, too short to play as a part; the rest is past its end.
        [UnityTest]
        public IEnumerator AClipThatEndsWithItsFirstChunkPlays()
        {
            _clip = Wav(96000, (SonolusPreviewSlice.CHUNK_BYTES - 44) / 2);
            _server.Body = _clip;
            _server.Answer = request => request.From == 0 ? RangeServer.Part(0, _clip.Length, "*")
                : ("HTTP/1.1 416 Range Not Satisfiable\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", 0, 0);
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _screen.Preview.IsPlaying, 5f, "the clip playing");
            Assert.That(_cache.Find(_address, _preview), Is.Not.Null);
            Assert.That(_server.Ranges, Has.Length.EqualTo(2));
        }

        // review-final L4: the header is a WAV's, what follows is not one. The part stays, so nothing is asked for again.
        [UnityTest]
        public IEnumerator AClipThatCannotBeDecodedIsNotAskedForAgain([Values(false, true)] bool whole)
        {
            LogAssert.ignoreFailingMessages = true;
            if (whole)
            {
                _server.Answer = _ => ("HTTP/1.1 200 OK\r\nContent-Length: " + _clip.Length + "\r\nConnection: close\r\n\r\n", 0, _clip.Length);
            }

            _clip = new byte[SonolusPreviewSlice.CHUNK_BYTES * 3];
            new System.Random(1).NextBytes(_clip);
            Encoding.ASCII.GetBytes("RIFF1234WAVE").CopyTo(_clip, 0);
            _server.Body = _clip;
            for (int play = 0; play < 3; play++)
            {
                _screen.Preview.Play(_address, _preview, 0f, 0f);
                yield return WaitFor(() => !_screen.Preview.IsLoading, 5f, "the preview failing");
                Assert.That(_screen.Preview.IsPlaying, Is.False);
                Assert.That(_screen.Preview.LastFailure, Is.EqualTo("无法播放试听音乐。"));
                Assert.That(_server.Ranges, Has.Length.EqualTo(1));
            }

            Assert.That(PlayFiles(), Is.Empty);
            string kept = whole ? _cache.Find(_address, _preview) : _cache.FindPart(_address, _preview);
            Assert.That(kept, Is.Not.Null);
            File.Delete(kept);
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => !_screen.Preview.IsLoading, 5f, "the preview failing");
            Assert.That(_server.Ranges, Has.Length.EqualTo(1), "remembered even when the cache has dropped it");
        }

        // review-final L4: a cover in the ID3 tag longer than the first chunk; the rest comes in one more request, once.
        [UnityTest]
        public IEnumerator AnMp3WhoseTagFillsTheFirstChunkPlaysAfterOneMoreRequest()
        {
            const int TAG = 100000;
            const int FRAMES = 200;
            _clip = new byte[10 + TAG + FRAMES * 417];
            new byte[] { (byte)'I', (byte)'D', (byte)'3', 3, 0, 0, 0, TAG >> 14, (TAG >> 7) & 0x7f, TAG & 0x7f }.CopyTo(_clip, 0);
            for (int frame = 0; frame < FRAMES; frame++) new byte[] { 0xFF, 0xFB, 0x90, 0x00 }.CopyTo(_clip, 10 + TAG + frame * 417);
            _server.Body = _clip;
            for (int play = 0; play < 2; play++)
            {
                _screen.Preview.Play(_address, _preview, 0f, 0f);
                yield return WaitFor(() => !_screen.Preview.IsLoading, 5f, "the clip loading");
                Assert.That(_screen.Preview.LastFailure, Is.Null);
                Assert.That(_screen.Preview.IsPlaying, Is.True);
                Assert.That(_server.Ranges, Is.EqualTo(new[] { "bytes=0-65535", "bytes=65536-" }));
            }
        }

        // review-final L4: a copy to play from that cannot be written says nothing about what came in, which stays.
        [UnityTest]
        public IEnumerator APlaybackCopyThatCannotBeWrittenLosesNothing()
        {
            Directory.CreateDirectory(_cache.Directory);
            string blocked = Path.Combine(_cache.Directory, "playing");
            File.WriteAllText(blocked, "a file where the folder should be");
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => !_screen.Preview.IsLoading, 5f, "the preview failing");
            Assert.That(_screen.Preview.LastFailure, Is.Not.Null);
            File.Delete(blocked);
            _screen.Preview.Play(_address, _preview, 0f, 0f);
            yield return WaitFor(() => _screen.Preview.IsPlayingPart, 5f, "what came in playing");
            Assert.That(_server.Ranges, Has.Length.EqualTo(1));
        }

        // review-final L10: stopped at any point between writing the copy to play from and playing it.
        [UnityTest]
        public IEnumerator APreviewStoppedWhileItLoadsLeavesNoPlaybackCopy()
        {
            _cache.StorePart(_address, _preview, _clip, SonolusPreviewSlice.CHUNK_BYTES, ".wav");
            int stopped = 0;
            // Loading can take as little as two frames, so each is gone through many times.
            for (int round = 0; round < 40; round++)
            {
                _screen.Preview.Play(_address, _preview, 0f, 0f);
                for (int i = 0; i < round % 4 && _screen.Preview.IsLoading; i++) yield return null;
                bool loading = _screen.Preview.IsLoading;
                _screen.Preview.Stop(false);
                yield return Wait(0.05f);
                if (loading)
                {
                    stopped++;
                    Assert.That(PlayFiles(), Is.Empty, "stopped after " + round % 4 + " frames");
                }

                // One that played is still held open on a desktop when the player deletes it.
                foreach (string file in PlayFiles()) File.Delete(file);
            }

            Assert.That(stopped, Is.GreaterThanOrEqualTo(10));
        }

        private string[] PlayFiles()
        {
            string directory = Path.Combine(_cache.Directory, "playing");
            return Directory.Exists(directory) ? Directory.GetFiles(directory) : Array.Empty<string>();
        }

        private static IEnumerator WaitFor(Func<bool> condition, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!condition())
            {
                if (Time.realtimeSinceStartup > end) Assert.Fail("Timed out waiting for " + what + ".");
                yield return null;
            }
        }

        private static IEnumerator Wait(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end) yield return null;
        }

        /// <summary>A 16-bit mono WAV of a quiet tone.</summary>
        private static byte[] Wav(int rate, int samples)
        {
            var stream = new MemoryStream();
            var writer = new BinaryWriter(stream);
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + samples * 2);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(rate);
            writer.Write(rate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(samples * 2);
            for (int i = 0; i < samples; i++) writer.Write((short)(1000 * Math.Sin(i * 0.05)));
            writer.Flush();
            return stream.ToArray();
        }

        /// <summary>An HTTP/1.1 server on a loopback port that serves one resource and honours single byte ranges.</summary>
        internal sealed class RangeServer : IDisposable
        {
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly List<string> _ranges = new List<string>();
            private readonly List<string> _paths = new List<string>();

            internal RangeServer(byte[] body)
            {
                Body = body;
                _listener.Start();
                Url = "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port + "/clip";
                new Thread(Serve) { IsBackground = true }.Start();
            }

            internal string Url { get; }

            internal byte[] Body { get; set; }

            /// <summary>The head to answer a request with, and the part of <see cref="Body"/> after it; null for the server's own answer.</summary>
            internal Func<(int Index, string Path, int From, int To), (string Head, int Start, int Count)?> Answer { get; set; } = _ => null;

            /// <summary>A 206 with <paramref name="count"/> bytes from <paramref name="start"/>, of a resource said to be <paramref name="total"/> long.</summary>
            internal static (string Head, int Start, int Count) Part(int start, int count, string total) =>
                ("HTTP/1.1 206 Partial Content\r\nContent-Range: bytes " + start + "-" + (start + count - 1) + "/" + total
                    + "\r\nContent-Length: " + count + "\r\nConnection: close\r\n\r\n", start, count);

            /// <summary>Milliseconds to wait before answering the request of this index and range.</summary>
            internal Func<int, string, int> Delay { get; set; } = (_, __) => 0;

            /// <summary>Whether to answer the request of this index with a server error.</summary>
            internal Func<int, bool> Fail { get; set; } = _ => false;

            /// <summary>The Range header of every request so far, in order.</summary>
            internal string[] Ranges
            {
                get
                {
                    lock (_ranges) return _ranges.ToArray();
                }
            }

            /// <summary>The path of every request so far, in order.</summary>
            internal string[] Paths
            {
                get
                {
                    lock (_ranges) return _paths.ToArray();
                }
            }

            public void Dispose() => _listener.Stop();

            private void Serve()
            {
                while (true)
                {
                    try
                    {
                        using TcpClient client = _listener.AcceptTcpClient();
                        NetworkStream stream = client.GetStream();
                        var buffer = new byte[8192];
                        int read = stream.Read(buffer, 0, buffer.Length);
                        string head = Encoding.ASCII.GetString(buffer, 0, read);
                        string range = null;
                        foreach (string line in head.Split(new[] { "\r\n" }, StringSplitOptions.None))
                        {
                            if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase)) range = line.Substring(6).Trim();
                        }

                        int index;
                        lock (_ranges)
                        {
                            index = _ranges.Count;
                            _ranges.Add(range);
                            _paths.Add(head.Split(' ')[1]);
                        }

                        Thread.Sleep(Delay(index, range));
                        if (Fail(index))
                        {
                            Write(stream, "HTTP/1.1 500 Internal Server Error\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", null, 0, 0);
                            continue;
                        }

                        string[] asked = range?.Substring(6).Split('-');
                        if (asked != null && Answer((index, head.Split(' ')[1], int.Parse(asked[0]), asked[1].Length > 0 ? int.Parse(asked[1]) : -1))
                            is (string Head, int Start, int Count) given)
                        {
                            Write(stream, given.Head, given.Count > 0 ? Body : null, given.Start, given.Count);
                            continue;
                        }

                        int start = 0;
                        int end = Body.Length - 1;
                        if (range != null && range.StartsWith("bytes=", StringComparison.Ordinal))
                        {
                            string[] span = range.Substring(6).Split('-');
                            start = int.Parse(span[0]);
                            if (span[1].Length > 0) end = Math.Min(int.Parse(span[1]), Body.Length - 1);
                            Write(stream, "HTTP/1.1 206 Partial Content\r\nContent-Range: bytes " + start + "-" + end + "/" + Body.Length
                                + "\r\nContent-Length: " + (end - start + 1) + "\r\nConnection: close\r\n\r\n", Body, start, end - start + 1);
                        }
                        else
                        {
                            Write(stream, "HTTP/1.1 200 OK\r\nContent-Length: " + Body.Length + "\r\nConnection: close\r\n\r\n", Body, 0, Body.Length);
                        }
                    }
                    catch (Exception exception) when (exception is SocketException or ObjectDisposedException or InvalidOperationException
                        or IOException)
                    {
                        return;
                    }
                }
            }

            private static void Write(NetworkStream stream, string head, byte[] body, int offset, int count)
            {
                byte[] bytes = Encoding.ASCII.GetBytes(head);
                stream.Write(bytes, 0, bytes.Length);
                if (body != null) stream.Write(body, offset, count);
            }
        }
    }
}
