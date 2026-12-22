namespace Broadcast.Protocols.EmberPlus;

public static class GlowConstants
{
    public const int TagParameter = 1;
    public const int TagCommand = 2;
    public const int TagNode = 3;
    public const int TagElementCollection = 4;
    public const int TagQualifiedParameter = 9;
    public const int TagQualifiedNode = 10;
    public const int TagRootElementCollection = 11;

    public const int CommandGetDirectory = 32;
}

public sealed record GlowParameterInfo(
    int[] Path,
    string Identifier,
    string? Description,
    object? Value);

public sealed record GlowNodeInfo(
    int[] Path,
    string Identifier,
    string? Description,
    bool? IsOnline);

public sealed record GlowTreePacket(
    IReadOnlyList<GlowNodeInfo> Nodes,
    IReadOnlyList<GlowParameterInfo> Parameters);
