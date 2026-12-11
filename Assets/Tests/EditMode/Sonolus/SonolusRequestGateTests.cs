using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using OpenSekai.Infrastructure.Sonolus;
using UnityEngine.Networking;
using UnityEngine.TestTools;

namespace OpenSekai.Tests.EditMode.Sonolus
{
    public sealed class SonolusRequestGateTests
    {
        private double _now;

        private SonolusRequestGate Gate() => new(() => _now);

        [SetUp]
        public void SetUp() => _now = 100;

        [Test]
        public void AHostGetsAFewRequestsAtOnce()
        {
            var gate = Gate();
            var leases = new List<IDisposable>();
            for (int i = 0; i < SonolusRequestGate.MAX_IN_FLIGHT; i++)
            {
                leases.Add(gate.TryEnter("charts.test", out _));
            }

            Assert.That(leases, Has.None.Null);
            Assert.That(gate.TryEnter("charts.test", out double blocked), Is.Null, "the next waits for one to finish");
            Assert.That(blocked, Is.Zero);
            Assert.That(gate.TryEnter("other.test", out _), Is.Not.Null, "another host has its own limit");

            leases[0].Dispose();
            leases[0].Dispose();
            Assert.That(gate.TryEnter("charts.test", out _), Is.Not.Null);
            Assert.That(gate.TryEnter("charts.test", out _), Is.Null, "a lease is returned once");
        }

        [Test]
        public void ABurstIsAllowedThenRequestsComeAtTheRefillRate()
        {
            var gate = Gate();
            int sent = 0;
            for (int i = 0; i < 100; i++)
            {
                using IDisposable lease = gate.TryEnter("charts.test", out _);
                if (lease == null) break;
                sent++;
            }

            Assert.That(sent, Is.EqualTo((int)SonolusRequestGate.BURST));
            Assert.That(gate.TryEnter("charts.test", out _), Is.Null);

            _now += 1;
            int refilled = 0;
            while (true)
            {
                using IDisposable lease = gate.TryEnter("charts.test", out _);
                if (lease == null) break;
                refilled++;
            }

            Assert.That(refilled, Is.EqualTo((int)SonolusRequestGate.PER_SECOND));
        }

        [TestCase("12", 12)]
        [TestCase(null, SonolusRequestGate.DEFAULT_BACKOFF_SECONDS)]
        [TestCase("soon", SonolusRequestGate.DEFAULT_BACKOFF_SECONDS)]
        [TestCase("86400", SonolusRequestGate.MAX_BACKOFF_SECONDS)]
        public void AServerThatAsksToSlowDownIsLeftAloneForItsRetryAfter(string retryAfter, double seconds)
        {
            var gate = Gate();
            gate.Backoff("charts.test", retryAfter);
            Assert.That(gate.TryEnter("charts.test", out double blocked), Is.Null);
            Assert.That(blocked, Is.EqualTo(seconds).Within(1e-6));
            Assert.That(gate.TryEnter("other.test", out _), Is.Not.Null);

            _now += seconds - 0.5;
            Assert.That(gate.TryEnter("charts.test", out _), Is.Null);
            _now += 1;
            Assert.That(gate.TryEnter("charts.test", out _), Is.Not.Null);
        }

        [Test]
        public void ABlockedHostFailsAtOnceInsteadOfWaiting()
        {
            var gate = Gate();
            gate.Backoff("charts.test", "60");
            var exception = Assert.Throws<SonolusException>(() => gate.EnterAsync("charts.test", default).GetAwaiter().GetResult());
            Assert.That(exception.Status, Is.EqualTo(429));
            Assert.That(exception.Message, Does.Contain("60 秒"));
            Assert.That(exception.IsLocalRefusal, Is.True, "nothing was sent, so nothing waits on an answer (P2-17)");
        }

        // ---------------------------------------------------------------- redirects (P2-3), against local servers

