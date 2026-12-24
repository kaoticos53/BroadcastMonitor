using System.Text;
using Broadcast.Contracts;

namespace Broadcast.Protocols.Prtp;

/// <summary>
/// Pure Kroma/AEQ PRTP protocol codec (UDP 8087, 268-byte G.711/K.711 packets + in-band control).
/// </summary>
public sealed class PrtpCodec : IProtocolCodec<PrtpAudioPacket>
{
    public const int DefaultPort = 8087;
    public const int AudioFrameSize = 0x10C; // 268 bytes
    public const int AudioPayloadOffset = 12;
    public const int AudioPayloadSize = 256;
    public const byte SyncByte = 0xAA;
    public const byte ProtocolVersion = 0x01;
    public const byte HeaderLength = 0x0C;
    public const byte FlagNoControl = 0x23;
    public const byte FlagControlPresent = 0x27;
    public const byte PayloadTypeG711 = 0x03;
    public const byte EscapeByte = 0xFE;
    public const byte EndOfFrameByte = 0xFF;
    public const byte CrcPolynomial = 0x8D;

    private readonly List<byte> _rxControlBuffer = [];
    private bool _rxEscaped;

    public static byte ComputeCrc8(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty)
        {
            return 0;
        }

        Span<byte> frame = payload.Length <= 255
            ? stackalloc byte[payload.Length + 1]
            : new byte[payload.Length + 1];
        payload.CopyTo(frame);
        frame[payload.Length] = 0;
        return ComputeCrc8Residue(frame);
    }

    public static byte ComputeCrc8Residue(ReadOnlySpan<byte> frameWithCrc)
    {
        if (frameWithCrc.IsEmpty)
        {
            return 0;
        }

        byte res = frameWithCrc[0];
        for (var i = 0; i < frameWithCrc.Length - 1; i++)
        {
            var nextByte = frameWithCrc[i + 1];
            for (var bit = 0; bit < 8;)
            {
                if ((res & 0x80) == 0)
                {
                    var nextBit = (byte)((nextByte >> (7 - bit)) & 0x01);
                    res = (byte)((res << 1) | nextBit);
                    bit++;
                }

                res ^= CrcPolynomial;
            }
        }

        return res;
    }

    public static byte[] BuildControlFrame(ReadOnlySpan<byte> payload)
    {
        var crc = ComputeCrc8(payload);
        var stuffed = new List<byte>(payload.Length + 4);

        for (var i = 0; i < payload.Length; i++)
        {
            AppendStuffed(stuffed, payload[i]);
        }

        AppendStuffed(stuffed, crc);
        stuffed.Add(EndOfFrameByte);
        return stuffed.ToArray();
    }

    public static byte[] BuildSingleByteFrame(PrtpMessageType type) =>
        BuildControlFrame([(byte)type]);

    public static byte[] BuildKeyEventFrame(int keyIndex, bool pressed)
    {
        var stateByte = (byte)((pressed ? 0x80 : 0x00) | (keyIndex & 0x7F));
        return BuildControlFrame([(byte)PrtpMessageType.Info, 0x00, stateByte]);
    }

    public static byte[] BuildAudioPacket(
        byte sequence,
        ReadOnlySpan<byte> audioPayload,
        ReadOnlySpan<byte> controlBytes = default)
    {
        var packet = new byte[AudioFrameSize];
        packet[0] = SyncByte;
        packet[1] = sequence;
        packet[2] = ProtocolVersion;
        packet[3] = HeaderLength;
        packet[4] = 0x00;
        packet[5] = controlBytes.Length > 0 ? FlagControlPresent : FlagNoControl;
        packet[6] = PayloadTypeG711;

        var ctrlLen = Math.Min(4, controlBytes.Length);
        packet[7] = (byte)ctrlLen;
        if (ctrlLen > 0)
        {
            controlBytes[..ctrlLen].CopyTo(packet.AsSpan(8, ctrlLen));
        }

        var audioLen = Math.Min(AudioPayloadSize, audioPayload.Length);
        if (audioLen > 0)
        {
            audioPayload[..audioLen].CopyTo(packet.AsSpan(AudioPayloadOffset, audioLen));
        }

        return packet;
    }

    public static bool IsAudioPacket(ReadOnlySpan<byte> datagram) =>
        datagram.Length == AudioFrameSize &&
        datagram[0] == SyncByte &&
        datagram[3] == HeaderLength &&
        datagram[6] == PayloadTypeG711;

    public bool TryDecode(ref ReadOnlyMemory<byte> buffer, out PrtpAudioPacket? message)
    {
        if (TryDecode(buffer.Span, out var decoded, out var consumed))
        {
            buffer = buffer[consumed..];
            message = decoded;
            return true;
        }

        message = null;
        return false;
    }

    public bool TryDecode(ReadOnlySpan<byte> buffer, out PrtpAudioPacket message, out int bytesConsumed)
    {
        if (buffer.Length < AudioFrameSize || !IsAudioPacket(buffer[..AudioFrameSize]))
        {
            message = default!;
            bytesConsumed = 0;
            return false;
        }

        var pkt = buffer[..AudioFrameSize];
        var seq = pkt[1];
        var hasCtrl = pkt[5] == FlagControlPresent;
        var ctrlLen = hasCtrl ? Math.Min(4, (int)pkt[7]) : 0;

        var ctrlBytes = ctrlLen > 0 ? pkt.Slice(8, ctrlLen).ToArray() : [];
        var audioBytes = pkt.Slice(AudioPayloadOffset, AudioPayloadSize).ToArray();

        message = new PrtpAudioPacket(seq, ctrlBytes, audioBytes);
        bytesConsumed = AudioFrameSize;
        return true;
    }

    public ReadOnlyMemory<byte> Encode(PrtpAudioPacket message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return BuildAudioPacket(message.Sequence, message.AudioPayload.Span, message.ControlBytes.Span);
    }

    public IReadOnlyList<PrtpControlFrame> FeedControlBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return [];
        }

        var frames = new List<PrtpControlFrame>();
        foreach (var b in bytes)
        {
            if (_rxEscaped)
            {
                _rxControlBuffer.Add(b);
                _rxEscaped = false;
                continue;
            }

            if (b == EscapeByte)
            {
                _rxEscaped = true;
                continue;
            }

            if (b == EndOfFrameByte)
            {
                if (_rxControlBuffer.Count >= 2)
                {
                    var span = _rxControlBuffer.ToArray().AsSpan();
                    if (ComputeCrc8Residue(span) == 0)
                    {
                        var payload = NormalizePayload(span[..^1]);
                        if (!payload.IsEmpty && Enum.IsDefined(typeof(PrtpMessageType), payload[0]))
                        {
                            frames.Add(new PrtpControlFrame(
                                (PrtpMessageType)payload[0],
                                payload.ToArray()));
                        }
                    }
                }

                _rxControlBuffer.Clear();
                continue;
            }

            _rxControlBuffer.Add(b);
            if (_rxControlBuffer.Count > 512)
            {
                _rxControlBuffer.Clear();
            }
        }

        return frames;
    }

    public static string DecodeAsciiLabel(ReadOnlySpan<byte> bytes)
    {
        var len = 0;
        while (len < bytes.Length && bytes[len] != 0)
        {
            len++;
        }

        return Encoding.ASCII.GetString(bytes[..len]).Trim();
    }

    private static ReadOnlySpan<byte> NormalizePayload(ReadOnlySpan<byte> raw)
    {
        if (raw.Length >= 2 &&
            !Enum.IsDefined(typeof(PrtpMessageType), raw[0]) &&
            Enum.IsDefined(typeof(PrtpMessageType), raw[1]))
        {
            return raw[1..];
        }

        return raw;
    }

    private static void AppendStuffed(List<byte> output, byte value)
    {
        if (value == EscapeByte || value == EndOfFrameByte)
        {
            output.Add(EscapeByte);
        }

        output.Add(value);
    }
}
