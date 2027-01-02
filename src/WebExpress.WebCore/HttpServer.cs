using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Quic;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using WebExpress.WebCore.Internationalization;
using WebExpress.WebCore.WebApplication;
using WebExpress.WebCore.WebCertificate;
using WebExpress.WebCore.WebCluster;
using WebExpress.WebCore.WebElevation;
using WebExpress.WebCore.WebEndpoint;
using WebExpress.WebCore.WebHealth;
using WebExpress.WebCore.WebHtml;
using WebExpress.WebCore.WebIdentity;
using WebExpress.WebCore.WebLog;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.WebMetrics;
using WebExpress.WebCore.WebMetrics.Model;
using WebExpress.WebCore.WebPage;
using WebExpress.WebCore.WebParameter;
using WebExpress.WebCore.WebSession.Model;
using WebExpress.WebCore.WebSetting;
using WebExpress.WebCore.WebSitemap;
using WebExpress.WebCore.WebSocket;
using WebExpress.WebCore.WebStatusPage;
using WebExpress.WebCore.WebUri;

namespace WebExpress.WebCore
{
    /// <summary>
    /// The web server for processing http requests (see RFC 2616). The web server uses Kestrel internally.
    /// </summary>
    public class HttpServer : IHost, IHttpApplication<IHttpContext>
    {
        private readonly Lazy<AuthenticationEndpoint> _authenticationEndpoint;
        private Microsoft.Extensions.Hosting.IHost _webHost;
        private SecurityHeaders _securityHeaders;
        private volatile bool _isRunning;
        private volatile bool _isStopping;

        // set while the server still serves but already reports itself unready, so the load
        // balancer stops routing to it before the listener closes
        private volatile bool _isDraining;
        private readonly Lock _stopLock = new();
        private Task _stopTask;

        /// <summary>
        /// Gets whether startup completed and the host has not begun draining requests.
        /// </summary>
        public bool IsRunning => _isRunning;

        /// <summary>
        /// Gets the security headers of every response. They are resolved on first use because
        /// the settings are assigned after construction.
        /// </summary>
        public SecurityHeaders SecurityHeaders => _securityHeaders ??= new SecurityHeaders(Settings?.Security);

        private RequestOriginGuard _originGuard;

        /// <summary>
        /// Gets the cross-site request forgery check, resolved on first use for the same reason.
        /// </summary>
        public RequestOriginGuard OriginGuard => _originGuard ??= new RequestOriginGuard(Settings?.Security);

        private ForwardedClientResolver _clientResolver;

        /// <summary>
        /// Gets the resolution of the client address behind trusted proxies, resolved on first use for the same reason.
        /// </summary>
        public ForwardedClientResolver ClientResolver => _clientResolver ??= new ForwardedClientResolver(Settings?.Security);

        private readonly List<HttpEndpointInfo> _listeningEndpoints = [];

        /// <summary>
        /// Gets the endpoints the server listens on together with the protocols each one
        /// actually serves, which can differ from the configuration when HTTP/3 had to be dropped.
        /// </summary>
        public IReadOnlyList<HttpEndpointInfo> ListeningEndpoints => _listeningEndpoints;

        /// <summary>
        /// Gets whether the operating system provides QUIC, the transport HTTP/3 depends on.
        /// </summary>
        public static bool QuicSupported => QuicListener.IsSupported;

        /// <summary>
        /// Event is triggered after the web server is started.
        /// </summary>
        public event EventHandler Started;

        /// <summary>
        /// Provides the KestrelServer, which responds to the requests.
        /// </summary>
        private IServer Kestrel { get; set; }

        /// <summary>
        /// Gets the server thread termination.
        /// </summary>
        private CancellationTokenSource ServerTokenSource { get; } = new CancellationTokenSource();

        /// <summary>
        /// Gets or sets the settings of the server. Left unset, every value keeps its built-in default.
        /// </summary>
        public HttpServerSettings Settings { get; set; }

        /// <summary>
        /// Gets the context.
        /// </summary>
        public IHttpServerContext HttpServerContext { get; protected set; }

        /// <summary>
        /// Gets or sets the culture.
        /// </summary>
        public CultureInfo Culture { get; set; }

        /// <summary>
        /// Gets the execution time of the web server.
        /// </summary>
        public static DateTime ExecutionTime { get; } = DateTime.Now;

        private long _requestNumber;

        /// <summary>
        /// Gets the number of the request answered last; each request takes the next one, also
        /// while several are answered at once.
        /// </summary>
        public long RequestNumber => Interlocked.Read(ref _requestNumber);

        /// <summary>
        /// Gets the statistics history.
        /// </summary>
        public static List<HttpServerStatisticItem> Statistics { get; } = [];

        /// <summary>
        /// Synchronization object for statistics.
        /// </summary>
        private static readonly Lock _statLock = new();

        // Variables for CPU usage calculation
        private static readonly Process _currentProcess = Process.GetCurrentProcess();
        private static DateTime _lastCpuTime = DateTime.UtcNow;
        private static TimeSpan _lastProcessorTime = _currentProcess.TotalProcessorTime;
        private static readonly Lock _cpuStatLock = new();

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="context">The server context.</param>
        public HttpServer(IHttpServerContext context)
        {
            HttpServerContext = new HttpServerContext
            (
                context.Route,
                context.Endpoints,
                context.PackagePath,
                context.AssetPath,
                context.DataPath,
                context.SettingsPath,
                context.Configuration,
                context.Culture,
                context.Log,
                this,
                context.CertificateManager,
                context.ExternalUri,
                context.Lifetime
            );

            Culture = HttpServerContext.Culture;
            // webex creates the hub after this server because its managers require the server context
            _authenticationEndpoint = new Lazy<AuthenticationEndpoint>(() =>
                new AuthenticationEndpoint(WebEx.ComponentHub, HttpServerContext, ClientResolver));
        }

        /// <summary>
        /// Starts the HTTP(S) server. An endpoint that another process - typically a second
        /// instance - already holds is an operating condition rather than a defect, so it is
        /// logged and reported through the result instead of escaping as an exception.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> when the server listens on all endpoints; <see langword="false"/>
        /// when an endpoint is already in use and the server was not started.
        /// </returns>
        public bool Start()
        {
            try
            {
                StartCore();
                _isRunning = true;

                return true;
            }
            catch (Exception ex)
            {
                _webHost?.Dispose();
                _webHost = null;
                Kestrel = null;
                _listeningEndpoints.Clear();
                HttpServerContext.CertificateManager.Unload();

                // kestrel wraps the socket error of an occupied address into an io exception
                if (ex is IOException { InnerException: AddressInUseException })
                {
                    HttpServerContext.Log?.Error(message: I18N.Translate("webexpress.webcore:httpserver.listen.inuse"), args: ex.Message);

                    return false;
                }

                throw;
            }
        }

