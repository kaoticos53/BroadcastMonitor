namespace Broadcast.Contracts;

public interface IWebSocketConnection : IAsyncDisposable
{
    Uri Uri { get; }

    Task<string?> ReceiveTextAsync(CancellationToken cancellationToken = default);

    Task CloseAsync(CancellationToken cancellationToken = default);
}

public interface IWebSocketClientFactory
{
    Task<IWebSocketConnection> ConnectAsync(
        Uri uri,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default);
}
