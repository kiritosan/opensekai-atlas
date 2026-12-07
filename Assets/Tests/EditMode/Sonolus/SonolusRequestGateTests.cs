using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenSekai.Infrastructure.Sonolus;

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
        }
    }
}
