namespace Broadcast.Contracts;

public sealed record RawSnmpTrapMessage(
    string SourceIp,
    int SourcePort,
    string Community,
    string TrapOid,
    uint TimeTicks,
    IReadOnlyList<SnmpVariable> Variables,
    DateTimeOffset ReceivedAt);

public interface ISnmpTrapReceiver : IAsyncDisposable
{
    int BoundPort { get; }
    IAsyncEnumerable<RawSnmpTrapMessage> ReceiveAllAsync(CancellationToken cancellationToken = default);
}

public interface ISnmpTrapHandler
{
    Task<bool> TryHandleTrapAsync(RawSnmpTrapMessage trap, CancellationToken cancellationToken = default);
}
