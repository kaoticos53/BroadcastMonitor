namespace Broadcast.Protocols.Swp08;

public static class Swp08Constants
{
    public const int DefaultPort = 8910;

    public const byte Dle = 0x10;
    public const byte Stx = 0x02;
    public const byte Etx = 0x03;
    public const byte Ack = 0x06;
    public const byte Nak = 0x15;

    public const byte CommandCrosspointConnect = 0x02;
    public const byte CommandCrosspointTally = 0x03;
}

public abstract record Swp08Message;

public sealed record Swp08AckMessage() : Swp08Message;

public sealed record Swp08NakMessage() : Swp08Message;

public sealed record Swp08CrosspointConnectMessage(
    byte Matrix,
    byte Level,
    int Destination,
    int Source) : Swp08Message;

public sealed record Swp08CrosspointTallyMessage(
    byte Matrix,
    byte Level,
    int Destination,
    int Source) : Swp08Message;

public sealed record Swp08UnknownMessage(
    byte Command,
    byte[] Payload) : Swp08Message;
