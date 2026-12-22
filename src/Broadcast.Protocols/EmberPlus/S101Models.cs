namespace Broadcast.Protocols.EmberPlus;

public static class S101Constants
{
    public const int DefaultPort = 9000;
    public const byte Bof = 0xFE;
    public const byte Eof = 0xFF;
    public const byte Ce = 0xFD;
    public const byte Xor = 0x20;
    public const byte EscapeThreshold = 0xF8;

    public const byte DefaultSlot = 0x00;
    public const byte MessageTypeEmber = 0x0E;
    public const byte Version = 0x01;
    public const byte DtdGlow = 0x01;

    public const byte FlagFirstPacket = 0x80;
    public const byte FlagLastPacket = 0x40;
    public const byte FlagSinglePacket = 0xC0;

    public const ushort CrcInitial = 0xFFFF;
    public const ushort CrcPolynomial = 0x8408;
    public const ushort CrcValidResidue = 0xF0B8;
}

public enum S101Command : byte
{
    EmberPacket = 0x00,
    KeepAliveRequest = 0x01,
    KeepAliveResponse = 0x02
}

public sealed record S101Frame(
    byte Slot,
    byte MessageType,
    S101Command Command,
    byte Version,
    byte Flags,
    byte Dtd,
    ReadOnlyMemory<byte> AppBytes,
    ReadOnlyMemory<byte> Payload)
{
    public static S101Frame CreateEmberData(
        ReadOnlyMemory<byte> glowPayload,
        byte flags = S101Constants.FlagSinglePacket) =>
        new(
            Slot: S101Constants.DefaultSlot,
            MessageType: S101Constants.MessageTypeEmber,
            Command: S101Command.EmberPacket,
            Version: S101Constants.Version,
            Flags: flags,
            Dtd: S101Constants.DtdGlow,
            AppBytes: ReadOnlyMemory<byte>.Empty,
            Payload: glowPayload);

    public static S101Frame CreateKeepAliveRequest() =>
        new(
            Slot: S101Constants.DefaultSlot,
            MessageType: S101Constants.MessageTypeEmber,
            Command: S101Command.KeepAliveRequest,
            Version: S101Constants.Version,
            Flags: S101Constants.FlagSinglePacket,
            Dtd: S101Constants.DtdGlow,
            AppBytes: ReadOnlyMemory<byte>.Empty,
            Payload: ReadOnlyMemory<byte>.Empty);

    public static S101Frame CreateKeepAliveResponse() =>
        new(
            Slot: S101Constants.DefaultSlot,
            MessageType: S101Constants.MessageTypeEmber,
            Command: S101Command.KeepAliveResponse,
            Version: S101Constants.Version,
            Flags: S101Constants.FlagSinglePacket,
            Dtd: S101Constants.DtdGlow,
            AppBytes: ReadOnlyMemory<byte>.Empty,
            Payload: ReadOnlyMemory<byte>.Empty);
}
