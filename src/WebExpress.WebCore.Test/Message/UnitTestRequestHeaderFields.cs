using WebExpress.WebCore.Test.Fixture;

namespace WebExpress.WebCore.Test.Message
{
    /// <summary>
    /// Unit tests for reading request headers that have no property of their own.
    /// </summary>
    public class UnitTestRequestHeaderFields
    {
        /// <summary>
        /// Tests that a header is found by its name whatever its case, and that a missing one is null.
        /// </summary>
        /// <param name="name">The name asked for.</param>
        /// <param name="expected">The expected value.</param>
        [Theory]
        [InlineData("Mcp-Method", "tools/call")]
        [InlineData("mcp-method", "tools/call")]
        [InlineData("Host", "localhost")]
        [InlineData("Mcp-Name", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void GetValue(string name, string expected)
        {
            var request = UnitTestFixture.CreateRequestMock("POST /app HTTP/1.1\r\nHost: localhost\r\nMcp-Method: tools/call\r\n\r\n");

            Assert.Equal(expected, request.Header.GetValue(name));
        }
    }
}