        /// <summary>
        /// Validates every HTTPS certificate before opening any listener and waits for startup failures.
        /// </summary>
        private void StartCore()
        {
            var settings = Settings ?? new HttpServerSettings { Endpoints = HttpServerContext.Endpoints?.ToList() ?? [] };
            settings.ValidateShutdown();
            settings.ValidateCluster();
            // a start can be retried, and the list must describe only this attempt's listeners
            _listeningEndpoints.Clear();
            HttpServerContext.CertificateManager.Load(settings);
            foreach (var endpoint in (settings.Endpoints ?? []).Where(x => x.GetBindingAddress().Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                HttpServerContext.CertificateManager.Resolve(endpoint);
            }

            if (HttpServerContext is not null && HttpServerContext.Log != null)
            {
                HttpServerContext.Log?.Info(message: I18N.Translate("webexpress.webcore:httpserver.run"));
            }

            if (!HttpListener.IsSupported)
            {
                HttpServerContext.Log?.Error(message: I18N.Translate("webexpress.webcore:httpserver.notsupported"));
            }

            var logger = new LogFactory();
            _webHost = new HostBuilder()
                .ConfigureWebHost(webHost => webHost
                    .UseKestrel()
                    .ConfigureServices(services =>
                    {
                        services.AddMemoryCache();
                        services.AddLogging(logging =>
                        {
                            logging.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Trace);
                            logging.AddProvider(logger);
                        });
                        services.AddHttpLogging(logging =>
                            logging.LoggingFields = Microsoft.AspNetCore.HttpLogging.HttpLoggingFields.All);
                    })
                    .Configure(_ => { }))
                .Build();

            // the kestrel settings block is optional; a missing block or property keeps the built-in defaults
            var kestrel = Settings?.Kestrel;

            var serverOptions = new OptionsWrapper<KestrelServerOptions>
            (
                _webHost.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value
            );
            serverOptions.Value.AllowSynchronousIO = kestrel?.AllowSynchronousIO ?? false;
            serverOptions.Value.AllowResponseHeaderCompression = kestrel?.AllowResponseHeaderCompression ?? true;
            serverOptions.Value.AddServerHeader = kestrel?.AddServerHeader ?? false;

            var limits = serverOptions.Value.Limits;

            if (kestrel?.MaxConcurrentConnections is not null)
            {
                limits.MaxConcurrentConnections = kestrel.MaxConcurrentConnections;
            }
            if (kestrel?.MaxRequestBodySize is not null)
            {
                limits.MaxRequestBodySize = kestrel.MaxRequestBodySize;
            }
            if (kestrel?.MaxRequestHeadersTotalSize is not null)
            {
                limits.MaxRequestHeadersTotalSize = kestrel.MaxRequestHeadersTotalSize.Value;
            }
            if (kestrel?.MaxConcurrentUpgradedConnections is not null)
            {
                limits.MaxConcurrentUpgradedConnections = kestrel.MaxConcurrentUpgradedConnections;
            }
            if (kestrel?.MaxRequestBufferSize is not null)
            {
                limits.MaxRequestBufferSize = kestrel.MaxRequestBufferSize;
            }
            if (kestrel?.MaxResponseBufferSize is not null)
            {
                limits.MaxResponseBufferSize = kestrel.MaxResponseBufferSize;
            }
            if (kestrel?.MaxRequestLineSize is not null)
            {
                limits.MaxRequestLineSize = kestrel.MaxRequestLineSize.Value;
            }
            if (kestrel?.KeepAliveTimeout is not null)
            {
                limits.KeepAliveTimeout = TimeSpan.FromSeconds(kestrel.KeepAliveTimeout.Value);
            }
            if (kestrel?.RequestHeadersTimeout is not null)
            {
                limits.RequestHeadersTimeout = TimeSpan.FromSeconds(kestrel.RequestHeadersTimeout.Value);
            }

            var protocols = kestrel?.ResolveProtocols();

            foreach (var endpoint in settings.Endpoints ?? [])
            {
                AddEndpoint(serverOptions, endpoint, protocols);
            }

            if (settings.Cluster?.GetListenPort() is not null)
            {
                AddEndpoint(serverOptions, new EndpointSettings { Uri = settings.Cluster.Listen }, protocols);
            }

            if (IdentityManager.UsesDevelopmentSigningKey(settings.Authentication)
                && (settings.Endpoints ?? []).FirstOrDefault(x => !x.IsLoopback()) is { } exposed)
            {
                HttpServerContext.Log?.Warning(message: I18N.Translate("webexpress.webcore:httpserver.signingkey.public"), args: exposed.Uri);
            }

            Kestrel = _webHost.Services.GetRequiredService<IServer>();
            Kestrel.StartAsync(this, ServerTokenSource.Token).GetAwaiter().GetResult();

            HttpServerContext.Log?.Info(message: I18N.Translate
            (
                "webexpress.webcore:httpserver.start"),
                args: [ExecutionTime.ToShortDateString(), ExecutionTime.ToLongTimeString()]
            );

            Started?.Invoke(this, new EventArgs());
        }

        /// <summary>
        /// Adds an endpoint.
        /// </summary>
        /// <param name="serverOptions">The server options.</param>
        /// <param name="endPoint">The endpoint.</param>
        /// <param name="protocols">The HTTP protocols to enable on the endpoint, or null to keep the Kestrel default.</param>
        private void AddEndpoint(OptionsWrapper<KestrelServerOptions> serverOptions, EndpointSettings endPoint, HttpProtocols? protocols)
        {
            try
            {
                var uri = endPoint.GetBindingAddress();
                var asterisk = uri.Host is "*" or "+";
                var certificate = uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                    ? HttpServerContext.CertificateManager.Resolve(endPoint) : null;

                var port = uri.Port;
                var addresses = asterisk
                    ? new[] { Socket.OSSupportsIPv6 ? IPAddress.IPv6Any : IPAddress.Any }
                    : IPAddress.TryParse(uri.Host.Trim('[', ']'), out var address)
                        ? [address] : Dns.GetHostAddresses(uri.Host);
                var addressList = addresses.Distinct()
                    .Where(x => x.AddressFamily == AddressFamily.InterNetwork || x.AddressFamily == AddressFamily.InterNetworkV6);

                HttpServerContext.Log?.Info(message: I18N.Translate("webexpress.webcore:httpserver.endpoint"), args: endPoint.Uri);

                foreach (var ipAddress in addressList)
                {
                    var ep = new IPEndPoint(ipAddress, port);

                    switch (uri.Scheme.ToLowerInvariant())
                    {
                        case "https":
                            {
                                AddEndpoint(serverOptions, ep, certificate, protocols);
                                break;
                            }
                        default:
                            {
                                AddEndpoint(serverOptions, ep, protocols);
                                break;
                            }
                    }
                }
            }
            catch (Exception ex)
            {
                HttpServerContext.Log?.Error(message: I18N.Translate("webexpress.webcore:httpserver.listen.exeption"), args: endPoint);
                HttpServerContext.Log?.Exception(ex);
                throw;
            }
        }

        /// <summary>
        /// Adds an endpoint.
        /// </summary>
        /// <param name="serverOptions">The server options.</param>
        /// <param name="endPoint">The endpoint.</param>
        /// <param name="protocols">The HTTP protocols to enable on the endpoint, or null to keep the Kestrel default.</param>
        private void AddEndpoint(OptionsWrapper<KestrelServerOptions> serverOptions, IPEndPoint endPoint, HttpProtocols? protocols)
        {
            var effective = ResolveProtocols(protocols, tls: false, QuicListener.IsSupported);
            _listeningEndpoints.Add(new HttpEndpointInfo(endPoint.ToString(), false, effective ?? HttpProtocols.Http1AndHttp2));

            serverOptions.Value.Listen(endPoint, configure =>
            {
                if (effective is not null)
                {
                    configure.Protocols = effective.Value;
                }
            });
            HttpServerContext.Log?.Info(message: I18N.Translate("webexpress.webcore:httpserver.listen"), args: endPoint.ToString());
        }

