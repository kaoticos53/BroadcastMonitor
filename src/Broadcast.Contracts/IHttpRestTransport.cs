using System.Net;

namespace Broadcast.Contracts;

public sealed record HttpRestResponse(
    int StatusCode,
    string Body,
    string? ContentType = null,
    IReadOnlyDictionary<string, string>? Headers = null)
{
    public bool IsSuccessStatusCode => StatusCode is >= 200 and <= 299;

    public void EnsureSuccessStatusCode()
    {
        if (!IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"HTTP request failed with status code {StatusCode}: {Body}",
                inner: null,
                statusCode: (HttpStatusCode)StatusCode);
        }
    }
}

public interface IHttpRestTransport : ITransport
{
    Uri BaseUri { get; }

    Task<HttpRestResponse> GetAsync(
        string requestUri,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default);

    Task<HttpRestResponse> PatchAsync(
        string requestUri,
        string content,
        string mediaType = "application/json",
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default);

    Task<HttpRestResponse> PostAsync(
        string requestUri,
        string content,
        string mediaType = "application/json",
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default) =>
        SendAsync("POST", requestUri, content, mediaType, headers, cancellationToken);

    Task<HttpRestResponse> SendAsync(
        string method,
        string requestUri,
        string? content = null,
        string mediaType = "application/json",
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default);
}
