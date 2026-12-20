using System.Text;
using Broadcast.Contracts;
using Broadcast.Core;

namespace Broadcast.Transports;

public sealed class HttpRestTransport : TransportBase, IHttpRestTransport
{
    private readonly HttpRestTransportOptions _options;
    private readonly HttpMessageHandler _handler;
    private readonly bool _ownsHandler;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private HttpClient? _httpClient;

    public HttpRestTransport(
        HttpRestTransportOptions options,
        HttpMessageHandler? messageHandler = null,
        bool disposeHandler = false,
        TimeProvider? timeProvider = null)
        : base(options, timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options.BaseUri);
        if (!options.BaseUri.IsAbsoluteUri ||
            (options.BaseUri.Scheme != Uri.UriSchemeHttp && options.BaseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("BaseUri must be an absolute HTTP or HTTPS URI.", nameof(options));
        }

        _options = options;
        if (messageHandler is null)
        {
            _handler = new SocketsHttpHandler
            {
                ConnectTimeout = options.ConnectTimeout
            };
            _ownsHandler = true;
        }
        else
        {
            _handler = messageHandler;
            _ownsHandler = disposeHandler;
        }
    }

    public Uri BaseUri => _options.BaseUri;

    public override async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            SetState(ConnectionState.Connecting);

            _httpClient?.Dispose();
            var client = new HttpClient(_handler, disposeHandler: false)
            {
                BaseAddress = _options.BaseUri,
                Timeout = Timeout.InfiniteTimeSpan
            };

            if (_options.DefaultHeaders is not null)
            {
                foreach (var (key, value) in _options.DefaultHeaders)
                {
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        client.DefaultRequestHeaders.TryAddWithoutValidation(key, value);
                    }
                }
            }

            _httpClient = client;
            SetState(ConnectionState.Connected);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public override async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _httpClient?.Dispose();
            _httpClient = null;
            SetState(ConnectionState.Disconnected);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public Task<HttpRestResponse> GetAsync(
        string requestUri,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Get.Method, requestUri, content: null, mediaType: "application/json", headers, cancellationToken);

    public Task<HttpRestResponse> PatchAsync(
        string requestUri,
        string content,
        string mediaType = "application/json",
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return SendAsync(HttpMethod.Patch.Method, requestUri, content, mediaType, headers, cancellationToken);
    }

    public async Task<HttpRestResponse> SendAsync(
        string method,
        string requestUri,
        string? content = null,
        string mediaType = "application/json",
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestUri);

        var httpClient = Volatile.Read(ref _httpClient)
            ?? throw new InvalidOperationException("HttpRestTransport is not connected.");

        var httpMethod = new HttpMethod(method.Trim());
        var timeout = IsReadOnlyMethod(httpMethod) ? Options.ReadTimeout : Options.WriteTimeout;

        using var request = new HttpRequestMessage(httpMethod, requestUri);
        if (content is not null)
        {
            request.Content = new StringContent(content, Encoding.UTF8, mediaType);
        }

        if (headers is not null)
        {
            foreach (var (key, value) in headers)
            {
                if (!string.IsNullOrWhiteSpace(key) && !request.Headers.TryAddWithoutValidation(key, value))
                {
                    request.Content?.Headers.TryAddWithoutValidation(key, value);
                }
            }
        }

        using var timeoutCts = CreateTimeoutTokenSource(timeout, cancellationToken);

        try
        {
            using var response = await httpClient
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, timeoutCts.Token)
                .ConfigureAwait(false);

            var body = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            var contentType = response.Content.Headers.ContentType?.MediaType;
            var responseHeaders = ExtractHeaders(response);

            SetState(ConnectionState.Connected);
            return new HttpRestResponse((int)response.StatusCode, body, contentType, responseHeaders);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            SetState(ConnectionState.Faulted);
            throw new TimeoutException($"HTTP {httpMethod.Method} '{requestUri}' timed out after {timeout}.", ex);
        }
        catch (HttpRequestException)
        {
            SetState(ConnectionState.Faulted);
            throw;
        }
    }

    public override ValueTask SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Use HTTP methods (GetAsync/PatchAsync/SendAsync) on HttpRestTransport.");

    public override ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Use HTTP methods (GetAsync/PatchAsync/SendAsync) on HttpRestTransport.");

    protected override async ValueTask DisposeCoreAsync()
    {
        await _lifecycleLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            _httpClient?.Dispose();
            _httpClient = null;
            if (_ownsHandler)
            {
                _handler.Dispose();
            }
        }
        finally
        {
            _lifecycleLock.Release();
            _lifecycleLock.Dispose();
        }
    }

    private static bool IsReadOnlyMethod(HttpMethod method) =>
        method == HttpMethod.Get || method == HttpMethod.Head || method == HttpMethod.Options;

    private static Dictionary<string, string> ExtractHeaders(HttpResponseMessage response)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var header in response.Headers)
        {
            result[header.Key] = string.Join(", ", header.Value);
        }

        foreach (var header in response.Content.Headers)
        {
            result[header.Key] = string.Join(", ", header.Value);
        }

        return result;
    }
}
