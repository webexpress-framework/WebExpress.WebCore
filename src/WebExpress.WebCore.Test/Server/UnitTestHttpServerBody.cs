using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using WebExpress.WebCore.Test.Fixture;
using WebExpress.WebCore.WebIdentity;

namespace WebExpress.WebCore.Test.Server
{
    /// <summary>
    /// Tests when the server takes a request body into memory. The body is held as a whole, so
    /// taking it for a request that is refused lets anybody occupy memory at will.
    /// </summary>
    [Collection("NonParallelTests")]
    public class UnitTestHttpServerBody
    {
        /// <summary>
        /// A request to an unknown address or to a page that refuses the caller is answered
        /// without touching the body it carries.
        /// </summary>
        /// <param name="path">The requested path.</param>
        /// <param name="status">The expected status.</param>
        /// <returns>A task that completes after the response has been verified.</returns>
        [Theory]
        [InlineData("/server/appa/does/not/exist", 404)]
        [InlineData("/server/appa/about", 401)]
        public async Task RefusedRequest_LeavesTheBodyUnread(string path, int status)
        {
            // arrange
            using var fixture = new AuthenticationFixture();
            Protect(fixture);

            // act
            var (response, body, _) = await PostAsync(fixture, path);

            // validation
            Assert.Equal(status, response.StatusCode);
            Assert.Equal(0, body.Position);
        }

        /// <summary>
        /// A request that passes the policies still reaches its endpoint with the whole body.
        /// </summary>
        /// <returns>A task that completes after the response has been verified.</returns>
        [Fact]
        public async Task AdmittedRequest_ReceivesTheBody()
        {
            // arrange
            using var fixture = new AuthenticationFixture();
            Protect(fixture);

            // act
            var (response, body, request) = await PostAsync(fixture, "/server/appa/about", signIn: true);

            // validation
            Assert.Equal(200, response.StatusCode);
            Assert.Equal(body.Length, body.Position);
            Assert.Equal("value", request.GetParameter("field")?.Value);
        }

        /// <summary>
        /// A body the transport rejects is answered with the status of the rejection.
        /// </summary>
        /// <returns>A task that completes after the response has been verified.</returns>
        [Fact]
        public async Task OversizedBody_IsAnsweredWith413()
        {
            // arrange
            using var fixture = new AuthenticationFixture();
            Protect(fixture);

            // act
            var (response, _, _) = await PostAsync(fixture, "/server/appa/about", signIn: true, body: new RejectingStream());

            // validation
            Assert.Equal(413, response.StatusCode);
        }

        /// <summary>
        /// The sign-in endpoint answers callers nobody knows yet, so it lowers the limit that is
        /// sized for uploads; every other address keeps the configured one, and a limit configured
        /// even lower is not raised.
        /// </summary>
        /// <param name="path">The requested path.</param>
        /// <param name="configured">The configured limit.</param>
        /// <param name="expected">The limit the body was read under.</param>
        /// <returns>A task that completes after the limit has been verified.</returns>
        [Theory]
        [InlineData("/api/auth/login", 30_000_000L, (long)AuthenticationEndpoint.MaximumBodySize)]
        [InlineData("/api/auth/login", null, (long)AuthenticationEndpoint.MaximumBodySize)]
        [InlineData("/api/auth/login", 100L, 100L)]
        [InlineData("/server/appa/about", 30_000_000L, 30_000_000L)]
        public async Task AuthenticationEndpoint_LimitsTheBody(string path, long? configured, long? expected)
        {
            // arrange
            using var fixture = new AuthenticationFixture();
            var limit = new BodySizeFeature { MaxRequestBodySize = configured };

            // act
            await PostAsync(fixture, path, limit: limit);

            // validation
            Assert.Equal(expected, limit.MaxRequestBodySize);
        }

        /// <summary>
        /// Requires a policy for the page the tests post to.
        /// </summary>
        /// <param name="fixture">The fixture whose page is protected.</param>
        private static void Protect(AuthenticationFixture fixture)
        {
            var page = (WebPage.PageContext)fixture.Hub.PageManager.GetPages<WWW.About>(fixture.Application).Single();
            page.Policies = [new TestIdentityPolicyA()];
        }

        /// <summary>
        /// Posts a form the way Kestrel hands it over: with a body nobody has read yet.
        /// </summary>
        /// <param name="fixture">The fixture that answers.</param>
        /// <param name="path">The requested path.</param>
        /// <param name="signIn">Whether the caller holds the policy of the protected page.</param>
        /// <param name="body">The body, or null for a small form.</param>
        /// <param name="limit">The body limit of the transport, or null for none.</param>
        /// <returns>The response, the body and the request.</returns>
        private static async Task<(HttpResponseFeature Response, Stream Body, WebMessage.IRequest Request)> PostAsync
        (
            AuthenticationFixture fixture, string path, bool signIn = false, Stream body = null, BodySizeFeature limit = null
        )
        {
            var features = UnitTestFixture.CreateHttpContextMock($"POST {path} HTTP/1.1\nCookie:\nContent-Type: application/x-www-form-urlencoded\n\n").Features;
            var response = new HttpResponseFeature();
            var request = features.Get<IHttpRequestFeature>();

            body ??= new MemoryStream("field=value"u8.ToArray());
            request.Body = body;
            request.Headers.ContentLength = body.Length;
            features.Set<IHttpResponseFeature>(response);
            features.Set<IHttpResponseBodyFeature>(new StreamResponseBodyFeature(new MemoryStream()));
            features.Set<IHttpMaxRequestBodySizeFeature>(limit);

            var context = new WebMessage.HttpContext(features, fixture.Server, readContent: false);
            fixture.Hub.SitemapManager.Refresh();

            if (signIn)
            {
                ((WebMessage.RequestBase)context.Request).ApplicationContext = fixture.Application;
                fixture.Manager.Login(new Identity(Guid.NewGuid(), "test-user",
                    policyNames: [typeof(TestIdentityPolicyA).FullName]), context.Request);
            }

            await new HttpServer(fixture.Server).ProcessRequestAsync(context);

            return (response, body, context.Request);
        }

        /// <summary>
        /// Stands in for the limit Kestrel offers per request.
        /// </summary>
        private sealed class BodySizeFeature : IHttpMaxRequestBodySizeFeature
        {
            /// <summary>
            /// Gets whether the limit can no longer be changed.
            /// </summary>
            public bool IsReadOnly => false;

            /// <summary>
            /// Gets or sets the limit in bytes.
            /// </summary>
            public long? MaxRequestBodySize { get; set; }
        }

        /// <summary>
        /// Fails on the first read like the body of a request over Kestrel's limit.
        /// </summary>
        private sealed class RejectingStream : MemoryStream
        {
            /// <summary>
            /// Initializes a new instance of the class with a body that announces a length.
            /// </summary>
            public RejectingStream()
                : base(new byte[1])
            {
            }

            /// <summary>
            /// Rejects the read.
            /// </summary>
            /// <param name="buffer">The unused buffer.</param>
            /// <param name="cancellationToken">The unused token.</param>
            /// <returns>Never returns.</returns>
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                throw new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge);
            }
        }
    }
}
