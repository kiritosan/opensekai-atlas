using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Sonolus;
using UnityEngine.TestTools;

namespace OpenSekai.Tests.EditMode.Sonolus
{
    public sealed class SonolusPreviewSliceTests
    {
        private const string BODY = "0123456789";

        // A VBR file's decoder reports the whole file's length from its Xing header even when only the first part is
        // there (the preview slice spike, 2026-12-09), so the first part's length is counted from its whole frames.
        [Test]
        public void TheSecondsOfAFirstPartAreItsWholeFrames()
        {
            // MPEG-1 layer III, 128 kbps, 44.1 kHz: 417-byte frames of 1152 samples.
            byte[] mpeg1 = Frames(new byte[] { 0xFF, 0xFB, 0x90, 0x00 }, 417, 10, 100);
            Assert.That(SonolusPreviewSlice.Mp3Seconds(mpeg1), Is.EqualTo(10 * 1152f / 44100).Within(1e-5), "the cut frame is not counted");

            byte[] tagged = new byte[10 + 20 + mpeg1.Length];
            Encoding.ASCII.GetBytes("ID3").CopyTo(tagged, 0);
            tagged[3] = 3;
            tagged[9] = 20;
            mpeg1.CopyTo(tagged, 30);
            Assert.That(SonolusPreviewSlice.Mp3Seconds(tagged), Is.EqualTo(10 * 1152f / 44100).Within(1e-5), "after an ID3 tag");

            // MPEG-2 layer III, 64 kbps, 22.05 kHz: 208-byte frames of 576 samples.
            byte[] mpeg2 = Frames(new byte[] { 0xFF, 0xF3, 0x80, 0x00 }, 208, 4, 0);
            Assert.That(SonolusPreviewSlice.Mp3Seconds(mpeg2), Is.EqualTo(4 * 576f / 22050).Within(1e-5));

            Assert.That(SonolusPreviewSlice.Mp3Seconds(Frames(new byte[] { 0xFF, 0xFB, 0x00, 0x00 }, 417, 3, 0)), Is.EqualTo(-1f), "free format");
            Assert.That(SonolusPreviewSlice.Mp3Seconds(new byte[64]), Is.EqualTo(-1f), "no frames");

            // What came in so far, at the start of a larger buffer.
            Assert.That(SonolusPreviewSlice.Mp3Seconds(mpeg1, 3 * 417 + 10), Is.EqualTo(3 * 1152f / 44100).Within(1e-5));
        }

        [Test]
        public void TheNextChunkIsAskedForHalfASecondBeforeTheEnd()
        {
            Assert.That(SonolusPreviewSlice.NeedsNext(1.0f, 1.6f), Is.False);
            Assert.That(SonolusPreviewSlice.NeedsNext(1.2f, 1.6f), Is.True);
            Assert.That(SonolusPreviewSlice.NeedsNext(0f, 0.4f), Is.True, "a part shorter than the lead asks at once");
        }

        [Test]
        public void AContentRangeIsReadOnlyWhenItAddsUp()
        {
            Assert.That(SonolusClient.TryParseContentRange("bytes 0-65535/480000", out long start, out long end, out long total), Is.True);
            Assert.That((start, end, total), Is.EqualTo((0L, 65535L, 480000L)));
            Assert.That(SonolusClient.TryParseContentRange("bytes 10-19/*", out _, out _, out total), Is.True);
            Assert.That(total, Is.EqualTo(-1));
            Assert.That(SonolusClient.TryParseContentRange("bytes 5-3/10", out _, out _, out _), Is.False);
            Assert.That(SonolusClient.TryParseContentRange("bytes 0-9/5", out _, out _, out _), Is.False);
            Assert.That(SonolusClient.TryParseContentRange("items 0-1/2", out _, out _, out _), Is.False);
            Assert.That(SonolusClient.TryParseContentRange(null, out _, out _, out _), Is.False);
        }

