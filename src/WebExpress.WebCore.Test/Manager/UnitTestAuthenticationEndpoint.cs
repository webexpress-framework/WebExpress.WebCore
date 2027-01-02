using System.Text.Json;
using WebExpress.WebCore.Test.Data;
using WebExpress.WebCore.Test.Fixture;
using WebExpress.WebCore.WebIdentity;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.WebSetting;

namespace WebExpress.WebCore.Test.Manager
{
    /// <summary>
    /// Exercises the public authentication boundary, including cookie transport and browser-origin checks.
    /// </summary>
    [Collection("NonParallelTests")]
    public class UnitTestAuthenticationEndpoint
    {
        /// <summary>
        /// Keeps the selected cookie lifetime through rotation while logout still removes both cookies.
        /// </summary>
        /// <param name="rememberMe">The submitted persistence choice, or null to exercise the default.</param>
        /// <returns>A task that completes after login, refresh, and logout have been verified.</returns>
        [Theory]
        [InlineData(null)]
        [InlineData(true)]
        [InlineData(false)]
        public async Task LoginPreservesPersistenceAcrossRefresh(bool? rememberMe)
        {
            // arrange
            using var fixture = new AuthenticationFixture();
            var endpoint = new AuthenticationEndpoint(fixture.Hub, fixture.Server);
            fixture.Hub.IdentityProviderManager.Register(new PasswordProvider(), fixture.Application);
            var body = new Dictionary<string, object> { ["username"] = "alice", ["password"] = "correct" };
            if (rememberMe.HasValue) { body["rememberMe"] = rememberMe.Value; }

            // act
            var login = await endpoint.HandleAsync(fixture.Request("X-WebExpress-Auth: 1\r\n", "POST",
                "/api/auth/login", JsonSerializer.Serialize(body)));
            var refresh = login.Header.Cookies[IdentityManager.RefreshCookieName];
            var renewed = await endpoint.HandleAsync(fixture.Request($"X-WebExpress-Auth: 1\r\nCookie: {refresh.Name}={refresh.Value}\r\n",
                "POST", IdentityManager.RefreshPath));
            var next = renewed.Header.Cookies[IdentityManager.RefreshCookieName];
            var logout = await endpoint.HandleAsync(fixture.Request($"X-WebExpress-Auth: 1\r\nCookie: {next.Name}={next.Value}\r\n",
                "DELETE", IdentityManager.RefreshPath));

            // validation
            Assert.Equal(200, login.Status);
            Assert.Equal(200, renewed.Status);
            foreach (var response in new[] { login, renewed })
            {
                Assert.All(response.Header.Cookies.Cast<System.Net.Cookie>(), cookie =>
                {
                    Assert.Equal(rememberMe ?? true, cookie.Expires != DateTime.MinValue);
                    // the renewal hint is the one cookie a script has to read; it carries no credential
                    Assert.True(cookie.Secure && cookie.HttpOnly == (cookie.Name != IdentityManager.RenewalHintCookieName));
                    var header = ResponseSender.SerializeSetCookie(cookie, Microsoft.AspNetCore.Http.SameSiteMode.Lax);
                    Assert.Equal(rememberMe ?? true, header.Contains("Expires="));
                });
            }
            Assert.Equal(refresh.Expires.ToString("r"), next.Expires.ToString("r"));
            Assert.NotEqual(refresh.Value, next.Value);
            Assert.Equal(204, logout.Status);
            Assert.All(logout.Header.Cookies.Cast<System.Net.Cookie>(), cookie =>
            {
                Assert.Equal("", cookie.Value);
                Assert.Equal(DateTime.UnixEpoch, cookie.Expires);
            });
        }

