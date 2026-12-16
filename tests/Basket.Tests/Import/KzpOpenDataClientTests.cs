
using System.Net;
using Basket.Infrastructure.ExternalClients;
using Microsoft.Extensions.Configuration;

namespace Basket.Tests.Import;

public sealed class KzpOpenDataClientTests
{
    [Fact]
    public async Task DownloadArchiveAsync_WhenServerReturns404_ThrowsHttpRequestException()
    {
        using var handler = new FakeHttpMessageHandler(
            (_, _) => Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.NotFound)));

        using var httpClient = new HttpClient(handler);

        var client = CreateClient(httpClient);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => client.DownloadArchiveAsync(
                new DateOnly(2026, 12, 16),
                CancellationToken.None));
    }

    [Fact]
    public async Task DownloadArchiveAsync_WhenRequestTimesOut_ThrowsTaskCanceledException()
    {
        using var handler = new FakeHttpMessageHandler(
            async (_, ct) =>
            {
                await Task.Delay(
                    Timeout.InfiniteTimeSpan,
                    ct);

                return new HttpResponseMessage(HttpStatusCode.OK);
            });

        using var httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMilliseconds(100)
        };

        var client = CreateClient(httpClient);

        await Assert.ThrowsAsync<TaskCanceledException>(
            () => client.DownloadArchiveAsync(
                new DateOnly(2026, 12, 16),
                CancellationToken.None));
    }

    private static KzpOpenDataClient CreateClient(
        HttpClient httpClient)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Kzp:BaseUrl"] = "https://example.test"
                })
            .Build();

        return new KzpOpenDataClient(
            httpClient,
            configuration);
    }

    private sealed class FakeHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken,
            Task<HttpResponseMessage>> sendAsync)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return sendAsync(request, cancellationToken);
        }
    }
}
