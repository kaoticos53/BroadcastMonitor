namespace Broadcast.Contracts;

public interface ISnmpTransport : ITransport
{
    Task<IReadOnlyList<SnmpVariable>> GetAsync(
        IReadOnlyList<string> oids,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SnmpVariable>> WalkAsync(
        string rootOid,
        CancellationToken cancellationToken = default);
}