        /// <summary>
        /// Rejects malformed persistence choices before issuing credentials.
        /// </summary>
        /// <param name="choice">The JSON value whose type is not boolean.</param>
        /// <returns>A task that completes after input validation has been checked.</returns>
        [Theory]
        [InlineData("null")]
        [InlineData("0")]
        [InlineData("\"false\"")]
        public async Task LoginRejectsInvalidPersistence(string choice)
        {
            // arrange
            using var fixture = new AuthenticationFixture();
            var endpoint = new AuthenticationEndpoint(fixture.Hub, fixture.Server);
            fixture.Hub.IdentityProviderManager.Register(new PasswordProvider(), fixture.Application);

            // act
            var response = await endpoint.HandleAsync(fixture.Request("X-WebExpress-Auth: 1\r\n", "POST",
                "/api/auth/login", "{\"username\":\"alice\",\"password\":\"correct\",\"rememberMe\":" + choice + "}"));

            // validation
            Assert.Equal(400, response.Status);
            Assert.Empty(response.Header.Cookies.Cast<System.Net.Cookie>());
        }

        /// <summary>
        /// Preserves explicit HTTP and HTTPS ports so same-origin checks accept browser requests without accepting other origins.
        /// </summary>
        /// <param name="host">The authority sent in the Host header, including the public port.</param>
        /// <param name="origin">The browser origin used to validate the authentication request.</param>
        /// <param name="scheme">The HTTP transport scheme used by the host.</param>
        /// <param name="port">The local listener port.</param>
        /// <param name="expectedStatus">The expected success or forbidden status.</param>
        /// <returns>A task that completes after URL construction and authentication have been checked.</returns>
        [Theory]
        [InlineData("localhost:8080", "http://localhost:8080", "http", 8080, 200)]
        [InlineData("[::1]:8080", "http://[::1]:8080", "http", 8080, 200)]
        [InlineData("localhost:8443", "https://localhost:8443", "https", 8443, 200)]
        [InlineData("localhost:443", "https://localhost", "https", 443, 200)]
        [InlineData("localhost:8080", "http://localhost:8081", "http", 8080, 403)]
        [InlineData("localhost:8080", "http://other.example:8080", "http", 8080, 403)]
        public async Task LoginWithExplicitPortEnforcesTheBrowserOrigin(string host, string origin, string scheme, int port, int expectedStatus)
        {
            // arrange
            using var fixture = new AuthenticationFixture(requireHttps: scheme == "https");
            var endpoint = new AuthenticationEndpoint(fixture.Hub, fixture.Server);
            fixture.Hub.IdentityProviderManager.Register(new PasswordProvider(), fixture.Application);
            var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            context.TraceIdentifier = Guid.NewGuid().ToString("N");
            context.Request.Method = "POST";
            context.Request.Scheme = scheme;
            context.Request.Host = new Microsoft.AspNetCore.Http.HostString(host);
            context.Request.Path = "/api/auth/login";
            context.Request.Protocol = "HTTP/1.1";
            context.Request.ContentType = "application/json";
            context.Request.Headers.Origin = origin;
            context.Request.Headers["X-WebExpress-Auth"] = "1";
            context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>().RawTarget = "/api/auth/login";
            context.Connection.LocalIpAddress = System.Net.IPAddress.Loopback;
            context.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
            context.Connection.LocalPort = port;
            using var body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"username\":\"alice\",\"password\":\"correct\"}"));
            context.Request.Body = body;
            context.Request.ContentLength = body.Length;

            // act
            var request = new WebMessage.HttpContext(context.Features, fixture.Server).Request;
            var response = await endpoint.HandleAsync(request);

