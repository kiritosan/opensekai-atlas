using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace OpenSekai.Infrastructure.Sonolus
{
    /// <summary>
    /// The one limit on what the game asks of any server, whatever page or feature asks it. Per host:
    /// at most <see cref="MAX_IN_FLIGHT"/> requests at once, and a token bucket of <see cref="BURST"/>
    /// requests refilled at <see cref="PER_SECOND"/> a second, so a page full of covers loads at once
    /// but nothing can keep asking without pause. A 429 or 503 stops requests to that host for its
    /// Retry-After (or <see cref="DEFAULT_BACKOFF_SECONDS"/>); until then they fail at once, unsent.
    /// Used from Unity's thread only.
    /// </summary>
    internal sealed class SonolusRequestGate
    {
        internal const int MAX_IN_FLIGHT = 4;
        internal const double BURST = 30;
        internal const double PER_SECOND = 4;
        internal const double DEFAULT_BACKOFF_SECONDS = 30;
        internal const double MAX_BACKOFF_SECONDS = 600;

        private static readonly Stopwatch _clock = Stopwatch.StartNew();

        private readonly Dictionary<string, Host> _hosts = new(StringComparer.OrdinalIgnoreCase);
        private readonly Func<double> _now;

        internal SonolusRequestGate(Func<double> now = null)
        {
            _now = now ?? (() => _clock.Elapsed.TotalSeconds);
        }

        internal static SonolusRequestGate Shared { get; } = new();

        /// <summary>Waits until a request to <paramref name="host"/> may be sent; dispose the result when it has finished.</summary>
        internal async UniTask<IDisposable> EnterAsync(string host, CancellationToken cancellationToken)
        {
            while (true)
            {
                IDisposable lease = TryEnter(host, out double blockedFor);
                if (lease != null)
                {
                    return lease;
                }

                if (blockedFor > 0)
                {
                    throw new SonolusException(
                        "服务器要求暂停请求，请 " + Math.Ceiling(blockedFor).ToString(CultureInfo.InvariantCulture) + " 秒后再试（429）。", 429);
                }

                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }
        }

        /// <summary>
        /// A lease when a request may go now; otherwise null, with <paramref name="blockedFor"/> the seconds
        /// left of a server-requested pause, or 0 when it only has to wait its turn.
        /// </summary>
        internal IDisposable TryEnter(string host, out double blockedFor)
        {
            Host state = StateOf(host);
            double now = _now();
            blockedFor = Math.Max(0, state.BlockedUntil - now);
            if (blockedFor > 0)
            {
                return null;
            }

            state.Tokens = Math.Min(BURST, state.Tokens + (now - state.UpdatedAt) * PER_SECOND);
            state.UpdatedAt = now;
            if (state.InFlight >= MAX_IN_FLIGHT || state.Tokens < 1)
            {
                return null;
            }

            state.Tokens -= 1;
            state.InFlight++;
            return new Lease(state);
        }

        /// <summary>The server answered 429 or 503: stop asking it for <paramref name="retryAfter"/> (its Retry-After header).</summary>
        internal void Backoff(string host, string retryAfter)
        {
            double seconds = DEFAULT_BACKOFF_SECONDS;
            if (double.TryParse(retryAfter, NumberStyles.Float, CultureInfo.InvariantCulture, out double given) && given > 0)
            {
                seconds = given;
            }
            else if (DateTimeOffset.TryParse(retryAfter, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset until))
            {
                seconds = Math.Max(1, (until - DateTimeOffset.UtcNow).TotalSeconds);
            }

            Host state = StateOf(host);
            state.BlockedUntil = Math.Max(state.BlockedUntil, _now() + Math.Min(seconds, MAX_BACKOFF_SECONDS));
        }

        private Host StateOf(string host)
        {
            string key = host ?? string.Empty;
            if (!_hosts.TryGetValue(key, out Host state))
            {
                state = new Host { Tokens = BURST, UpdatedAt = _now() };
                _hosts.Add(key, state);
            }

            return state;
        }

        private sealed class Host
        {
            internal double Tokens { get; set; }
            internal double UpdatedAt { get; set; }
            internal int InFlight { get; set; }
            internal double BlockedUntil { get; set; }
        }

        private sealed class Lease : IDisposable
        {
            private Host _host;

            internal Lease(Host host) => _host = host;

            public void Dispose()
            {
                if (_host == null)
                {
                    return;
                }

                _host.InFlight--;
                _host = null;
            }
        }
    }
}