        /// <summary>
        /// Adds an endpoint with HTTPS configuration.
        /// </summary>
        /// <param name="serverOptions">The server options.</param>
        /// <param name="endPoint">The endpoint.</param>
        /// <param name="certificate">The validated material borrowed from the central certificate manager.</param>
        /// <param name="protocols">The HTTP protocols to enable on the endpoint, or null to keep the Kestrel default.</param>
        private void AddEndpoint(OptionsWrapper<KestrelServerOptions> serverOptions, IPEndPoint endPoint, CertificateMaterial certificate, HttpProtocols? protocols)
        {
            var quic = QuicListener.IsSupported;
            var effective = ResolveProtocols(protocols, tls: true, quic);
            _listeningEndpoints.Add(new HttpEndpointInfo(endPoint.ToString(), true, effective.Value));

            if (effective.Value.HasFlag(HttpProtocols.Http3))
            {
                HttpServerContext.Log?.Info(message: I18N.Translate("webexpress.webcore:httpserver.http3"), args: endPoint.ToString());
            }
            else if (!quic && (protocols?.HasFlag(HttpProtocols.Http3) ?? true))
            {
                HttpServerContext.Log?.Warning(message: I18N.Translate("webexpress.webcore:httpserver.http3.unsupported"), args: endPoint.ToString());
            }

            serverOptions.Value.Listen(endPoint, configure =>
            {
                configure.UseHttps(new HttpsConnectionAdapterOptions
                {
                    ServerCertificate = certificate.Certificate,
                    ServerCertificateChain = new System.Security.Cryptography.X509Certificates.X509Certificate2Collection
                    (
                        certificate.Chain.ToArray()
                    )
                });

                configure.Protocols = effective.Value;
            });

            HttpServerContext.Log?.Info(message: I18N.Translate("webexpress.webcore:httpserver.listen"), args: endPoint.ToString());
        }

        /// <summary>
        /// Determines the protocols an endpoint actually serves. A TLS endpoint without explicit
        /// configuration offers HTTP/3 next to HTTP/1.1 and HTTP/2; Kestrel then announces it
        /// through the Alt-Svc header, so browsers switch to QUIC on their own and fall back to
        /// TCP wherever UDP is blocked. HTTP/3 is dropped where it cannot work - without TLS,
        /// which QUIC requires, or without QUIC support in the operating system - because an
        /// endpoint restricted to it would otherwise answer nothing at all.
        /// </summary>
        /// <param name="configured">The configured protocols, or null when nothing was configured.</param>
        /// <param name="tls">Whether the endpoint uses TLS.</param>
        /// <param name="quicSupported">Whether the operating system provides QUIC.</param>
        /// <returns>The protocols to apply, or null to keep the Kestrel default.</returns>
        internal static HttpProtocols? ResolveProtocols(HttpProtocols? configured, bool tls, bool quicSupported)
        {
            if (tls && quicSupported)
            {
                return configured ?? HttpProtocols.Http1AndHttp2AndHttp3;
            }

            if (configured is not HttpProtocols value || !value.HasFlag(HttpProtocols.Http3))
            {
                return tls ? configured ?? HttpProtocols.Http1AndHttp2 : configured;
            }

            var remaining = value & ~HttpProtocols.Http3;

            return remaining == HttpProtocols.None ? HttpProtocols.Http1AndHttp2 : remaining;
        }

        /// <summary>
        /// Waits for the configured shutdown before releasing server resources.
        /// </summary>
        public void Stop()
        {
            StopAsync().GetAwaiter().GetResult();
        }

        /// <summary>
        /// Stops admission immediately and shares one drain and cleanup between all callers.
        /// </summary>
        /// <param name="cancellationToken">An optional earlier deadline for the shutdown.</param>
        /// <returns>The shared shutdown task.</returns>
        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            lock (_stopLock)
            {
                return _stopTask ??= StopCoreAsync(cancellationToken);
            }
        }

        /// <summary>
        /// Drains HTTP connections and registered background work within one shared time budget.
        /// </summary>
        /// <param name="cancellationToken">An optional earlier deadline supplied by the host.</param>
        /// <returns>A task that completes after draining and releasing transport resources.</returns>
        private async Task StopCoreAsync(CancellationToken cancellationToken)
        {
            var settings = Settings ?? new HttpServerSettings();

            if (settings.ShutdownDelaySeconds > 0)
            {
                _isDraining = true;

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(settings.ShutdownDelaySeconds), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // the host wants the server down sooner; the drain budget below still applies
                }
            }

