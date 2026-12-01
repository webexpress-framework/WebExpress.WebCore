using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using WebExpress.WebCore.WebApplication;
using WebExpress.WebCore.WebEndpoint;
using WebExpress.WebCore.WebParameter;
using WebExpress.WebCore.WebSession.Model;
using WebExpress.WebCore.WebUri;

namespace WebExpress.WebCore.WebMessage
{
    /// <summary>
    /// Common base class for incoming requests (see RFC 2616). It extracts and exposes the
    /// information shared by every request type — HTTP method, URI, header fields, client and
    /// server endpoints, session, culture, and the query and session parameters. Concrete
    /// requests such as <see cref="Request"/> and <see cref="RequestWebSocket"/> build on it.
    /// </summary>
    public abstract class RequestBase : IRequest
    {
        private readonly ParameterDictionary _param = [];

        /// <summary>
        /// Gets or sets the most distinct parameters one request may carry.
        /// </summary>
        /// <remarks>
        /// Query, form and text bodies are split into parameters by the client's say; without a
        /// bound a single body of short pairs grew a dictionary of hundreds of thousands of
        /// entries. Further keys are dropped; a repeated key still replaces its earlier value.
        /// </remarks>
        public static int MaxParameters { get; set; } = 1024;
        private Session _session;

        internal Session ExistingSession { get => _session; set => _session = value; }
        internal string QueryString { get; private set; }

        /// <summary>
        /// Gets the context of the web server.
        /// </summary>
        public IHttpServerContext HttpServerContext { get; protected set; }

        /// <summary>
        /// Gets the application context associated with the current component.
        /// </summary>
        public IApplicationContext ApplicationContext { get; internal set; }

        /// <summary>
        /// Gets the context information associated with the current endpoint.
        /// </summary>
        public IEndpointContext EndpointContext { get; internal set; }

        /// <summary>
        /// Gets the request method (e.g. POST).
        /// </summary>
        public RequestMethod Method { get; private set; }

        /// <summary>
        /// Gets or sets the uri.
        /// </summary>
        public UriEndpoint Uri { get; set; }

        /// <summary>
        /// Creates optional application state only when a caller needs it; authentication never depends on it.
        /// </summary>
        public Session Session => _session ??= WebEx.ComponentHub?.SessionManager?.GetSession(this);

        /// <summary>
        /// Gets the http version.
        /// </summary>
        public string Protocol { get; private set; }

        /// <summary>
        /// Gets the options from the header.
        /// </summary>
        public RequestHeaderFields Header { get; private set; }

        /// <summary>
        /// Gets the ip address and port number of the server to which the request is made.
        /// </summary>
        public EndPoint LocalEndPoint { get; private set; }

        /// <summary>
        /// Gets the ip address and port number of the client from which the request originated.
        /// </summary>
        public EndPoint RemoteEndPoint { get; private set; }

        /// <summary>
        /// Gets the address of the client the request came from, resolved by the server through
        /// its trusted proxies; without a resolution, the address of the connection.
        /// </summary>
        public IPAddress ClientAddress
        {
            get => _clientAddress ?? (RemoteEndPoint as IPEndPoint)?.Address;
            internal set => _clientAddress = value;
        }

        private IPAddress _clientAddress;

        /// <summary>
        /// Gets a boolean value that indicates whether the tcp connection used to send the request uses the secure sockets layer (ssl) protocol.
        /// </summary>
        public bool IsSecureConnection { get; private set; }

        /// <summary>
        /// Gets the shema. This can be http or https.
        /// </summary>
        public UriScheme Scheme { get; private set; }

        /// <summary>
        /// Gets the request identifier of the incoming http request.
        /// </summary>
        public string RequestTraceIdentifier { get; private set; }

        /// <summary>
        /// Gets the culture.
        /// </summary>
        /// <remarks>
        /// Every translation and every date or number format of a render reads it, hundreds of
        /// times per page, so it is resolved once per request. The instance is the shared,
        /// read-only one of <see cref="CultureInfo.GetCultureInfo(string)"/>, since it is handed
        /// to code the request does not control.
        /// </remarks>
        public CultureInfo Culture => _culture ??= ResolveCulture();

        private CultureInfo _culture;

        /// <summary>
        /// Gets the collection of parameters associated with the request.
        /// </summary>
        public IEnumerable<IParameter> Parameters => _param.Values;

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="contextFeatures">Initial set of features.</param>
        /// <param name="header">The header.</param>
        /// <param name="httpServerContext">The context of the web server.</param>
        internal RequestBase(IFeatureCollection contextFeatures, RequestHeaderFields header, IHttpServerContext httpServerContext)
        {
            var connectionFeature = contextFeatures.Get<IHttpConnectionFeature>();
            var requestFeature = contextFeatures.Get<IHttpRequestFeature>();
            var requestIdentifierFeature = contextFeatures.Get<IHttpRequestIdentifierFeature>();

            HttpServerContext = httpServerContext;
            RequestTraceIdentifier = requestIdentifierFeature.TraceIdentifier;
            Protocol = requestFeature.Protocol;

            Scheme = requestFeature.Scheme.ToLowerInvariant() switch
            {
                "http" => UriScheme.Http,
                "https" => UriScheme.Https,
                "ftp" => UriScheme.FTP,
                "file" => UriScheme.File,
                "mailto" => UriScheme.Mailto,
                "ldap" => UriScheme.Ldap,
                _ => UriScheme.Http

            };
            Method = requestFeature.Method.ToUpperInvariant() switch
            {
                "GET" => RequestMethod.GET,
                "POST" => RequestMethod.POST,
                "PUT" => RequestMethod.PUT,
                "DELETE" => RequestMethod.DELETE,
                "HEAD" => RequestMethod.HEAD,
                "PATCH" => RequestMethod.PATCH,
                // a method the framework does not implement must not reach a GET handler, which
                // would answer an OPTIONS preflight or a PROPFIND with the resource itself
                _ => RequestMethod.NONE
            };

            Header = header;

            LocalEndPoint = new IPEndPoint(connectionFeature.LocalIpAddress, connectionFeature.LocalPort);
            RemoteEndPoint = new IPEndPoint(connectionFeature.RemoteIpAddress, connectionFeature.RemotePort);
            var requestHost = new HostString(Header.Host);

            Uri = new UriEndpoint
            (
                Scheme,
                new UriAuthority()
                {
                    Host = requestHost.Host,
                    // an omitted host port denotes the scheme default, never the internal listener port
                    Port = requestHost.Port
                },
                requestFeature.RawTarget
            );

            QueryString = requestFeature.QueryString;
            ParseQueryParams(QueryString);
            if (Header.Cookies.Any(x => x.Name == "session")) { ParseSessionParams(); }
        }