        // review-check 七: a redirect's body is not the download. A backend that reads it would fill the bar and then
        // drop it back to the start of the next hop, so a 3xx hop reports no progress at all.
        [TestCase(301)]
        [TestCase(302)]
        [TestCase(303)]
        [TestCase(307)]
        [TestCase(308)]
        public void ARedirectHopReportsNoProgress(long status)
        {
            Assert.That(SonolusClient.TryProgress(status, 100, 100, out _), Is.False);
        }

        [Test]
        public void TheHopWithTheFileReportsItsShareOrUnknown()
        {
            Assert.That(SonolusClient.TryProgress(200, 100, 50, out float half), Is.True);
            Assert.That(half, Is.EqualTo(0.5f));
            Assert.That(SonolusClient.TryProgress(200, -1, 50, out float unknown), Is.True);
            Assert.That(unknown, Is.EqualTo(-1f), "no Content-Length");
            Assert.That(SonolusClient.TryProgress(0, 100, 0, out float waiting), Is.True, "no headers yet");
            Assert.That(waiting, Is.Zero);
        }

        // A redirect to another host is a request of that host's: it waits its turn in that host's gate.
        [UnityTest]
        public IEnumerator ARedirectWaitsForTheGateOfTheHostItGoesTo() => UniTask.ToCoroutine(async () =>
        {
            using var cdn = new LocalServer(path => Ok("cover"));
            using var api = new LocalServer(path => Redirect(cdn.Url("/cover")));
            var gate = Gate();
            var held = new List<IDisposable>();
            for (int i = 0; i < SonolusRequestGate.MAX_IN_FLIGHT; i++) held.Add(gate.TryEnter(cdn.Host, out _));

            UniTask<string> sent = Send(api.Url("/cover"), gate);
            for (int i = 0; i < 30 && api.Requests == 0; i++) await UniTask.Delay(20, DelayType.Realtime);
            await UniTask.Delay(200, DelayType.Realtime);
            Assert.That(api.Requests, Is.EqualTo(1));
            Assert.That(cdn.Requests, Is.Zero, "the hop to the CDN waits while the CDN's own limit is full");

            held[0].Dispose();
            Assert.That(await sent, Is.EqualTo("cover"));
            Assert.That(cdn.Requests, Is.EqualTo(1));
        });

        // A 429 from the host a redirect led to pauses that host, not the one that sent us there.
        [UnityTest]
        public IEnumerator ATooManyRequestsAnswerPausesTheHostThatGaveIt() => UniTask.ToCoroutine(async () =>
        {
            using var cdn = new LocalServer(path => "HTTP/1.1 429 Too Many Requests\r\nRetry-After: 60\r\nContent-Length: 0\r\n\r\n");
            using var api = new LocalServer(path => Redirect(cdn.Url("/cover")));
            var gate = Gate();

            SonolusException refused = null;
            try
            {
                await Send(api.Url("/cover"), gate);
            }
            catch (SonolusException exception)
            {
                refused = exception;
            }

            Assert.That(refused?.Status, Is.EqualTo(429));
            Assert.That(gate.TryEnter(cdn.Host, out double blocked), Is.Null);
            Assert.That(blocked, Is.EqualTo(60).Within(1));
            Assert.That(gate.TryEnter(api.Host, out _), Is.Not.Null, "the server that redirected is not paused");
        });

        [UnityTest]
        public IEnumerator RedirectsStopAfterTheirLimit() => UniTask.ToCoroutine(async () =>
        {
            LocalServer loop = null;
            using var server = loop = new LocalServer(path => Redirect(loop.Url(path + "x")));
            SonolusException refused = null;
            try
            {
                await Send(server.Url("/a"), Gate());
            }
            catch (SonolusException exception)
            {
                refused = exception;
            }

            Assert.That(refused, Is.Not.Null);
            Assert.That(server.Requests, Is.EqualTo(SonolusClient.MAX_REDIRECTS + 1));
        });

