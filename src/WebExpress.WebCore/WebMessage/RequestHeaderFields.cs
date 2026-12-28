using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;

namespace WebExpress.WebCore.WebMessage
{
    /// <summary>
    /// Represents the header fields of an HTTP request as defined in RFC 2616.
    /// </summary>
    public class RequestHeaderFields
    {
        private readonly IHeaderDictionary _headers;

        /// <summary>
        /// Gets the host.
        /// </summary>
        public string Host { get; private set; }

        /// <summary>
        /// Gets the connection. Keep-Alive or close.
        /// </summary>
        public string Connection { get; private set; }

        /// <summary>
        /// Gets the content length.
        /// </summary>
        public long ContentLength { get; private set; }

        /// <summary>
        /// Gets the content type.
        /// </summary>
        public string ContentType { get; private set; }

        /// <summary>
        /// Gets the language of the content.
        /// </summary>
        public string ContentLanguage { get; private set; }

        /// <summary>
        /// Gets the content codings applied to the body (for example "gzip"), as the
        /// Content-Encoding header lists them; null when the body is sent as is.
        /// </summary>
        /// <remarks>
        /// A content coding is a compression, not a character set: the charset of a text body
        /// travels as a parameter of the Content-Type header.
        /// </remarks>
        public string ContentEncoding { get; private set; }

        /// <summary>
        /// Gets the user agent.
        /// </summary>
        public string UserAgent { get; private set; }

        /// <summary>
        /// Gets the accepted media types.
        /// </summary>
        public IEnumerable<string> Accept { get; private set; }

        /// <summary>
        /// Gets the accepted encodings.
        /// </summary>
        public string AcceptEncoding { get; private set; }

        /// <summary>
        /// Gets the accepted languages.
        /// </summary>
        public IEnumerable<string> AcceptLanguage { get; private set; }

        /// <summary>
        /// Returns the access data name and password.
        /// </summary>
        public RequestAuthorization Authorization { get; private set; }

        /// <summary>
        /// Gets the cookies.
        /// </summary>
        public IEnumerable<Cookie> Cookies { get; } = [];

        /// <summary>
        /// Gets the referer. The referer header echoes the absolute or partial address from
        /// which a resource was requested. The Referer header allows a server to identify referring
        /// pages from which people visit or where requested resources are used.
        /// </summary>
        public string Referer { get; private set; }

        /// <summary>
        /// Allows cookie-authenticated mutations to reject cross-origin browser requests.
        /// </summary>
        public string Origin { get; private set; }

        /// <summary>
        /// Requires a browser preflight before another origin can invoke authentication mutations.
        /// </summary>
        public string AuthenticationRequest { get; private set; }

        /// <summary>
        /// Gets the X-WebExpress-Elevation header. A script that can ask the caller to confirm a
        /// privileged action sends it, so a page it loads is answered with the challenge instead of a
        /// page explaining that the address needs a confirmation.
        /// </summary>
        public string ElevationRequest { get; private set; }

        /// <summary>
        /// Gets the Sec-Fetch-Site header. Browsers set it themselves and scripts cannot forge it,
        /// so it tells reliably whether a request was triggered by another site.
        /// </summary>
        public string SecFetchSite { get; private set; }

        /// <summary>
        /// Gets the If-None-Match header value. It carries the entity tag (ETag) the client already
        /// holds and is used for conditional requests so unchanged resources can be answered with 304.
        /// </summary>
        public string IfNoneMatch { get; private set; }

        /// <summary>
        /// Gets the Range header value. A media player asks for a part of a file with it, to
        /// seek without loading everything before the position.
        /// </summary>
        public string Range { get; private set; }

        /// <summary>
        /// Gets the If-Range header value. It carries the entity tag of the version a range
        /// belongs to, so a part of a changed resource is never joined to parts of the old one.
        /// </summary>
        public string IfRange { get; private set; }

        /// <summary>
        /// Gets the X-Forwarded-For header, the chain of addresses a request passed through on its
        /// way to the server. Anyone can send it, so it is only meaningful on a request that comes
        /// from a trusted proxy (see <see cref="ForwardedClientResolver"/>).
        /// </summary>
        public string XForwardedFor { get; private set; }

        /// <summary>
        /// Gets the upgrade header (e.g. "websocket" for WebSocket upgrades).
        /// </summary>
        public string Upgrade { get; private set; }

