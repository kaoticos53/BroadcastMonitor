using Broadcast.Core;

namespace Broadcast.Protocols.TslUmd;

public static class TslUmdConstants
{
    public const int DefaultPort = 40001;

    // TSL v3.1
    public const int V31PacketLength = 18;
    public const int V31TextLength = 16;
    public const byte V31HeaderBase = 0x80;
    public const int MaxV31Address = 126; // 0x80..0xFE
    public const byte DefaultV31BrightnessControl = 0x30; // brightness = 3 in bits 4..5
    public const byte MinDisplayableAscii = 0x20;
    public const byte MaxDisplayableAscii = 0x7E;
    public const byte ReplacementAscii = (byte)'?';

    // TSL v5.0
    public const int V50HeaderLength = 12;
    public const int V50MaxPacketLength = 2048;
    public const int V50MaxTextBytes = V50MaxPacketLength - V50HeaderLength; // 2036
    public const byte V50Version = 0x00;
    public const byte V50FlagUtf16Le = 0x01;
    public const int MaxV50Field = 0xFFFF;
    public const int MaxBrightness = 3;
    public const byte Dle = 0xFE;
    public const byte Stx = 0x02;
}

public enum TslUmdVersion
{
    V31,
    V50
}

public sealed record TslV31Tallies(
    bool Tally1,
    bool Tally2,
    bool Tally3,
    bool Tally4)
{
    public static TslV31Tallies AllOff { get; } = new(false, false, false, false);
}

public sealed record TslUmdMessage(
    TslUmdVersion Version,
    UmdUpdate Update,
    byte Brightness = TslUmdConstants.MaxBrightness,
    bool UseDleStx = false,
    TslV31Tallies? V31Tallies = null);
