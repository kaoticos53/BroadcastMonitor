namespace Broadcast.Protocols.Prtp;

public enum PrtpMessageType : byte
{
    Ack = 0x41,     // 'A'
    Command = 0x43, // 'C'
    Info = 0x49,    // 'I'
    Nack = 0x4E,    // 'N'
    Ping = 0x50,    // 'P'
    Sync = 0x53     // 'S'
}

public enum PrtpInfoSubtype : byte
{
    KeyBitmap = 0x40,
    LedGreenFixed = 0x50,
    LedRedFixed = 0x60,
    LedGreenBlink = 0x70,
    LedRedBlink = 0x80,
    LabelUpdate = 0x90,
    Identity = 0xD0
}

public sealed record PrtpControlFrame(
    PrtpMessageType MessageType,
    ReadOnlyMemory<byte> Payload);

public sealed record PrtpAudioPacket(
    byte Sequence,
    ReadOnlyMemory<byte> ControlBytes,
    ReadOnlyMemory<byte> AudioPayload);
