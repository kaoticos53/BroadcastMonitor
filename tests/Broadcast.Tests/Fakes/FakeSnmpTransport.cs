using System.Collections.Concurrent;
using Broadcast.Contracts;
using Broadcast.Core;

namespace Broadcast.Tests.Fakes;

public sealed class FakeSnmpTransport : ISnmpTransport
{
    private readonly ConcurrentDictionary<string, SnmpVariable> _values = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<IReadOnlyList<string>> _requestedBatches = new();
    private ConnectionState _state = ConnectionState.Disconnected;

    public ConnectionState State => _state;

    public event EventHandler<ConnectionState>? StateChanged;

    public IReadOnlyList<IReadOnlyList<string>> RequestedOidBatches => _requestedBatches.ToArray();

    public void SetValue(string oid, object? value, string typeName = "Gauge32")
    {
        _values[oid] = new SnmpVariable(oid, typeName, value);
    }

    public void RemoveValue(string oid)
    {
        _values.TryRemove(oid, out _);
    }

    public Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SetState(ConnectionState.Connecting);
        SetState(ConnectionState.Connected);
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        SetState(ConnectionState.Disconnected);
        return Task.CompletedTask;
    }

    public ValueTask SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(0);

    public Task<IReadOnlyList<SnmpVariable>> GetAsync(
        IReadOnlyList<string> oids,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _requestedBatches.Enqueue(oids.ToArray());

        var result = new List<SnmpVariable>(oids.Count);
        foreach (var oid in oids)
        {
            if (_values.TryGetValue(oid, out var variable))
            {
                result.Add(variable);
            }
        }

        return Task.FromResult<IReadOnlyList<SnmpVariable>>(result);
    }

    public Task<IReadOnlyList<SnmpVariable>> WalkAsync(
        string rootOid,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<SnmpVariable> result = _values.Values
            .Where(v => v.Oid.StartsWith(rootOid, StringComparison.Ordinal))
            .OrderBy(v => v.Oid, StringComparer.Ordinal)
            .ToArray();

        return Task.FromResult(result);
    }

    public ValueTask DisposeAsync()
    {
        SetState(ConnectionState.Disconnected);
        return ValueTask.CompletedTask;
    }

    private void SetState(ConnectionState newState)
    {
        if (_state == newState)
        {
            return;
        }

        _state = newState;
        StateChanged?.Invoke(this, newState);
    }
}