            // validation
            Assert.True(Uri.TryCreate(request.Uri.ToString(), UriKind.Absolute, out var uri));
            Assert.Equal(port, uri.Port);
            Assert.Equal(expectedStatus, response.Status);
            if (expectedStatus == 200)
            {
                using var result = JsonDocument.Parse((string)response.Content);
                Assert.True(result.RootElement.GetProperty("authenticated").GetBoolean());
            }
            else
            {
                Assert.Contains("invalid_origin", (string)response.Content);
                Assert.Empty(response.Header.Cookies.Cast<System.Net.Cookie>());
            }
        }

        /// <summary>
        /// Behind a reverse proxy every login arrives from the proxy's address. With the proxy
        /// trusted, the throttle limits each client it reports, so one client guessing passwords
        /// does not lock everyone else behind the same proxy out of signing in.
        /// </summary>
        /// <returns>A task that completes after the per-client limits have been verified.</returns>
        [Fact]
        public async Task LoginThrottleLimitsEachClientBehindATrustedProxy()
        {
            // arrange - the fixture's requests arrive from 127.0.0.1, which plays the proxy
            using var fixture = new AuthenticationFixture(requireHttps: false);
            var resolver = new ForwardedClientResolver(new SecuritySettings { TrustedProxies = ["127.0.0.1"] });
            var endpoint = new AuthenticationEndpoint(fixture.Hub, fixture.Server, resolver);
            fixture.Hub.IdentityProviderManager.Register(new PasswordProvider(), fixture.Application);

            Task<IResponse> LoginAsync(string client) => endpoint.HandleAsync(fixture.Request(
                $"X-WebExpress-Auth: 1\r\nX-Forwarded-For: {client}\r\n", "POST",
                "/api/auth/login", "{\"username\":\"alice\",\"password\":\"wrong\"}", https: false));

            // act - one client uses up its attempts
            for (var i = 0; i < 10; i++)
            {
                Assert.NotEqual(429, (await LoginAsync("203.0.113.7")).Status);
            }

            // validation
            Assert.Equal(429, (await LoginAsync("203.0.113.7")).Status);
            Assert.NotEqual(429, (await LoginAsync("198.51.100.4")).Status);
        }

        /// <summary>
        /// The login throttle holds for a deployment as a whole: attempts sent at once and spread
        /// over several instances sharing the token store pass it no more often than one instance
        /// alone would let them.
        /// </summary>
        /// <returns>A task that completes after the burst has been answered.</returns>
        [Fact]
        public async Task LoginThrottleHoldsAcrossInstances()
        {
            // arrange
            using var fixture = new AuthenticationFixture(requireHttps: false);
            var instances = new[]
            {
                new AuthenticationEndpoint(fixture.Hub, fixture.Server),
                new AuthenticationEndpoint(fixture.Hub, fixture.Server),
                new AuthenticationEndpoint(fixture.Hub, fixture.Server)
            };
            fixture.Hub.IdentityProviderManager.Register(new PasswordProvider(), fixture.Application);

            // act
            var answers = await Task.WhenAll(Enumerable.Range(0, 30).Select(i => Task.Run(() => instances[i % instances.Length].HandleAsync(
                fixture.Request("X-WebExpress-Auth: 1\r\n", "POST", "/api/auth/login", "{\"username\":\"alice\",\"password\":\"wrong\"}", https: false)))));

            // validation
            Assert.Equal(AuthenticationEndpoint.MaximumLogins, answers.Count(x => x.Status != 429));
            Assert.Equal(30 - AuthenticationEndpoint.MaximumLogins, answers.Count(x => x.Status == 429));
        }

        /// <summary>
        /// Keeps HTTPS mandatory when a deployment has not explicitly enabled development HTTP.
        /// </summary>
        /// <returns>A task that completes after the default transport rejection has been verified.</returns>
        [Fact]
        public async Task HttpIsRejectedWithoutDevelopmentOverride()
        {
            // arrange
            using var fixture = new AuthenticationFixture();
            fixture.Server.Configuration["WebExpress:Authentication:RequireHttps"] = null;
            var endpoint = new AuthenticationEndpoint(fixture.Hub, fixture.Server);

            // act
            var response = await endpoint.HandleAsync(fixture.Request("X-WebExpress-Auth: 1\r\n", "POST",
                "/api/auth/login", "{}", https: false));

            // validation
            Assert.Equal(400, response.Status);
            Assert.Contains("https_required", (string)response.Content);
            Assert.Empty(response.Header.Cookies.Cast<System.Net.Cookie>());
        }

        /// <summary>
        /// Allows development HTTP without weakening token validation, cookie isolation, rotation, or logout.
        /// </summary>
        /// <returns>A task that completes after the development authentication lifecycle has been verified.</returns>
        [Fact]
        public async Task DevelopmentHttpSupportsLoginRefreshAndLogout()
        {
            using var fixture = new AuthenticationFixture(requireHttps: false);
            var endpoint = new AuthenticationEndpoint(fixture.Hub, fixture.Server);
            fixture.Hub.IdentityProviderManager.Register(new PasswordProvider(), fixture.Application);
            var login = await endpoint.HandleAsync(fixture.Request("X-WebExpress-Auth: 1\r\n", "POST",
                "/api/auth/login", "{\"username\":\"alice\",\"password\":\"correct\"}", https: false));

            Assert.Equal(200, login.Status);
            var access = login.Header.Cookies[IdentityManager.DevelopmentAccessCookieName];
            var refresh = login.Header.Cookies[IdentityManager.DevelopmentRefreshCookieName];
            Assert.NotNull(access);
            Assert.NotNull(refresh);
            Assert.True(access.HttpOnly && refresh.HttpOnly);
            Assert.False(access.Secure || refresh.Secure);
            Assert.Equal("/", access.Path);
            Assert.Equal(IdentityManager.RefreshPath, refresh.Path);
            var authenticatedRequest = fixture.Request($"Cookie: {access.Name}={access.Value}\r\n", https: false);
            Assert.Equal("alice", fixture.Manager.GetCurrentIdentity(authenticatedRequest)?.Name);

            // the identity is resolved once per request, so the changed setting governs the next one
            fixture.Server.Configuration["WebExpress:Authentication:RequireHttps"] = "true";
            Assert.Null(fixture.Manager.GetCurrentIdentity(fixture.Request($"Cookie: {access.Name}={access.Value}\r\n", https: false)));
            fixture.Server.Configuration["WebExpress:Authentication:RequireHttps"] = "false";

            var renewed = await endpoint.HandleAsync(fixture.Request($"X-WebExpress-Auth: 1\r\nCookie: {refresh.Name}={refresh.Value}\r\n",
                "POST", IdentityManager.RefreshPath, https: false));
            Assert.Equal(200, renewed.Status);
            var nextAccess = renewed.Header.Cookies[access.Name];
            var nextRefresh = renewed.Header.Cookies[refresh.Name];
            Assert.NotEqual(refresh.Value, nextRefresh.Value);
            var logout = await endpoint.HandleAsync(fixture.Request($"X-WebExpress-Auth: 1\r\nCookie: {nextAccess.Name}={nextAccess.Value}\r\n",
                "POST", "/api/auth/logout", https: false));
            Assert.Equal(204, logout.Status);
            Assert.All(logout.Header.Cookies.Cast<System.Net.Cookie>(), cookie => Assert.True(cookie.Expires < DateTime.UtcNow));
            var revoked = await endpoint.HandleAsync(fixture.Request($"X-WebExpress-Auth: 1\r\nCookie: {nextRefresh.Name}={nextRefresh.Value}\r\n",
                "POST", IdentityManager.RefreshPath, https: false));
            Assert.Equal(401, revoked.Status);
        }

        /// <summary>
        /// The server answers the root login route before sitemap lookup and serializes protected cookies on the wire.
        /// </summary>
        /// <param name="hubAvailableAtConstruction">Whether the hub is already available when the server is constructed.</param>
        /// <returns>A task that completes after the asynchronous assertions have finished.</returns>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task RootLoginIsIntegratedIntoTheHttpPipeline(bool hubAvailableAtConstruction)
        {
            using var fixture = new AuthenticationFixture();
            fixture.Hub.IdentityProviderManager.Register(new PasswordProvider(), fixture.Application);
            const string body = "{\"username\":\"alice\",\"password\":\"correct\"}";
            var context = UnitTestFixture.CreateHttpContextMock($"POST /api/auth/login HTTP/1.1\r\nCookie:\r\nX-WebExpress-Auth: 1\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n\r\n{body}");
            typeof(WebMessage.RequestBase).GetProperty(nameof(WebMessage.RequestBase.Scheme))
                .SetValue(context.Request, global::WebExpress.WebCore.WebUri.UriScheme.Https);
            context.Request.Uri.Scheme = global::WebExpress.WebCore.WebUri.UriScheme.Https;
            var head = new Microsoft.AspNetCore.Http.Features.HttpResponseFeature();
            using var output = new MemoryStream();
            context.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpResponseFeature>(head);
            context.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>(
                new Microsoft.AspNetCore.Http.StreamResponseBodyFeature(output));
            HttpServer server;
            try
            {
                if (!hubAvailableAtConstruction) { UnitTestFixture.BindComponentHub(null); }
                server = new HttpServer(fixture.Server);
            }
            finally
            {
                UnitTestFixture.BindComponentHub(fixture.Hub);
            }
            await server.ProcessRequestAsync(context);
            Assert.Equal(200, head.StatusCode);
            Assert.Contains(IdentityManager.AccessCookieName, head.Headers.SetCookie.ToString());
            Assert.Contains("Path=/api/auth/refresh", head.Headers.SetCookie.ToString());
            Assert.Contains("SameSite=Lax", head.Headers.SetCookie.ToString());
            Assert.DoesNotContain("session=", head.Headers.SetCookie.ToString());
            Assert.True(JsonDocument.Parse(output.ToArray()).RootElement.GetProperty("authenticated").GetBoolean());
        }

        /// <summary>
        /// A failed sign-in leaves a trace an administrator can act on; a successful one does not
        /// look like an attack.
        /// </summary>
        /// <param name="password">The password sent.</param>
        /// <param name="warnings">The expected number of warnings.</param>
        /// <returns>A task that completes after the asynchronous assertions have finished.</returns>
        [Theory]
        [InlineData("correct", 0)]
        [InlineData("wrong", 1)]
        public async Task FailedLoginIsLogged(string password, int warnings)
        {
            using var fixture = new AuthenticationFixture();
            var log = new global::WebExpress.WebCore.WebLog.Log { LogMode = global::WebExpress.WebCore.WebLog.LogMode.Off };
            var server = UnitTestFixture.CreateHttpServerContextMock(configuration: fixture.Server.Configuration, log: log);
            fixture.Hub.IdentityProviderManager.Register(new PasswordProvider(), fixture.Application);

            await new AuthenticationEndpoint(fixture.Hub, server).HandleAsync(fixture.Request("X-WebExpress-Auth: 1\r\n", "POST",
                "/api/auth/login", $"{{\"username\":\"alice\",\"password\":\"{password}\"}}"));

            Assert.Equal(warnings, log.WarningCount);
        }

        /// <summary>
        /// Local login, renewal, and logout use the same protected cookies and expose no credentials in JSON.
        /// </summary>
        /// <returns>A task that completes after the asynchronous assertions have finished.</returns>
        [Fact]
        public async Task LocalLoginRefreshAndLogoutUseTokenCookies()
        {
            using var fixture = new AuthenticationFixture();
            var endpoint = new AuthenticationEndpoint(fixture.Hub, fixture.Server);
            fixture.Hub.IdentityProviderManager.Register(new PasswordProvider(), fixture.Application);
            var request = fixture.Request("X-WebExpress-Auth: 1\r\n", "POST", "/api/auth/login", "{\"username\":\"alice\",\"password\":\"correct\"}");
            var login = await endpoint.HandleAsync(request);
            Assert.Equal(200, login.Status);
            Assert.True(JsonDocument.Parse((string)login.Content).RootElement.GetProperty("authenticated").GetBoolean());
            Assert.Null(request.ExistingSession);
            Assert.Equal(3, login.Header.Cookies.Count);
            var refresh = login.Header.Cookies[IdentityManager.RefreshCookieName].Value;
            var access = login.Header.Cookies[IdentityManager.AccessCookieName].Value;
            var hint = login.Header.Cookies[IdentityManager.RenewalHintCookieName].Value;
            Assert.DoesNotContain(access, (string)login.Content);
            Assert.DoesNotContain(refresh, (string)login.Content);
            Assert.DoesNotContain(access, hint);
            Assert.DoesNotContain(refresh, hint);
            var renewed = await endpoint.HandleAsync(fixture.Request($"X-WebExpress-Auth: 1\r\nCookie: {IdentityManager.RefreshCookieName}={refresh}\r\n", "POST", IdentityManager.RefreshPath));
            Assert.Equal(200, renewed.Status);
            var rotated = renewed.Header.Cookies[IdentityManager.RefreshCookieName].Value;
            Assert.NotEqual(refresh, rotated);
            var logout = await endpoint.HandleAsync(fixture.Request($"X-WebExpress-Auth: 1\r\nCookie: {IdentityManager.RefreshCookieName}={rotated}\r\n", "DELETE", IdentityManager.RefreshPath));
            Assert.Equal(204, logout.Status);
            var revoked = await endpoint.HandleAsync(fixture.Request($"X-WebExpress-Auth: 1\r\nCookie: {IdentityManager.RefreshCookieName}={rotated}\r\n", "POST", IdentityManager.RefreshPath));
            Assert.Equal(401, revoked.Status);
        }

        /// <summary>
        /// The renewal hint names the application and the access deadline, lives as long as the
        /// grant and is the only cookie a page's script can read.
        /// </summary>
        /// <returns>A task that completes after the asynchronous assertions have finished.</returns>
        [Fact]
        public async Task LoginLeavesAReadableRenewalHintWithTheAccessDeadline()
        {
            // arrange
            using var fixture = new AuthenticationFixture();
            var endpoint = new AuthenticationEndpoint(fixture.Hub, fixture.Server);
            fixture.Hub.IdentityProviderManager.Register(new PasswordProvider(), fixture.Application);

            // act
            var login = await endpoint.HandleAsync(fixture.Request("X-WebExpress-Auth: 1\r\n", "POST", "/api/auth/login",
                "{\"username\":\"alice\",\"password\":\"correct\"}"));
            var hint = login.Header.Cookies[IdentityManager.RenewalHintCookieName];
            var refresh = login.Header.Cookies[IdentityManager.RefreshCookieName];
            var deadline = JsonDocument.Parse((string)login.Content).RootElement.GetProperty("expiresAt").GetDateTimeOffset();

            // validation
            Assert.False(hint.HttpOnly);
            Assert.True(hint.Secure);
            Assert.Equal("/", hint.Path);
            Assert.Equal(refresh.Expires, hint.Expires);
            Assert.Equal($"{fixture.Application.ApplicationId}:{deadline.ToUnixTimeSeconds()}", hint.Value);
        }

        /// <summary>
        /// A grant that can no longer be renewed takes its cookies with it, so a page's script does
        /// not ask again on every page.
        /// </summary>
        /// <returns>A task that completes after the asynchronous assertions have finished.</returns>
        [Fact]
        public async Task RefusedRenewalRemovesCredentialsAndHint()
        {
            // arrange
            using var fixture = new AuthenticationFixture();
            var endpoint = new AuthenticationEndpoint(fixture.Hub, fixture.Server);

            // act
            var refused = await endpoint.HandleAsync(fixture.Request($"X-WebExpress-Auth: 1\r\nCookie: {IdentityManager.RefreshCookieName}=forged\r\n",
                "POST", IdentityManager.RefreshPath));

            // validation
            Assert.Equal(401, refused.Status);
            Assert.Equal(3, refused.Header.Cookies.Count);
            Assert.All(refused.Header.Cookies.Cast<System.Net.Cookie>(), cookie =>
            {
                Assert.Equal("", cookie.Value);
                Assert.Equal(DateTime.UnixEpoch, cookie.Expires);
            });
        }

        /// <summary>
        /// Rejected credentials and browser requests cannot cause token issuance or leak password validation details.
        /// </summary>
        /// <param name="headers">The HTTP headers required for the boundary scenario.</param>
        /// <param name="method">The HTTP method used to exercise the endpoint contract.</param>
        /// <param name="body">The payload serialized or supplied for the authentication request.</param>
        /// <param name="status">The expected HTTP status for the rejected boundary input.</param>
        /// <returns>A task that completes after the asynchronous assertions have finished.</returns>
        [Theory]
        [InlineData("", "POST", "{\"username\":\"alice\",\"password\":\"correct\"}", 403)]
        [InlineData("X-WebExpress-Auth: 1\r\nOrigin: https://other.test\r\n", "POST", "{}", 403)]
        [InlineData("X-WebExpress-Auth: 1\r\n", "GET", null, 405)]
        [InlineData("X-WebExpress-Auth: 1\r\n", "POST", "not-json", 400)]
        [InlineData("X-WebExpress-Auth: 1\r\n", "POST", "{\"username\":\"alice\",\"password\":\"wrong\"}", 401)]
        [InlineData("X-WebExpress-Auth: 1\r\n", "POST", "{\"username\":\"missing\",\"password\":\"correct\"}", 401)]
        public async Task InvalidLoginDoesNotIssueCredentials(string headers, string method, string body, int status)
        {
            using var fixture = new AuthenticationFixture();
            var endpoint = new AuthenticationEndpoint(fixture.Hub, fixture.Server);
            fixture.Hub.IdentityProviderManager.Register(new PasswordProvider(), fixture.Application);
            var response = await endpoint.HandleAsync(fixture.Request(headers, method, "/api/auth/login", body));
            Assert.Equal(status, response.Status);
            Assert.Empty(response.Header.Cookies.Cast<System.Net.Cookie>());
            Assert.Equal("no-store", response.Header.CacheControl);
        }

        /// <summary>
        /// PAT issuance and revocation require a browser identity and preserve the requested permission subset.
        /// </summary>
        /// <returns>A task that completes after the asynchronous assertions have finished.</returns>
        [Fact]
        public async Task PersonalCredentialEndpointRequiresOwner()
        {
            using var fixture = new AuthenticationFixture();
            var endpoint = new AuthenticationEndpoint(fixture.Hub, fixture.Server);
            var owner = new Identity(Guid.NewGuid(), "alice", permissions: ["read"]);
            var pair = fixture.Manager.Login(owner, fixture.Request());
            var headers = $"X-WebExpress-Auth: 1\r\nCookie: {IdentityManager.AccessCookieName}={pair.AccessToken}\r\n";
            var response = await endpoint.HandleAsync(fixture.Request(headers, "POST", "/api/auth/pat", "{\"lifetimeSeconds\":3600,\"permissions\":[\"read\"]}"));
            Assert.Equal(201, response.Status);
            var token = JsonDocument.Parse((string)response.Content).RootElement.GetProperty("token").GetString();
            Assert.Equal(owner.Id, fixture.Manager.GetCurrentIdentity(fixture.Request($"Authorization: Bearer {token}\r\n")).Id);
            var forbidden = await endpoint.HandleAsync(fixture.Request(headers, "POST", "/api/auth/pat", "{\"lifetimeSeconds\":3600,\"permissions\":[\"write\"]}"));
            Assert.Equal(400, forbidden.Status);
            var revoked = await endpoint.HandleAsync(fixture.Request(headers, "DELETE", "/api/auth/pat", JsonSerializer.Serialize(new { token })));
            Assert.Equal(204, revoked.Status);
            Assert.Null(fixture.Manager.GetCurrentIdentity(fixture.Request($"Authorization: Bearer {token}\r\n")));
        }

        /// <summary>
        /// Exercises the production local password verifier with an isolated user directory.
        /// </summary>
        private sealed class PasswordProvider : LocalIdentityProvider
        {
            private readonly MockIdentity _user;
            /// <summary>
            /// Creates a salted password verifier for the local authentication boundary tests.
            /// </summary>
            internal PasswordProvider()
            {
                // hashed through the public helper, so every login test proves its format verifies
                var hash = IdentityManager.HashPassword("correct");
                _user = new MockIdentity(Guid.NewGuid(), "alice", "alice@example.test", hash);
            }
            /// <summary>
            /// Supplies a salted local password verifier to exercise the real provider validation path.
            /// </summary>
            /// <returns>The identities supplied by the local directory, or an empty collection for external providers.</returns>
            public override IEnumerable<IIdentity> GetIdentities() => [_user];
        }
    }
}
