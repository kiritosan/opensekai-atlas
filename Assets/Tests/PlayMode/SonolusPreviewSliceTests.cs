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
            SonolusClient.CaptureResponder = _ => _server.Url;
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
            private readonly byte[] _body;
            private readonly List<string> _ranges = new List<string>();

            internal RangeServer(byte[] body)
            {
                _body = body;
                _listener.Start();
                Url = "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port + "/clip";
                new Thread(Serve) { IsBackground = true }.Start();
            }

            internal string Url { get; }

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
                        }

                        Thread.Sleep(Delay(index, range));
                        if (Fail(index))
                        {
                            Write(stream, "HTTP/1.1 500 Internal Server Error\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", null, 0, 0);
                            continue;
                        }

                        int start = 0;
                        int end = _body.Length - 1;
                        if (range != null && range.StartsWith("bytes=", StringComparison.Ordinal))
                        {
                            string[] span = range.Substring(6).Split('-');
                            start = int.Parse(span[0]);
                            if (span[1].Length > 0) end = Math.Min(int.Parse(span[1]), _body.Length - 1);
                            Write(stream, "HTTP/1.1 206 Partial Content\r\nContent-Range: bytes " + start + "-" + end + "/" + _body.Length
                                + "\r\nContent-Length: " + (end - start + 1) + "\r\nConnection: close\r\n\r\n", _body, start, end - start + 1);
                        }
                        else
                        {
                            Write(stream, "HTTP/1.1 200 OK\r\nContent-Length: " + _body.Length + "\r\nConnection: close\r\n\r\n", _body, 0, _body.Length);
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