        [Test]
        public void ARedirectMayChangeHostButNeverLeaveHttps()
        {
            var from = new Uri("https://charts.test/sonolus/levels/a");
            Assert.That(SonolusClient.RedirectTarget(from, "https://cdn.test/a.png"), Is.EqualTo("https://cdn.test/a.png"));
            Assert.That(SonolusClient.RedirectTarget(from, "/files/a.png"), Is.EqualTo("https://charts.test/files/a.png"));
            Assert.Throws<SonolusException>(() => SonolusClient.RedirectTarget(from, "http://cdn.test/a.png"));
            Assert.Throws<SonolusException>(() => SonolusClient.RedirectTarget(from, "ftp://cdn.test/a.png"));
            Assert.Throws<SonolusException>(() => SonolusClient.RedirectTarget(from, null));
            Assert.Throws<SonolusException>(() => SonolusClient.RedirectTarget(from, "https:///x"), "an address with no host");
        }

        // review-check: the time limit is the download's too. Each hop alone fits in it; the two together do not.
        [UnityTest]
        public IEnumerator RedirectsShareOneTimeLimit() => UniTask.ToCoroutine(async () =>
        {
            using var cdn = new LocalServer(path =>
            {
                Thread.Sleep(1500);
                return Ok("cover");
            });
            using var api = new LocalServer(path =>
            {
                Thread.Sleep(1500);
                return Redirect(cdn.Url("/cover"));
            });

            SonolusException refused = null;
            try
            {
                await Send(api.Url("/cover"), Gate(), timeout: 2);
            }
            catch (SonolusException exception)
            {
                refused = exception;
            }

            Assert.That(refused, Is.Not.Null, "1.5 s and 1.5 s is past a 2 s limit");
            Assert.That(refused.IsTooLarge, Is.False);
            Assert.That(api.Requests, Is.EqualTo(1));
        });

        private static async UniTask<string> Send(string url, SonolusRequestGate gate, int timeout = 10)
        {
            using UnityWebRequest request = await SonolusClient.SendAsync(url, hop =>
            {
                UnityWebRequest get = UnityWebRequest.Get(hop);
                get.timeout = timeout;
                return get;
            }, 1024, null, default, gate);
            return request.downloadHandler.text;
        }

        private static string Ok(string body) =>
            "HTTP/1.1 200 OK\r\nContent-Length: " + Encoding.ASCII.GetByteCount(body) + "\r\n\r\n" + body;

        private static string Redirect(string location) =>
            "HTTP/1.1 302 Found\r\nLocation: " + location + "\r\nContent-Length: 0\r\n\r\n";

        /// <summary>An HTTP/1.1 server on a loopback port that answers each request from its path and closes.</summary>
        internal sealed class LocalServer : IDisposable
        {
            private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
            private readonly Func<string, string> _answer;
            private readonly bool _wholeHead;
            private int _requests;

            /// <param name="wholeHead">Give <paramref name="answer"/> the request line and headers rather than the path alone.</param>
            internal LocalServer(Func<string, string> answer, bool wholeHead = false)
            {
                _answer = answer;
                _wholeHead = wholeHead;
                _listener.Start();
                Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                new Thread(Serve) { IsBackground = true }.Start();
            }

            internal int Port { get; }
            internal string Host => "127.0.0.1:" + Port;
            internal int Requests => Volatile.Read(ref _requests);

            internal string Url(string path) => "http://" + Host + path;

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
                        string path = head.Split(' ').Length > 1 ? head.Split(' ')[1] : "/";
                        Interlocked.Increment(ref _requests);
                        string answer = _answer(_wholeHead ? head : path);
                        answer = answer.Replace("\r\n\r\n", "\r\nConnection: close\r\n\r\n");
                        byte[] bytes = Encoding.ASCII.GetBytes(answer);
                        stream.Write(bytes, 0, bytes.Length);
                    }
                    catch (Exception exception) when (exception is SocketException or ObjectDisposedException or InvalidOperationException
                        or System.IO.IOException)
                    {
                        return;
                    }
                }
            }
        }
    }
}
