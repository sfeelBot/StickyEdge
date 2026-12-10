using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace StickyEdge.Tests
{
    public class ReleaseUpdatesTests
    {
        [Theory]
        [InlineData(true, "0.9.0+abc", "0.9.0")]
        [InlineData(false, "0.9.0+abc", null)]
        [InlineData(true, "0.9.0-preview+abc", null)]
        [InlineData(true, null, null)]
        public void RunningVersion_RequiresAReleaseBuild(bool isRelease, string? informationalVersion, string? expected)
        {
            Assert.Equal(expected, ReleaseUpdates.RunningVersion(isRelease, informationalVersion)?.ToString());
        }

        [Fact]
        public async Task Check_UsesNumericVersionAndBuildsItsOwnLink()
        {
            using var client = new HttpClient(new StubHandler(request =>
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal("https://api.github.com/repos/sfeelBot/StickyEdge/releases/latest", request.RequestUri?.AbsoluteUri);
                Assert.Equal("StickyEdge/0.9.0", request.Headers.UserAgent.ToString());
                Assert.Null(request.Content);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"tag_name":"v0.10.0","html_url":"https://example.com/"}""")
                };
            }));

            var latest = await ReleaseUpdates.CheckAsync(client, new Version(0, 9, 0), CancellationToken.None);

            Assert.Equal(new Version(0, 10, 0), latest);
            Assert.Equal("https://github.com/sfeelBot/StickyEdge/releases/tag/v0.10.0", ReleaseUpdates.ReleaseUrl(latest!));
        }

        [Theory]
        [InlineData(403, """{"tag_name":"v0.10.0"}""")]
        [InlineData(429, """{"tag_name":"v0.10.0"}""")]
        [InlineData(200, """{"tag_name":"v0.9.0"}""")]
        [InlineData(200, """{"tag_name":"v0.8.0"}""")]
        [InlineData(200, """{"tag_name":"v0.10.0-preview"}""")]
        [InlineData(200, """{"tag_name":"v0.10.0/other"}""")]
        [InlineData(200, """{"tag_name":10}""")]
        [InlineData(200, """[]""")]
        [InlineData(200, "{ invalid")]
        public async Task Check_IgnoresUnusableResponses(int status, string content)
        {
            using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent(content)
            }));

            Assert.Null(await ReleaseUpdates.CheckAsync(client, new Version(0, 9, 0), CancellationToken.None));
        }

        [Fact]
        public async Task Check_IgnoresTransportFailure()
        {
            using var client = new HttpClient(new StubHandler(_ => throw new HttpRequestException("Offline")));

            Assert.Null(await ReleaseUpdates.CheckAsync(client, new Version(0, 9, 0), CancellationToken.None));
        }

        private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(respond(request));
        }
    }
}