        [UnityTest]
        public IEnumerator ARangeComesBackWithWhereItStarts() => UniTask.ToCoroutine(async () =>
        {
            var ranges = new List<string>();
            using var server = new SonolusRequestGateTests.LocalServer(head => Ranged(head, ranges), wholeHead: true);
            SonolusRange first = await Download(server, 2, 5);
            Assert.That(Encoding.ASCII.GetString(first.Bytes), Is.EqualTo("2345"));
            Assert.That((first.Start, first.Total, first.ReachesEnd), Is.EqualTo((2L, 10L, false)));

            SonolusRange rest = await Download(server, 6, -1);
            Assert.That(Encoding.ASCII.GetString(rest.Bytes), Is.EqualTo("6789"));
            Assert.That(rest.ReachesEnd, Is.True);
            Assert.That(ranges, Is.EqualTo(new[] { "bytes=2-5", "bytes=6-" }));
        });

        [UnityTest]
        public IEnumerator AServerThatIgnoresTheRangeGivesTheWholeResource() => UniTask.ToCoroutine(async () =>
        {
            using var server = new SonolusRequestGateTests.LocalServer(_ => "HTTP/1.1 200 OK\r\nContent-Length: 10\r\n\r\n" + BODY);
            SonolusRange whole = await Download(server, 6, -1);
            Assert.That(Encoding.ASCII.GetString(whole.Bytes), Is.EqualTo(BODY));
            Assert.That((whole.Start, whole.ReachesEnd), Is.EqualTo((0L, true)));
        });

        [UnityTest]
        public IEnumerator APartThatIsNotTheOneAskedForIsRefused() => UniTask.ToCoroutine(async () =>
        {
            using var server = new SonolusRequestGateTests.LocalServer(
                _ => "HTTP/1.1 206 Partial Content\r\nContent-Range: bytes 0-3/10\r\nContent-Length: 4\r\n\r\n0123");
            SonolusException refused = null;
            try
            {
                await Download(server, 6, -1);
            }
            catch (SonolusException exception)
            {
                refused = exception;
            }

            Assert.That(refused, Is.Not.Null);
        });

        private static async UniTask<SonolusRange> Download(SonolusRequestGateTests.LocalServer server, long from, long to)
        {
            Func<string, string> previous = SonolusClient.CaptureResponder;
            SonolusClient.CaptureResponder = _ => server.Url("/clip");
            try
            {
                var client = new SonolusClient(SonolusServerAddress.Parse("https://range.test"));
                return await client.DownloadRangeAsync(new SonolusSrl(null, "/clip"), from, to, 1024, default);
            }
            finally
            {
                SonolusClient.CaptureResponder = previous;
            }
        }

        /// <summary>Answers a <c>Range: bytes=a-b</c> request for <see cref="BODY"/> as a server that honours it would.</summary>
        private static string Ranged(string head, List<string> ranges)
        {
            string range = null;
            foreach (string line in head.Split(new[] { "\r\n" }, StringSplitOptions.None))
            {
                if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase)) range = line.Substring(6).Trim();
            }

            lock (ranges) ranges.Add(range);
            string[] span = range.Substring(6).Split('-');
            int start = int.Parse(span[0]);
            int end = span[1].Length > 0 ? Math.Min(int.Parse(span[1]), BODY.Length - 1) : BODY.Length - 1;
            string part = BODY.Substring(start, end - start + 1);
            return "HTTP/1.1 206 Partial Content\r\nContent-Range: bytes " + start + "-" + end + "/" + BODY.Length
                + "\r\nContent-Length: " + part.Length + "\r\n\r\n" + part;
        }

        /// <summary><paramref name="count"/> frames of <paramref name="length"/> bytes behind <paramref name="header"/>, then a cut one.</summary>
        private static byte[] Frames(byte[] header, int length, int count, int cut)
        {
            var bytes = new byte[length * count + cut];
            for (int i = 0; i <= count; i++)
            {
                int at = i * length;
                for (int j = 0; j < header.Length && at + j < bytes.Length; j++) bytes[at + j] = header[j];
            }

            return bytes;
        }
    }
}
