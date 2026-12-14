using Basket.Domain.Interfaces;
using Microsoft.Extensions.Configuration;

namespace Basket.Infrastructure.ExternalClients;

public sealed class KzpOpenDataClient : IKzpOpenDataClient
{
    private readonly HttpClient _httpClient;
    private readonly string _baseUrl;

    public KzpOpenDataClient(
        HttpClient httpClient,
        IConfiguration configuration)
    {
        _httpClient = httpClient;

        _baseUrl = configuration["Kzp:BaseUrl"]
            ?? throw new InvalidOperationException(
                "Kzp:BaseUrl is not configured.");
    }

    public async Task<byte[]> DownloadArchiveAsync(
        DateOnly day,
        CancellationToken ct)
    {
        var url = $"{_baseUrl.TrimEnd('/')}/{day:yyyy-MM-dd}.zip";

        using var response = await _httpClient.GetAsync(
            url,
            HttpCompletionOption.ResponseHeadersRead,
            ct);

        response.EnsureSuccessStatusCode();

        return await response.Content.ReadAsByteArrayAsync(ct);
    }
}