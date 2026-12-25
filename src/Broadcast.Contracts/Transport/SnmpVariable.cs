namespace Broadcast.Contracts;

public sealed record SnmpVariable(
    string Oid,
    string TypeName,
    object? Value);
