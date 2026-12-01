using System;
using System.Reflection;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Client.Universal.Comms;
using Xunit;

namespace Ghosts.Client.Universal.Tests;

public class UpdatePollingTests
{
    private static readonly Func<HttpClient, string, Task<string>> ReadUpdate =
        typeof(Updates).GetMethod("ReadUpdate", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Func<HttpClient, string, Task<string>>>();
    [Theory]
    [InlineData(HttpStatusCode.OK, "{update}")]
    [InlineData(HttpStatusCode.NotFound, "")]
    public async Task ReadUpdate_ReturnsContentOrNoUpdate(HttpStatusCode status, string expected)
    {
        using var client = new HttpClient(new ResponseHandler(status));
        Assert.Equal(expected, await ReadUpdate(client, "http://localhost/updates"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task ReadUpdate_OtherErrorsRemainFailures(HttpStatusCode status)
    {
        using var client = new HttpClient(new ResponseHandler(status));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            ReadUpdate(client, "http://localhost/updates"));
        Assert.Equal(status, error.StatusCode);
    }

    private sealed class ResponseHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("{update}") });
    }
}
