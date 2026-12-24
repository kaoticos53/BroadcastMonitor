namespace Broadcast.Protocols.Snmp;

public enum MibObjectKind
{
    Node = 0,
    Scalar = 1,
    Table = 2,
    Row = 3,
    Column = 4,
    Notification = 5
}

public sealed record MibParsedNode(
    string Name,
    string Oid,
    string ModuleName,
    MibObjectKind Kind,
    SnmpDataType SuggestedDataType,
    SnmpQueryMode SuggestedQueryMode,
    string? Syntax = null,
    string? Unit = null,
    string? Description = null,
    IReadOnlyDictionary<string, string>? EnumMap = null);

public sealed record MibParseResult(
    IReadOnlyList<string> Modules,
    IReadOnlyList<MibParsedNode> Nodes,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string>? MissingModules = null);