        /// <summary>
        /// Gets the Sec-WebSocket-Key header value if present.
        /// </summary>
        public string SecWebSocketKey { get; private set; }

        /// <summary>
        /// Gets the Sec-WebSocket-Protocol header value if present.
        /// </summary>
        public string SecWebSocketProtocol { get; private set; }

        /// <summary>
        /// Gets the Sec-WebSocket-Version header value if present.
        /// </summary>
        public string SecWebSocketVersion { get; private set; }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="contextFeatures">Initial set of features.</param>
        internal RequestHeaderFields(IFeatureCollection contextFeatures)
        {
            var requestFeature = contextFeatures.Get<IHttpRequestFeature>();

            _headers = requestFeature.Headers;

            Host = requestFeature.Headers.Host;
            Connection = requestFeature.Headers.Connection;
            ContentType = requestFeature.Headers.ContentType;
            ContentLength = requestFeature.Headers.ContentLength ?? 0;
            ContentLanguage = requestFeature.Headers.ContentLanguage;
            ContentEncoding = requestFeature.Headers.ContentEncoding.Count != 0 ? requestFeature.Headers.ContentEncoding.ToString() : null;
            Accept = requestFeature.Headers.Accept;
            AcceptEncoding = requestFeature.Headers.AcceptEncoding;
            // materialized, as a lazy query would split the header again on every read
            AcceptLanguage = [.. requestFeature.Headers.AcceptLanguage.SelectMany(x => x.Split(';', StringSplitOptions.RemoveEmptyEntries))];
            UserAgent = requestFeature.Headers.UserAgent;
            Referer = requestFeature.Headers.Referer;
            Origin = requestFeature.Headers.Origin;
            AuthenticationRequest = requestFeature.Headers["X-WebExpress-Auth"];
            ElevationRequest = requestFeature.Headers["X-WebExpress-Elevation"];
            SecFetchSite = requestFeature.Headers["Sec-Fetch-Site"];
            IfNoneMatch = requestFeature.Headers.IfNoneMatch;
            Range = requestFeature.Headers.Range;
            IfRange = requestFeature.Headers.IfRange;
            XForwardedFor = requestFeature.Headers["X-Forwarded-For"];
            Upgrade = requestFeature.Headers.Upgrade;
            SecWebSocketKey = requestFeature.Headers.SecWebSocketKey;
            SecWebSocketProtocol = requestFeature.Headers.SecWebSocketProtocol;
            SecWebSocketVersion = requestFeature.Headers.SecWebSocketVersion;

            Cookies = ParseCookies(requestFeature.Headers.Cookie);

            Authorization = RequestAuthorization.Parse(requestFeature.Headers.Authorization);
        }

        /// <summary>
        /// Returns the value of a header by its name, for a protocol whose headers have no
        /// property of their own.
        /// </summary>
        /// <param name="name">The name of the header. Case is ignored.</param>
        /// <returns>
        /// The value, the values of a repeated header joined by commas, or <see langword="null"/>
        /// when the request does not carry the header.
        /// </returns>
        public string GetValue(string name)
        {
            return !string.IsNullOrWhiteSpace(name) && _headers is not null && _headers.TryGetValue(name, out var values)
                ? values.ToString()
                : null;
        }

        /// <summary>
        /// Parses the cookie header once per request. The cookies are read several times while a
        /// request is handled - the session lookup alone does so twice - and a lazy query would
        /// split the header and allocate every cookie anew on each of those reads.
        /// </summary>
        /// <param name="headerValues">The values of the cookie header.</param>
        /// <returns>The well-formed cookies; a malformed one is skipped.</returns>
        private static List<Cookie> ParseCookies(IEnumerable<string> headerValues)
        {
            var cookies = new List<Cookie>();

            foreach (var pair in headerValues.SelectMany(c => c.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            {
                var eqIndex = pair.IndexOf('=');
                if (eqIndex < 0)
                {
                    continue;
                }

                try
                {
                    cookies.Add(new Cookie(pair[..eqIndex].Trim(), pair[(eqIndex + 1)..].Trim()));
                }
                catch (CookieException)
                {
                    // a cookie another site on the same host set with a name or value the
                    // cookie type rejects must not fail the request
                }
            }

            return cookies;
        }
    }
}