            _isStopping = true;
            _isRunning = false;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (settings.Shutdown == ShutdownMode.Graceful)
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(settings.ShutdownTimeoutSeconds));
            }
            else
            {
                deadline.Cancel();
            }

            try
            {
                var background = HttpServerContext.Lifetime.StopAsync(deadline.Token);
                var requests = Kestrel?.StopAsync(deadline.Token) ?? Task.CompletedTask;
                await Task.WhenAll(requests, background).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                // cleanup also runs when a worker exceeds the cooperative drain budget
            }
            finally
            {
                if (deadline.IsCancellationRequested && settings.Shutdown == ShutdownMode.Graceful)
                {
                    HttpServerContext.Log?.Warning("Graceful shutdown deadline reached; unfinished work may be interrupted.");
                }

                ReleaseResource(() => ServerTokenSource.Cancel());
                ReleaseResource(() => _webHost?.Dispose());
                _webHost = null;
                Kestrel = null;
                ReleaseResource(HttpServerContext.CertificateManager.Dispose);
                ServerTokenSource.Dispose();
            }
        }

        /// <summary>
        /// Keeps one failing release from skipping other independent server resources.
        /// </summary>
        /// <param name="release">The release operation owned by this server.</param>
        private void ReleaseResource(Action release)
        {
            try
            {
                release();
            }
            catch (Exception ex)
            {
                HttpServerContext.Log?.Exception(ex);
            }
        }

        /// <summary>
        /// Handles an incoming request.
        /// </summary>
        /// <param name="context">The context of the web request.</param>
        /// <param name="searchResult">The previously resolved search result for the request.</param>
        /// <returns>The response to be sent back to the caller.</returns>
        private IResponse HandleClient(IHttpContext context, SearchResult searchResult)
        {
            var stopwatch = Stopwatch.StartNew();
            var request = context.Request;
            var response = default(IResponse);

            // taken once, so the done line names this request and not whichever started last
            var requestNumber = Interlocked.Increment(ref _requestNumber);

            HttpServerContext.Log?.Debug(message: I18N.Translate("webexpress.webcore:httpserver.connected"), args: context.RemoteEndPoint);
            HttpServerContext.Log?.Info(I18N.Translate
            (
                "webexpress.webcore:httpserver.request",
                context.RemoteEndPoint,
                requestNumber,
                $"{request?.Method} {request?.Uri} {request?.Protocol}"
            ));

            var resourceUri = new UriEndpoint(request.Uri, searchResult.Uri.PathSegments)
            {
                BasePath = searchResult.Uri.BasePath
            };
            request.Uri = resourceUri;

            // the request is made ambient for as long as it is being answered, so a layer that
            // is several calls away from the endpoint - a manager, a store - can still ask what
            // it is being asked on behalf of. It is closed with the response, so nothing reads
            // it afterwards
            using var current = WebEx.BeginRequest(request);
            using var ids = DeterministicId.BeginScope();

            try
            {
                // execute resource
                request.AddParameter(searchResult.Uri.Parameters.Select(x => new Parameter(x.Key, x.Value, ParameterScope.Url)));

                if (searchResult.EndpointContext is not null)
                {
                    response = WebEx.ComponentHub.EndpointManager.HandleRequest(request, searchResult.EndpointContext);

                    if (response is ResponseNotFound)
                    {
                        response = CreateStatusPage<ResponseNotFound>
                        (
                            string.Empty,
                            request,
                            searchResult
                        );
                    }
                }
                else
                {
                    // resource not found
                    response = CreateStatusPage<ResponseNotFound>
                    (
                        "Resource not found",
                        request,
                        searchResult
                    );
                }
            }
            catch (RedirectException ex)
            {
                if (ex.Permanent)
                {
                    response = new ResponseMovedPermanently(ex.Uri);
                }
                else
                {
                    response = new ResponseMovedTemporarily(ex.Uri);
                }
            }
            catch (ForbiddenException)
            {
                // the endpoint refused the caller itself; answered in place like a policy refusal
                response = CreateAccessDeniedResponse(request, searchResult, WebEx.ComponentHub?.IdentityManager?.GetCurrentIdentity(request));
            }
            catch (BadRequestException ex)
            {
                response = CreateBadRequestResponse(ex, request, searchResult);
            }
            catch (ElevationRequiredException ex)
            {
                // the endpoint is about to run a privileged action the caller has not confirmed
                response = CreateElevationRequiredResponse(request, searchResult, ex.Demand);
            }
            catch (Exception ex)
            {
                if (ex is TargetInvocationException tie && tie.InnerException is RedirectException rex)
                {
                    response = rex.Permanent
                        ? new ResponseMovedPermanently(rex.Uri)
                        : new ResponseMovedTemporarily(rex.Uri);
                }
                else if (ex is TargetInvocationException { InnerException: ForbiddenException })
                {
                    // a page's Process is invoked through reflection, which wraps what it throws
                    response = CreateAccessDeniedResponse(request, searchResult, WebEx.ComponentHub?.IdentityManager?.GetCurrentIdentity(request));
                }
                else if (ex is TargetInvocationException { InnerException: BadRequestException badRequest })
                {
                    response = CreateBadRequestResponse(badRequest, request, searchResult);
                }
                else if (ex is TargetInvocationException { InnerException: ElevationRequiredException elevation })
                {
                    response = CreateElevationRequiredResponse(request, searchResult, elevation.Demand);
                }
                else
                {
                    HttpServerContext.Log?.Exception(ex);

                    var message = Describe(ex);

                    response = CreateStatusPage<ResponseInternalServerError>
                    (
                        message,
                        request,
                        searchResult
                    );
                }
            }

            stopwatch.Stop();

            HttpServerContext.Log?.Info(I18N.Translate
            (
                "webexpress.webcore:httpserver.request.done",
                context?.RemoteEndPoint,
                requestNumber,
                stopwatch.ElapsedMilliseconds,
                response.Status
            ));

            return response;
        }

        /// <summary>
        /// Hands the client the id of its session whenever the cookie it sent does not name it.
        /// </summary>
        /// <remarks>
        /// That is the case on a first visit, for a stale or forged cookie the session manager
        /// refused to adopt, and after a sign-in or sign-out replaced the id. It is applied to
        /// every response - a redirect or a status page included - because a sign-in that ends
        /// in a redirect would otherwise leave the browser with an id that no longer resolves,
        /// and the user signed out again.
        ///
        /// The cookie carries the security attributes that match what the id is worth. It is
        /// http-only, because the id is the whole of what authenticates the client and script on
        /// the page - injected or not - must not be able to read it. It is secure whenever the
        /// request arrived over https (or the configuration forces it, for a server behind a
        /// tls-terminating proxy), so the id is never sent back in the clear. Its lifetime is
        /// bounded by the session timeout rather than set to never expire, so a copy of the
        /// cookie stops working once the session it names has lapsed. The path is named rather
        /// than left to the browser, which would default it to the directory of the request the
        /// cookie was handed out on: a visitor would then collect one session per directory they
        /// touch, the sign-in would bind the identity to whichever of them the login request
        /// happened to carry, and every page under a different directory would be served to a
        /// session that never signed in.
        /// </remarks>
        /// <param name="request">The request that was answered.</param>
        /// <param name="response">The response about to be sent.</param>
        private void IssueSessionCookie(IRequest request, IResponse response)
        {
            var session = request is RequestBase concrete ? concrete.ExistingSession : request?.Session;
            var cookies = response?.Header?.Cookies;

            if (session is null || cookies is null)
            {
                return;
            }

            // a handler that set the cookie itself knows better
            if (cookies.Any(x => x.Name.Equals("session", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            if (CreateSessionCookie(request, session) is { } cookie)
            {
                cookies.Add(cookie);
            }
        }

        /// <summary>
        /// Builds the session cookie for a request whose cookie does not name its session yet.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="session">The session the request belongs to.</param>
        /// <returns>The cookie to send, or null when the client already holds the id.</returns>
        private Cookie CreateSessionCookie(IRequest request, Session session)
        {
            var sent = request.Header?.Cookies?
                .FirstOrDefault(x => x.Name.Equals("session", StringComparison.OrdinalIgnoreCase));

            if (Guid.TryParse(sent?.Value, out var sentId) && sentId == session.Id)
            {
                return null;
            }

            // secure tracks the request scheme by default; a deployment behind a tls proxy that
            // sees plain http can force it on through configuration
            var secure = Settings?.Session?.Secure ?? request.Scheme == UriScheme.Https;

            var cookie = new Cookie("session", session.Id.ToString())
            {
                Path = "/",
                HttpOnly = true,
                Secure = secure
            };

            // a positive timeout bounds the cookie to the session's idle window; with expiry
            // disabled the cookie has no Expires at all and so dies when the browser closes,
            // which is still bounded, unlike a cookie that never expires
            var timeout = WebEx.ComponentHub?.SessionManager?.Timeout ?? TimeSpan.Zero;
            if (timeout > TimeSpan.Zero)
            {
                cookie.Expires = DateTime.Now + timeout;
            }

            return cookie;
        }

        /// <summary>
        /// Binds a websocket handshake to a session the browser keeps.
        /// </summary>
        /// <remarks>
        /// A socket belongs to the session of its handshake, and session-addressed messages - a
        /// notification for one user - reach exactly the sockets of that session. A page shown to
        /// a visitor without a session cookie creates no session, so the handshake is the first
        /// request that needs one; unless its id travels back with the 101 response, the browser
        /// stays without cookie, its next request opens a second session and nothing addressed to
        /// that session ever reaches the socket. The socket itself is created only after the
        /// response has gone out, which is why the session is resolved here, before the upgrade.
        /// </remarks>
        /// <param name="httpContext">The handshake.</param>
        internal void BindSocketSession(IHttpContext httpContext)
        {
            if (httpContext.Request is not RequestBase request || request.Session is not { } session)
            {
                return;
            }

            if (CreateSessionCookie(request, session) is { } cookie && httpContext.Features.Get<IHttpResponseFeature>() is { } response)
            {
                Microsoft.AspNetCore.Http.HeaderDictionaryExtensions.Append(response.Headers, "Set-Cookie",
                    ResponseSender.SerializeSetCookie(cookie, SecurityHeaders.CookieSameSite));
            }

            // in a cluster the next request may reach another instance, which must find the session
            CommitSession(request);
        }

        /// <summary>
        /// Writes the session of a request back to the cluster store once the request is answered.
        /// </summary>
        /// <remarks>
        /// Handlers change session properties in place, so the end of the request is the only
        /// moment the final state is known. A request that never touched its session has nothing
        /// to write, and on a single instance the session lives in memory and nothing is written at all.
        /// </remarks>
        /// <param name="request">The request that was answered.</param>
        private static void CommitSession(IRequest request)
        {
            if (request is RequestBase concrete && concrete.ExistingSession is { } session)
            {
                WebEx.ComponentHub?.SessionManager?.Commit(session);
            }
        }

        /// <summary>
        /// Updates the request statistics with ring buffer logic (max 24h).
        /// </summary>
        /// <param name="response">The response containing the status code.</param>
        /// <param name="duration">The duration of the request in milliseconds.</param>
        private static void UpdateStatistics(IResponse response, long duration)
        {
            var now = DateTime.Now;
            var minute = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
            var isError = response is not null && response.Status >= 400;

            // calculate memory usage in MB
            var memUsage = _currentProcess.WorkingSet64 / (1024.0 * 1024.0);

            // calculate cpu usage (read & update protected by _cpuStatLock)
            var currentCpuTime = _currentProcess.TotalProcessorTime;
            var currentWallTime = DateTime.UtcNow;
            var cpuUsage = 0.0;

            lock (_cpuStatLock)
            {
                var cpuUsedMs = (currentCpuTime - _lastProcessorTime).TotalMilliseconds;
                var totalMsPassed = (currentWallTime - _lastCpuTime).TotalMilliseconds;

                if (totalMsPassed > 0)
                {
                    cpuUsage = (cpuUsedMs / (totalMsPassed * Environment.ProcessorCount)) * 100.0;
                }

                // update pointers for next calculation
                _lastProcessorTime = currentCpuTime;
                _lastCpuTime = currentWallTime;
            }

            lock (_statLock)
            {
                // remove entries older than 24 hours (1440 minutes)
                while (Statistics.Count >= 1440)
                {
                    Statistics.RemoveAt(0);
                }

                var current = Statistics.LastOrDefault();

                if (current is not null && current.Timestamp == minute)
                {
                    current.Requests++;
                    if (isError)
                    {
                        current.Errors++;
                    }

                    // update min, max and total duration
                    if (duration < current.MinDuration)
                    {
                        current.MinDuration = duration;
                    }
                    if (duration > current.MaxDuration)
                    {
                        current.MaxDuration = duration;
                    }
                    current.TotalDuration += duration;

                    // calculate moving average for system metrics within this minute
                    current.CpuUsage += (cpuUsage - current.CpuUsage) / current.Requests;
                    current.MemoryUsage += (memUsage - current.MemoryUsage) / current.Requests;
                }
                else
                {
                    Statistics.Add(new HttpServerStatisticItem()
                    {
                        Timestamp = minute,
                        Requests = 1,
                        Errors = isError ? 1 : 0,
                        MinDuration = duration,
                        MaxDuration = duration,
                        TotalDuration = duration,
                        CpuUsage = cpuUsage,
                        MemoryUsage = memUsage
                    });
                }
            }
        }

        /// <summary>
        /// Gets the framework series of the metrics manager, resolved on use because the hub is
        /// created after this server.
        /// </summary>
        private static FrameworkMetrics Metrics => (WebEx.ComponentHub?.MetricsManager as MetricsManager)?.Framework;

        /// <summary>
        /// Determines whether a request is a scrape of the metrics endpoint. The endpoint is served
        /// only when enabled explicitly; otherwise the path is left to application routing.
        /// </summary>
        /// <param name="httpContext">The context of the request.</param>
        /// <returns>True when the request must be answered by the metrics endpoint.</returns>
        private bool IsMetricsRequest(IHttpContext httpContext)
        {
            return (Settings?.Metrics?.Enabled ?? false) && MetricsEndpoint.Matches(httpContext);
        }

        /// <summary>
        /// Records a handled request in the metrics, next to the statistics and with the same
        /// exclusions, so both views agree on what counts as traffic.
        /// </summary>
        /// <param name="httpContext">The context of the request.</param>
        /// <param name="response">The response sent.</param>
        /// <param name="duration">The processing time.</param>
        private static void RecordRequest(IHttpContext httpContext, IResponse response, TimeSpan duration)
        {
            // the parsed method rather than the raw one: a client choosing arbitrary methods
            // would otherwise create any number of series
            Metrics?.RecordRequest(httpContext?.Request?.Method.ToString(), response?.Status ?? 0, duration);
        }

        /// <summary>
        /// Builds the answer to a request that is refused access, in place - at the address that
        /// was asked for, without a redirect.
        /// </summary>
        /// <remarks>
        /// One answer for both ways a request is refused: the endpoint's own policies, checked
        /// before it runs, and a <see cref="ForbiddenException"/> an endpoint throws once it
        /// knows more than its policies could say (the resource its route names, say). A
        /// signed-in caller who lacks the right sees the forbidden page, a caller who is not
        /// signed in is asked to sign in; a REST endpoint, which has no page to show, answers
        /// the bare status.
        /// </remarks>
        /// <param name="request">The refused request.</param>
        /// <param name="searchResult">The resolved endpoint.</param>
        /// <param name="identity">The caller, or <see langword="null"/> when nobody is signed in.</param>
        /// <returns>The response to send.</returns>
        internal static IResponse CreateAccessDeniedResponse(IRequest request, SearchResult searchResult, IIdentity identity)
        {
            var pageContext = searchResult?.EndpointContext as IPageContext;
            var identityManager = WebEx.ComponentHub?.IdentityManager;

            if (identity is not null)
            {
                if (pageContext is null)
                {
                    return new ResponseForbidden(new StatusMessage("You do not have permission to access this resource."));
                }

                return identityManager?.CreateForbiddenResponse(request, pageContext, identity)
                    ?? CreateStatusPage<ResponseForbidden>
                    (
                        new StatusMessage("You do not have permission to access this resource.").Message,
                        request,
                        searchResult
                    );
            }

            if (pageContext is null)
            {
                return new ResponseUnauthorized(new StatusMessage("Authentication required. Provide a valid access token."));
            }

            // no provider can offer a login, so the page must be refused rather than served as if it were public
            return identityManager?.CreateAuthenticationPrompt(request, pageContext, identity)
                ?? CreateStatusPage<ResponseUnauthorized>
                (
                    new StatusMessage("Authentication required.").Message,
                    request,
                    searchResult
                );
        }

        /// <summary>
        /// Builds the answer to a request that lacks the confirmation of a privileged action, in
        /// place, so the caller can repeat the request unchanged once it is confirmed.
        /// </summary>
        /// <remarks>
        /// A caller who is not signed in is asked to sign in first. A page the browser navigates
        /// to cannot show a prompt before it exists, so a request without the header a prompting
        /// script sends gets the forbidden page with the reason; everything else - a REST call, a
        /// form a dialog submits, a page a script loads - gets the challenge to answer.
        /// </remarks>
        /// <param name="request">The request.</param>
        /// <param name="searchResult">The resolved endpoint.</param>
        /// <param name="demand">The missing confirmation.</param>
        /// <returns>The response to send.</returns>
        internal static IResponse CreateElevationRequiredResponse(IRequest request, SearchResult searchResult, ElevationDemand demand)
        {
            var identity = WebEx.ComponentHub?.IdentityManager?.GetCurrentIdentity(request);
            var elevationManager = WebEx.ComponentHub?.ElevationManager;

            if (identity is null || elevationManager is null)
            {
                return CreateAccessDeniedResponse(request, searchResult, identity);
            }

            if (searchResult?.EndpointContext is IPageContext pageContext && request?.Header?.ElevationRequest is null)
            {
                // a navigation has no script waiting for a challenge; the application's page asks,
                // and only an application without one falls back to the status page
                var prompt = WebEx.ComponentHub?.IdentityManager?.CreateElevationPrompt(request, pageContext, identity, demand);

                if (prompt is not null)
                {
                    prompt.Header.CustomHeader[ElevationManager.HeaderName] = "required";
                    prompt.Header.CacheControl = "no-store";

                    return prompt;
                }

                var page = CreateStatusPage<ResponseForbidden>
                (
                    I18N.Translate(request, "webexpress.webcore:elevation.page"),
                    request,
                    searchResult
                );
                page.Header.CustomHeader[ElevationManager.HeaderName] = "required";

                return page;
            }

            return elevationManager.CreateElevationResponse(request, demand);
        }

        /// <summary>
        /// Creates a status page.
        /// </summary>
        /// <param name="message">The error message.</param>
        /// <param name="request">The request.</param>
        /// <param name="searchResult">The plugin by searching the status page or null.</param>
        /// <returns>The response.</returns>
        private static IResponse CreateStatusPage<TResponse>(string message, IRequest request, SearchResult searchResult = null)
            where TResponse : Response, new()
        {
            var response = new TResponse() as Response;

            if (IsNonHtmlFileRequest(request))
            {
                return CreatePlainStatusResponse(response);
            }

            // the hub is missing when the failure being reported is its own absence, early in
            // startup; only the built-in page below can be produced then
            var statusPageManager = WebEx.ComponentHub?.StatusPageManager;
            var applicationManager = WebEx.ComponentHub?.ApplicationManager;

            // a request that failed before its context could be built has none, and the status
            // page still has to be produced - it is the only place the original failure is
            // reported. Without the guard the report itself fails and the caller receives an
            // empty answer naming nothing.
            var route = request?.Uri?.PathSegments is null
                ? null
                : new RouteEndpoint(request.Uri.PathSegments)?.ToString();
            var applicationContext = string.IsNullOrEmpty(route)
                ? null
                : applicationManager?.Applications
                    .Where(x => IsRouteBelow(route, x.Route.ToString()))
                    .MaxBy(x => x.Route.ToString().TrimEnd('/').Length);

            if (statusPageManager is not null && searchResult is not null)
            {
                return statusPageManager.CreateStatusResponse
                (
                    message,
                    response.Status,
                    searchResult?.EndpointContext?.ApplicationContext,
                    request
                );
            }

            if (statusPageManager is not null && applicationContext is not null)
            {
                return statusPageManager.CreateStatusResponse
                (
                    message,
                    response.Status,
                    applicationContext,
                    request
                );
            }

            // the message is text and is encoded with its line breaks kept
            message = StatusMessage.ToHtml(new StatusMessage(message ?? string.Empty), null)
                .Replace("<html><body>", $"<html><head><title>{response.Status}</title></head><body>");

            response.Content = message;
            response.Header.ContentLength = message.Length;
            response.Header.ContentType = "text/html; charset=utf-8";

            return response;
        }

        /// <summary>
        /// Determines whether a route lies at or below the route of an application. The routes
        /// are compared by whole segments: a plain prefix test takes "/application/x" for a
        /// route of the application at "/app".
        /// </summary>
        /// <param name="route">The route of the request.</param>
        /// <param name="applicationRoute">The route of the application.</param>
        /// <returns>True when the route belongs to the application.</returns>
        internal static bool IsRouteBelow(string route, string applicationRoute)
        {
            var root = applicationRoute?.TrimEnd('/') ?? string.Empty;

            if (root.Length == 0)
            {
                return true;
            }

            return route.StartsWith(root, StringComparison.Ordinal)
                && (route.Length == root.Length || route[root.Length] == '/');
        }

        /// <summary>
        /// Determines whether the request names a file whose type is not html. A browser
        /// loading a stylesheet, script or image does not surface the status of the answer,
        /// it only reads the body, so an html status page is taken as the file itself: a
        /// missing stylesheet presents as a valid one with no rules and a missing script as
        /// one that defines nothing.
        /// </summary>
        /// <param name="request">The request whose target is examined.</param>
        /// <returns>True when the requested file is of a known, non-html type.</returns>
        private static bool IsNonHtmlFileRequest(IRequest request)
        {
            var file = request?.Uri?.PathSegments?.LastOrDefault()?.ToString();
            var contentType = ContentTypeExtensions.ToContentType(System.IO.Path.GetExtension(file));

            return contentType != ContentType.Unknown
                && contentType != ContentType.Html
                && contentType != ContentType.Htm;
        }

        /// <summary>
        /// Answers a status for a non-html file with a plain text body, so a browser rejects
        /// it instead of accepting the status page as the file it asked for. The status
        /// itself is untouched; only the body a client would otherwise misread is replaced.
        /// </summary>
        /// <param name="response">The status response to complete.</param>
        /// <returns>The response carrying a plain text body.</returns>
        private static IResponse CreatePlainStatusResponse(Response response)
        {
            var content = $"{response.Status} - {response.Reason}";

            response.Content = content;
            response.Header.ContentLength = content.Length;
            response.Header.ContentType = "text/plain; charset=utf-8";

            return response;
        }

        /// <summary>
        /// Creates an appropriate IHttpContext instance (HttpContext or WebSocketContext) 
        /// based on feature detection.
        /// </summary>
        /// <param name="contextFeatures">The feature collection of the request.</param>
        /// <returns>An IHttpContext instance for the request.</returns>
        public IHttpContext CreateContext(IFeatureCollection contextFeatures)
        {
            try
            {
                if (IsWebSocketRequest(contextFeatures))
                {
                    return new HttpWebSocketContext(contextFeatures, HttpServerContext);
                }

                // the body is read once the request is processed, asynchronously
                return new HttpContext(contextFeatures, HttpServerContext, readContent: false);
            }
            catch (Exception ex)
            {
                // fall back to HttpExceptionContext on error
                return new HttpExceptionContext(ex, contextFeatures);
            }
        }

        /// <summary>
        /// Processes an http context asynchronously and answers a failure the pipeline itself
        /// could not handle.
        /// </summary>
        /// <remarks>
        /// Kestrel treats an exception escaping here as a transport failure: it logs the bare
        /// message without a stack trace and closes the connection with an empty body. Every
        /// request then looks identically broken and nothing says where. Catching it means the
        /// cause is written to the server log once and the caller receives a status page it can
        /// read - which is what makes a fault in the shell diagnosable at all.
        /// </remarks>
        /// <param name="httpContext">The http context that the operation processes.</param>
        /// <returns>Provides an asynchronous operation that handles the http context.</returns>
        public async Task ProcessRequestAsync(IHttpContext httpContext)
        {
            // shared with the pipeline, which stops it once it has recorded its response; a
            // failure while that response is being sent must not be counted a second time
            var stopwatch = Stopwatch.StartNew();

            // resolved once through the trusted proxies, so every limit downstream keys on the client
            if (httpContext?.Request is RequestBase resolved)
            {
                resolved.ClientAddress = ClientResolver.Resolve(resolved);
            }

            try
            {
                if (_isStopping)
                {
                    var response = HealthEndpoint.Matches(httpContext)
                        ? HealthEndpoint.CreateResponse(false, httpContext.Features.Get<IHttpRequestFeature>()?.Method == "HEAD")
                        : (IResponse)new ResponseServiceUnavailable();
                    await new ResponseSender(SecurityHeaders).SendAsync(httpContext, response);
                    return;
                }

                var clusterPort = Settings?.Cluster?.GetListenPort();

                if (clusterPort is not null && httpContext.Features.Get<IHttpConnectionFeature>()?.LocalPort == clusterPort)
                {
                    // the internal listener exposes the bus and nothing else, so opening its port to
                    // the other instances never opens the applications along with it
                    var response = ClusterBusEndpoint.Matches(httpContext) && WebEx.ComponentHub?.ClusterManager?.Transport is HttpClusterTransport internalTransport
                        ? ClusterBusEndpoint.Handle(httpContext, internalTransport)
                        : new ResponseNotFound();
                    await new ResponseSender(SecurityHeaders).SendAsync(httpContext, response);
                    return;
                }

                if (_isDraining && HealthEndpoint.Matches(httpContext) && !HealthEndpoint.IsLiveness(httpContext))
                {
                    // unready, yet alive: a failing liveness probe would get the instance killed
                    // before the requests still routed to it are answered
                    var unready = HealthEndpoint.CreateResponse(false, httpContext.Features.Get<IHttpRequestFeature>()?.Method == "HEAD");
                    await new ResponseSender(SecurityHeaders).SendAsync(httpContext, unready);
                    return;
                }

                if (HealthEndpoint.Matches(httpContext))
                {
                    if (httpContext is HttpExceptionContext healthException)
                    {
                        HttpServerContext.Log?.Exception(healthException.Exception);
                        var unavailable = HealthEndpoint.CreateResponse(false,
                            httpContext.Features.Get<IHttpRequestFeature>()?.Method == "HEAD");
                        await new ResponseSender(SecurityHeaders).SendAsync(httpContext, unavailable);
                        return;
                    }

                    var cancellationToken = httpContext.Features.Get<IHttpRequestLifetimeFeature>()?.RequestAborted
                        ?? CancellationToken.None;
                    var response = await HealthEndpoint.HandleAsync(httpContext.Request, WebEx.ComponentHub?.HealthManager,
                        HttpServerContext.Log, cancellationToken, HealthEndpoint.IsLiveness(httpContext));
                    await new ResponseSender(SecurityHeaders).SendAsync(httpContext, response);
                    return;
                }

                // with an internal listener the public endpoints leave the bus path to the applications
                if (clusterPort is null && ClusterBusEndpoint.Matches(httpContext) && WebEx.ComponentHub?.ClusterManager?.Transport is HttpClusterTransport clusterTransport)
                {
                    await new ResponseSender(SecurityHeaders).SendAsync(httpContext, ClusterBusEndpoint.Handle(httpContext, clusterTransport));
                    return;
                }

                if (IsMetricsRequest(httpContext))
                {
                    if (httpContext is HttpExceptionContext metricsException)
                    {
                        HttpServerContext.Log?.Exception(metricsException.Exception);
                        var unavailable = MetricsEndpoint.CreateUnavailable(
                            httpContext.Features.Get<IHttpRequestFeature>()?.Method == "HEAD");
                        await new ResponseSender(SecurityHeaders).SendAsync(httpContext, unavailable);
                        return;
                    }

                    var cancellationToken = httpContext.Features.Get<IHttpRequestLifetimeFeature>()?.RequestAborted
                        ?? CancellationToken.None;
                    var response = await MetricsEndpoint.HandleAsync(httpContext.Request, WebEx.ComponentHub?.MetricsManager,
                        Settings?.Metrics, HttpServerContext.Log, cancellationToken);
                    await new ResponseSender(SecurityHeaders).SendAsync(httpContext, response);
                    return;
                }

                // an open websocket is a connection, not a request being processed
                var inFlight = httpContext is HttpWebSocketContext ? null : Metrics?.RequestsInFlight;
                inFlight?.Increment();

                try
                {
                    await ProcessRequestCoreAsync(httpContext, stopwatch);
                }
                finally
                {
                    inFlight?.Decrement();
                }
            }
            catch (Exception ex)
            {
                HttpServerContext.Log?.Exception(ex);

                var isHealth = HealthEndpoint.Matches(httpContext);
                var isMetrics = !isHealth && IsMetricsRequest(httpContext);
                var head = httpContext?.Features.Get<IHttpRequestFeature>()?.Method == "HEAD";
                var response = isHealth
                    ? HealthEndpoint.CreateResponse(false, head)
                    : isMetrics
                    ? MetricsEndpoint.CreateUnavailable(head)
                    : CreateStatusPage<ResponseInternalServerError>
                    (
                        Describe(ex),
                        httpContext?.Request
                    );

                // probes stay out of the statistics, as on their regular path; any other request
                // that failed must show up, since failures are what the error rate is read for
                if (!isHealth && !isMetrics && stopwatch.IsRunning)
                {
                    stopwatch.Stop();
                    UpdateStatistics(response, stopwatch.ElapsedMilliseconds);
                    RecordRequest(httpContext, response, stopwatch.Elapsed);
                }

                await new ResponseSender(SecurityHeaders).SendAsync(httpContext, response);
            }
        }

        /// <summary>
        /// Describes an exception as the text a status page shows; the page encodes it.
        /// </summary>
        /// <remarks>
        /// The details are shown only when <see cref="SecuritySettings.DetailedErrors"/> asks for
        /// them: they name types, paths and configuration values, and the page goes to whoever
        /// sent the request. Every caller logs the exception, so nothing is lost by withholding it.
        ///
        /// The stack trace is read defensively: an exception that was constructed but never
        /// thrown carries none, and reading it unguarded fails inside the very code that
        /// exists to report the first failure.
        /// </remarks>
        /// <param name="ex">The exception to describe.</param>
        /// <returns>The text.</returns>
        private string Describe(Exception ex)
        {
            if (!(Settings?.Security?.DetailedErrors ?? false))
            {
                return "The server could not complete the request. The cause has been logged.";
            }

            return string.Join("\n",
                "Message", ex.Message, "",
                "Source", ex.Source, "",
                "StackTrace", ex.StackTrace, "",
                "InnerException", ex.InnerException?.ToString());
        }

        /// <summary>
        /// Answers a request an endpoint rejected as malformed. Unlike an internal failure, the
        /// cause is the caller's to fix, so the message is meant for them and always shown; the
        /// internals behind it follow only where <see cref="Describe"/> would show them.
        /// </summary>
        /// <param name="ex">The rejection raised by the endpoint.</param>
        /// <param name="request">The rejected request.</param>
        /// <param name="searchResult">The endpoint that raised the rejection.</param>
        /// <returns>The bad request response.</returns>
        private IResponse CreateBadRequestResponse(BadRequestException ex, IRequest request, SearchResult searchResult)
        {
            var message = Settings?.Security?.DetailedErrors ?? false
                ? Describe(ex)
                : ex.Message;

            return CreateStatusPage<ResponseBadRequest>(message, request, searchResult);
        }

        /// <summary>
        /// Processes an http context asynchronously.
        /// If the request is a websocket upgrade to a configured endpoint, handle
        /// websocket lifecycle instead of request/response.
        /// Handles missing sitemap endpoints directly here.
        /// </summary>
        /// <param name="httpContext">The http context that the operation processes.</param>
        /// <param name="stopwatch">
        /// Measures the request since it arrived; stopped once its response is recorded in the statistics.
        /// </param>
        /// <returns>Provides an asynchronous operation that handles the http context.</returns>
        private async Task ProcessRequestCoreAsync(IHttpContext httpContext, Stopwatch stopwatch)
        {
            var sender = new ResponseSender(SecurityHeaders);

            // cookies are applied here so they reach the client even when routing bypasses a
            // handler; statistics are recorded before sending, so client latency does not
            // count as server processing time
            async Task SendAsync(IHttpContext context, IResponse response)
            {
                IssueSessionCookie(context?.Request, response);
                CommitSession(context?.Request);
                WebEx.ComponentHub.IdentityManager.ApplyAuthenticationCookies(context?.Request, response);
                stopwatch.Stop();
                UpdateStatistics(response, stopwatch.ElapsedMilliseconds);
                RecordRequest(context, response, stopwatch.Elapsed);

                await sender.SendAsync(context, response);
            }

            if (httpContext is HttpExceptionContext exceptionContext)
            {
                HttpServerContext.Log?.Exception(exceptionContext.Exception);

                // only the fragment: the status page supplies the document around it
                var response500 = CreateStatusPage<ResponseInternalServerError>(Describe(exceptionContext.Exception), httpContext?.Request);

                await SendAsync(exceptionContext, response500);

                return;
            }

            if (httpContext is not HttpWebSocketContext && httpContext.Request.Method == RequestMethod.NONE)
            {
                await SendAsync(httpContext, CreateStatusPage<ResponseNotImplemented>
                (
                    "The request method is not supported.",
                    httpContext.Request
                ));

                return;
            }

            // checked before any handler runs, so no application can forget it
            if (!OriginGuard.IsAllowed(httpContext.Request, httpContext is HttpWebSocketContext))
            {
                await SendAsync(httpContext, new ResponseForbidden(new StatusMessage("Cross-site request rejected.")));

                return;
            }

            // the whole body is held in memory, so it is read only for a request that is going to
            // be handled: read up front, anybody could make the server hold an upload of the
            // maximum size by sending it to an address that refuses them or does not exist
            async Task<bool> TryReadBodyAsync()
            {
                if (httpContext.Request is not Request bodyRequest)
                {
                    return true;
                }

                try
                {
                    await bodyRequest.ReadContentAsync(httpContext.Features.Get<IHttpRequestLifetimeFeature>()?.RequestAborted
                        ?? CancellationToken.None);

                    return true;
                }
                catch (Microsoft.AspNetCore.Http.BadHttpRequestException ex)
                {
                    // kestrel rejects a body over MaxRequestBodySize or a malformed chunked one;
                    // the client is told why instead of seeing an internal error
                    var rejected = ex.StatusCode == Microsoft.AspNetCore.Http.StatusCodes.Status413PayloadTooLarge
                        ? CreateStatusPage<ResponsePayloadTooLarge>(ex.Message, httpContext.Request)
                        : CreateStatusPage<ResponseBadRequest>(ex.Message, httpContext.Request);

                    await SendAsync(httpContext, rejected);

                    return false;
                }
            }

            if (AuthenticationEndpoint.Matches(httpContext.Request))
            {
                // answered to callers who are not signed in yet, so the general limit - sized for
                // the uploads of those who are - would be open to everybody here
                if (httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodySize)
                {
                    bodySize.MaxRequestBodySize = Math.Min
                    (
                        bodySize.MaxRequestBodySize ?? long.MaxValue,
                        AuthenticationEndpoint.MaximumBodySize
                    );
                }

                if (!await TryReadBodyAsync())
                {
                    return;
                }
            }

            var authenticationResponse = await _authenticationEndpoint.Value.HandleAsync(httpContext.Request);
            if (authenticationResponse is not null)
            {
                await SendAsync(httpContext, authenticationResponse);
                return;
            }

            var rootResponse = RootEndpoint.Handle(httpContext.Request, HttpServerContext.Route,
                WebEx.ComponentHub.ApplicationManager.Applications, Settings?.Root);
            if (rootResponse is not null)
            {
                await SendAsync(httpContext, rootResponse);
                return;
            }

            var culture = httpContext?.Request?.Culture;
            var searchResult = WebEx.ComponentHub.SitemapManager.SearchResource(httpContext?.Uri, new SearchContext()
            {
                Culture = culture,
                HttpContext = httpContext,
                HttpServerContext = HttpServerContext
            });

            if (searchResult is null || searchResult.EndpointContext is null)
            {
                var notFoundResponse = CreateStatusPage<ResponseNotFound>
                (
                    "Resource not found",
                    httpContext.Request
                );

                await SendAsync(httpContext, notFoundResponse);

                return;
            }

            var applicationContext = searchResult.EndpointContext.ApplicationContext;

            // application context for cookie validation on both http requests and websocket upgrades
            if (httpContext.Request is RequestBase request)
            {
                request.ApplicationContext = applicationContext;
                request.EndpointContext = searchResult.EndpointContext;
            }

            // every endpoint is checked, a websocket upgrade included: an endpoint without a policy
            // requires a signed-in caller - it was served to anybody before, so an endpoint that
            // forgot its policy was public - unless the settings still allow that for a migration
            var publicByDefault = (Settings?.Security?.PublicByDefault ?? false) && !(searchResult.EndpointContext.Policies?.Any() ?? false);

            if (!publicByDefault)
            {
                var identity = WebEx.ComponentHub.IdentityManager.GetCurrentIdentity(httpContext.Request);

                if (!WebEx.ComponentHub.IdentityManager.CheckAccess(identity, searchResult.EndpointContext))
                {
                    await SendAsync(httpContext, CreateAccessDeniedResponse(httpContext.Request, searchResult, identity));

                    return;
                }
            }

            // ahead of the confirmation, which may be good for one request only and must not be
            // spent on a body that is rejected
            if (!await TryReadBodyAsync())
            {
                return;
            }

            // after the policies, so a caller who may not use the endpoint at all is refused as
            // before and never asked to confirm anything
            var elevation = WebEx.ComponentHub.ElevationManager?.CheckElevation(httpContext.Request, searchResult.EndpointContext);

            if (elevation is not null)
            {
                await SendAsync(httpContext, CreateElevationRequiredResponse(httpContext.Request, searchResult, elevation));

                return;
            }

            if (httpContext is HttpWebSocketContext)
            {
                if (searchResult.EndpointContext is not ISocketContext socketContext)
                {
                    await SendAsync(httpContext, new ResponseBadRequest(new StatusMessage("The resource does not accept websocket connections.")));

                    return;
                }

                await HandleWebSocketAsync(httpContext, socketContext);

                return;
            }

            await SendAsync(httpContext, HandleClient(httpContext, searchResult));
        }

        /// <summary>
        /// Handles the complete WebSocket request lifecycle for the given HTTP context.
        /// Validates the upgrade request, delegates the connection handling to the socket manager,
        /// and returns appropriate HTTP error responses when the handshake or connection setup fails.
        /// </summary>
        /// <param name="httpContext">
        /// The current HTTP context containing the incoming WebSocket upgrade request.
        /// </param>
        /// <param name="socketContext">
        /// Optional WebSocket endpoint context resolved from the sitemap. May be <c>null</c>
        /// if the endpoint does not define additional metadata.
        /// </param>
        public async Task HandleWebSocketAsync(IHttpContext httpContext, ISocketContext socketContext)
        {
            var responseSender = new ResponseSender(SecurityHeaders);
            var socketManager = WebEx.ComponentHub.SocketManager;

            // validate that the request is a websocket upgrade
            if (httpContext is not HttpWebSocketContext)
            {
                // websocket not requested by client; return 400 Bad Request
                await responseSender.SendAsync(httpContext, new ResponseBadRequest(new StatusMessage("WebSocket upgrade required")));

                return;
            }

            // once the connection is switched it no longer speaks http: a status written then
            // only fails, so a failure ends the request and with it the upgraded connection
            async Task FailAsync(IResponse response)
            {
                if (httpContext.Features.Get<IHttpResponseFeature>()?.HasStarted ?? false)
                {
                    return;
                }

                await responseSender.SendAsync(httpContext, response);
            }

            try
            {
                BindSocketSession(httpContext);
                await socketManager.HandleConnectionAsync(httpContext, socketContext);
            }
            catch (SocketHandshakeException)
            {
                // missing or invalid websocket handshake headers -> respond with 426
                var response = new ResponseUpgradeRequired(new StatusMessage("Invalid WebSocket handshake headers"));
                response.Header.Upgrade = "websocket";

                await FailAsync(response);
            }
            catch (SocketException ex)
            {
                HttpServerContext.Log?.Exception(ex);

                await FailAsync(new ResponseInternalServerError(new StatusMessage("A transport-level socket error occurred during WebSocket communication.")));
            }
            catch (Exception ex)
            {
                HttpServerContext.Log?.Exception(ex);

                await FailAsync(new ResponseInternalServerError(new StatusMessage("An unexpected server error occurred during WebSocket processing.")));
            }
        }

        /// <summary>
        /// Discard a specified http context.
        /// </summary>
        /// <param name="context">The http context to discard.</param>
        /// <param name="exception">The exception that is thrown if processing did not complete successfully; otherwise null.</param>
        public void DisposeContext(IHttpContext context, Exception exception)
        {
        }

        /// <summary>
        /// Checks whether the current request is a WebSocket connection.
        /// </summary>
        /// <remarks>
        /// Over HTTP/2 and HTTP/3 a browser opens a websocket with an extended CONNECT
        /// (RFC 8441, RFC 9220), which carries the protocol in a pseudo-header and no Upgrade
        /// header at all.
        /// </remarks>
        /// <param name="contextFeatures">The feature collection of the request.</param>
        /// <returns>True if it is a WebSocket connection; otherwise, false.</returns>
        private static bool IsWebSocketRequest(IFeatureCollection contextFeatures)
        {
            var requestFeature = contextFeatures.Get<IHttpRequestFeature>();
            if (requestFeature == null)
            {
                return false;
            }

            var extendedConnect = contextFeatures.Get<IHttpExtendedConnectFeature>();
            if (extendedConnect?.IsExtendedConnect == true)
            {
                return string.Equals(extendedConnect.Protocol, "websocket", StringComparison.OrdinalIgnoreCase);
            }

            var upgradeHeader = requestFeature.Headers.Upgrade;
            var scheme = requestFeature.Scheme;
            var isWebSocket =
                upgradeHeader.Contains("websocket", StringComparer.OrdinalIgnoreCase) ||
                string.Equals(scheme, "ws", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(scheme, "wss", StringComparison.OrdinalIgnoreCase);

            return isWebSocket;
        }
    }
}
