using System.Net.WebSockets;
using System.Text;
using Broadcast.Contracts;

namespace Broadcast.Transports;

public sealed class WebSocketClientFactory(TimeSpan? connectTimeout = null) : IWebSocketClientFactory
{
    private readonly TimeSpan _connectTimeout = connectTimeout ?? TimeSpan.FromSeconds(5);

    public async Task<IWebSocketConnection> ConnectAsync(
        Uri uri,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri || (uri.Scheme != Uri.UriSchemeWs && uri.Scheme != Uri.UriSchemeWss))
        {
            throw new ArgumentException("WebSocket URI must be an absolute ws:// or wss:// URI.", nameof(uri));
        }

        var client = new ClientWebSocket();
        if (headers is not null)
        {
            foreach (var (key, value) in headers)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    client.Options.SetRequestHeader(key, value);
                }
            }
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_connectTimeout);

        try
        {
            await client.ConnectAsync(uri, timeoutCts.Token).ConfigureAwait(false);
            return new ClientWebSocketConnection(uri, client);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            client.Dispose();
            throw new TimeoutException($"WebSocket connection to '{uri}' timed out after {_connectTimeout}.", ex);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private sealed class ClientWebSocketConnection(Uri uri, ClientWebSocket socket) : IWebSocketConnection
    {
        private readonly byte[] _receiveBuffer = new byte[4096];
        private int _disposed;

        public Uri Uri { get; } = uri;

        public async Task<string?> ReceiveTextAsync(CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

            using var messageStream = new MemoryStream();
            while (true)
            {
                var result = await socket.ReceiveAsync(_receiveBuffer, cancellationToken).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return null;
                }

                if (result.Count > 0)
                {
                    messageStream.Write(_receiveBuffer, 0, result.Count);
                }

                if (result.EndOfMessage)
                {
                    return result.MessageType == WebSocketMessageType.Text
                        ? Encoding.UTF8.GetString(messageStream.GetBuffer(), 0, (int)messageStream.Length)
                        : string.Empty;
                }
            }
        }

        public async Task CloseAsync(CancellationToken cancellationToken = default)
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                try
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", cancellationToken)
                        .ConfigureAwait(false);
                }
                catch
                {
                    // Ignore transport errors while closing.
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            await CloseAsync(CancellationToken.None).ConfigureAwait(false);
            socket.Dispose();
        }
    }
}
