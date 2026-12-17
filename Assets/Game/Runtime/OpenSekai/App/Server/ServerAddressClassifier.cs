using System;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.Server
{
    /// <summary>What an address typed into 添加服务器 looks like, before anything is fetched.</summary>
    internal enum ServerAddressGuess
    {
        /// <summary>Neither a Sonolus server nor an HTTPS website; <see cref="ServerAddressClassifier.Classification.Error"/> says why.</summary>
        Invalid,

        /// <summary>A Sonolus link (share link, <c>sonolus://</c>, a level page): only a Sonolus server will do.</summary>
        Sonolus,

        /// <summary>Could be either: ask it for its Sonolus card, and add it as a website when it has none.</summary>
        SonolusOrWeb,

        /// <summary>A website, added without asking (opensekai.com, or an address no Sonolus server could have).</summary>
        Web
    }

    /// <summary>
    /// Sorts an address into a Sonolus server or a website, so the player never picks the type:
    /// what the address says decides when it can, and otherwise the server is asked for
    /// <c>/sonolus/info</c>; an answer that is not Sonolus data makes it a website.
    /// </summary>
    internal static class ServerAddressClassifier
    {
        internal readonly struct Classification
        {
            internal Classification(ServerAddressGuess guess, SonolusServerAddress sonolus, string web, string error)
            {
                Guess = guess;
                Sonolus = sonolus;
                Web = web;
                Error = error;
            }

            internal ServerAddressGuess Guess { get; }

            /// <summary>The Sonolus server to ask, for <see cref="ServerAddressGuess.Sonolus"/> and <see cref="ServerAddressGuess.SonolusOrWeb"/>.</summary>
            internal SonolusServerAddress Sonolus { get; }

            /// <summary>The website address to save, for <see cref="ServerAddressGuess.Web"/> and <see cref="ServerAddressGuess.SonolusOrWeb"/>.</summary>
            internal string Web { get; }

            internal string Error { get; }
        }

        internal static Classification Classify(string input)
        {
            string text = (input ?? string.Empty).Trim();
            bool sonolus = SonolusServerAddress.TryParse(text, out SonolusServerAddress server, out string level, out string sonolusError);
            string web = ServerRegistry.NormalizeWebAddress(text, out string webError);
            if (text.Length == 0)
            {
                return new Classification(ServerAddressGuess.Invalid, null, null, L.T("请输入服务器地址。"));
            }

            if (IsSonolusLink(text, web) || (sonolus && level != null))
            {
                return sonolus
                    ? new Classification(ServerAddressGuess.Sonolus, server, null, null)
                    : new Classification(ServerAddressGuess.Invalid, null, null, sonolusError);
            }

            if (web != null && IsOpenSekaiSite(web))
            {
                return new Classification(ServerAddressGuess.Web, null, web, null);
            }

            if (sonolus)
            {
                return new Classification(web != null ? ServerAddressGuess.SonolusOrWeb : ServerAddressGuess.Sonolus, server, web, null);
            }

            return web != null
                ? new Classification(ServerAddressGuess.Web, null, web, null)
                : new Classification(ServerAddressGuess.Invalid, null, null, webError ?? sonolusError);
        }

        /// <summary>
        /// Whether a failed <c>/sonolus/info</c> request means the address is a website: it answered, just not with
        /// Sonolus data, or said there is no such endpoint (404, 405, 410). Anything else (a network failure, a busy or
        /// failing server, rate limiting, an answer over the size limit) tells nothing, so it is reported instead and
        /// nothing is saved (P2-1).
        /// </summary>
        internal static bool MeansWebsite(SonolusException exception) =>
            exception.IsNotSonolusData || exception.Status is 404 or 405 or 410;

        // opensekai.com (with or without www) is a website and is added as one without asking it for /sonolus/info.
        internal static bool IsOpenSekaiSite(string address) =>
            Uri.TryCreate(address, UriKind.Absolute, out Uri uri) && uri.Scheme == Uri.UriSchemeHttps
            && uri.IsDefaultPort && (string.Equals(uri.Host, "opensekai.com", StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Host, "www.opensekai.com", StringComparison.OrdinalIgnoreCase));

        // The host decides for open.sonolus.com: a website may well carry that name in its path or query.
        private static bool IsSonolusLink(string text, string web) =>
            text.StartsWith("sonolus:", StringComparison.OrdinalIgnoreCase)
            || (Uri.TryCreate(web, UriKind.Absolute, out Uri uri)
                && string.Equals(uri.Host, "open.sonolus.com", StringComparison.OrdinalIgnoreCase));
    }
}