        /// <summary>
        /// Returns the parameters from the reuest query (for example, http://www.example.com?key=value).
        /// </summary>
        /// <param name="query">The query.</param>
        private void ParseQueryParams(string query)
        {
            query = query.TrimStart('?');

            // in order, so a repeated key always resolves to its last occurrence
            foreach (var param in query.Split('&'))
            {
                if (!string.IsNullOrWhiteSpace(param))
                {
                    // the query is url-encoded, unlike a multipart body, so key and value are
                    // decoded here; a value may contain '=' itself
                    var split = param.Split('=', 2);
                    var key = System.Web.HttpUtility.UrlDecode(split[0]);
                    var value = split.Length > 1 ? System.Web.HttpUtility.UrlDecode(split[1]) : null;

                    AddParameter(new Parameter(key, value, ParameterScope.Parameter));
                }
            }
        }

        /// <summary>
        /// Determines the culture from the first language the client accepts (see RFC 5646),
        /// falling back to the culture of the server.
        /// </summary>
        /// <remarks>
        /// curl, health checks and many XHR calls send no Accept-Language; such a request is
        /// answered from the fallback without an exception, which was thrown and swallowed on
        /// every read before.
        /// Only cultures the runtime predefines are accepted. The runtime caches every culture
        /// it hands out by name for the lifetime of the process, and with ICU nearly every
        /// well-formed tag would be accepted, so a client sending ever new tags could grow
        /// that cache without bound.
        /// </remarks>
        /// <returns>The culture of the request.</returns>
        private CultureInfo ResolveCulture()
        {
            var language = Header?.AcceptLanguage?.FirstOrDefault()?
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault();

            // "*" is the wildcard of the header, not a language
            if (!string.IsNullOrWhiteSpace(language) && language != "*")
            {
                try
                {
                    return CultureInfo.GetCultureInfo(language, predefinedOnly: true);
                }
                catch (CultureNotFoundException)
                {
                    // a tag the client may send but the runtime does not know
                }
            }

            return HttpServerContext?.Culture ?? CultureInfo.CurrentCulture;
        }

        /// <summary>
        /// Parse the session parameters.
        /// </summary>
        private void ParseSessionParams()
        {
            var property = Session?.GetProperty<SessionPropertyParameter>();
            if (property is not null && property.Params is not null)
            {
                foreach (var param in property.Params)
                {
                    AddParameter(new Parameter(param.Key?.ToLowerInvariant(), param.Value.Value, ParameterScope.Session));
                }
            }
        }

        /// <summary>
        /// Adds several parameters.
        /// </summary>
        /// <param name="param">The parameters.</param>
        public void AddParameter(IEnumerable<Parameter> param)
        {
            foreach (var p in param)
            {
                AddParameter(p);
            }
        }

        /// <summary>
        /// Adds one parameter.
        /// </summary>
        /// <param name="param">The parameter.</param>
        public void AddParameter(Parameter param)
        {
            var key = param.Key?.ToLowerInvariant();

            if (key is null)
            {
                return;
            }

            if (_param.ContainsKey(key) || _param.Count < MaxParameters)
            {
                _param[key] = param;
            }
        }

        /// <summary>
        /// Returns a parameter by name.
        /// </summary>
        /// <param name="name">The name of the parameter.</param>
        /// <returns>The value.</returns>
        public IParameter GetParameter(string name)
        {
            if (!string.IsNullOrWhiteSpace(name) && HasParameter(name))
            {
                return _param[name.ToLowerInvariant()];
            }

            return null;
        }

        /// <summary>
        /// Returns a parameter by name.
        /// </summary>
        /// <typeparam name="TParameter">The parameter.</typeparam>
        /// <returns>The value.</returns>
        public TParameter GetParameter<TParameter>()
            where TParameter : IParameterStatic, new()
        {
            var key = TParameter.Key;

            if (!string.IsNullOrWhiteSpace(key) && HasParameter(key))
            {
                var p = _param[key.ToLowerInvariant()];

                var parameter = new TParameter
                {
                    Value = p.Value,
                    Scope = p.Scope
                };

                return parameter;
            }

            return default;
        }

        /// <summary>
        /// Checks whether a parameter exists.
        /// </summary>
        /// <param name="name">The name of the parameter.</param>
        /// <returns>True if parameters are present, false otherwise.</returns>
        public bool HasParameter(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            return _param.ContainsKey(name.ToLowerInvariant());
        }
    }
}
