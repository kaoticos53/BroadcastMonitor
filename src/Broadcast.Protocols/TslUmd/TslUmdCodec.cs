using System.Buffers.Binary;
using System.Text;
using Broadcast.Contracts;
using Broadcast.Core;

namespace Broadcast.Protocols.TslUmd;

public sealed class TslUmdCodec(TslUmdVersion decodeVersion = TslUmdVersion.V50) : IProtocolCodec<TslUmdMessage>
{
    private readonly List<byte> _receiveBuffer = [];

    public TslUmdVersion DecodeVersion { get; } = decodeVersion;

    public int BufferedByteCount => _receiveBuffer.Count;

    public void ResetBuffer() => _receiveBuffer.Clear();

    public IReadOnlyList<TslUmdMessage> Feed(ReadOnlySpan<byte> chunk)
    {
        if (chunk.IsEmpty)
        {
            return Array.Empty<TslUmdMessage>();
        }

        foreach (var b in chunk)
        {
            _receiveBuffer.Add(b);
        }

        var decoded = new List<TslUmdMessage>();
        var memory = new ReadOnlyMemory<byte>(_receiveBuffer.ToArray());

        while (!memory.IsEmpty)
        {
            try
            {
                if (!TryDecode(ref memory, out var message))
                {
                    break;
                }

                if (message is not null)
                {
                    decoded.Add(message);
                }
            }
            catch (InvalidDataException)
            {
                // Discard one byte and attempt to resynchronize on the next valid frame boundary.
                memory = memory[1..];
            }
        }

        _receiveBuffer.Clear();
        if (!memory.IsEmpty)
        {
            foreach (var b in memory.Span)
            {
                _receiveBuffer.Add(b);
            }
        }

        return decoded;
    }

    public ReadOnlyMemory<byte> Encode(TslUmdMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        return message.Version switch
        {
            TslUmdVersion.V31 => EncodeV31(message),
            TslUmdVersion.V50 => EncodeV50(message),
            _ => throw new NotSupportedException($"Unsupported TSL UMD version '{message.Version}'.")
        };
    }

    public bool TryDecode(ref ReadOnlyMemory<byte> buffer, out TslUmdMessage? message)
    {
        message = null;
        if (buffer.IsEmpty)
        {
            return false;
        }

        return DecodeVersion switch
        {
            TslUmdVersion.V31 => TryDecodeV31(ref buffer, out message),
            TslUmdVersion.V50 => TryDecodeV50(ref buffer, out message),
            _ => throw new NotSupportedException($"Unsupported TSL UMD version '{DecodeVersion}'.")
        };
    }

    private static ReadOnlyMemory<byte> EncodeV31(TslUmdMessage message)
    {
        var address = message.Update.Index;
        if (address is < 0 or > TslUmdConstants.MaxV31Address)
        {
            throw new ArgumentOutOfRangeException(
                nameof(message),
                address,
                $"TSL v3.1 address must be between 0 and {TslUmdConstants.MaxV31Address}.");
        }

        var brightness = Math.Clamp(message.Brightness, (byte)0, (byte)TslUmdConstants.MaxBrightness);
        var tallies = message.V31Tallies ?? new TslV31Tallies(
            Tally1: message.Update.RightTally != TallyState.Off,
            Tally2: message.Update.LeftTally != TallyState.Off,
            Tally3: message.Update.TextTally != TallyState.Off,
            Tally4: false);

        var control = (byte)(brightness << 4);
        if (tallies.Tally1) control |= 0x01;
        if (tallies.Tally2) control |= 0x02;
        if (tallies.Tally3) control |= 0x04;
        if (tallies.Tally4) control |= 0x08;

        var packet = new byte[TslUmdConstants.V31PacketLength];
        packet[0] = (byte)(TslUmdConstants.V31HeaderBase + address);
        packet[1] = control;

        var text = message.Update.Text ?? string.Empty;
        var pos = 2;
        foreach (var rune in text.EnumerateRunes())
        {
            if (pos >= TslUmdConstants.V31PacketLength)
            {
                break;
            }

            var value = rune.Value;
            packet[pos++] = value is >= TslUmdConstants.MinDisplayableAscii and <= TslUmdConstants.MaxDisplayableAscii
                ? (byte)value
                : TslUmdConstants.ReplacementAscii;
        }

        return packet;
    }

    private static bool TryDecodeV31(ref ReadOnlyMemory<byte> buffer, out TslUmdMessage? message)
    {
        message = null;
        var span = buffer.Span;

        if (span[0] < TslUmdConstants.V31HeaderBase || span[0] > TslUmdConstants.V31HeaderBase + TslUmdConstants.MaxV31Address)
        {
            throw new InvalidDataException($"Invalid TSL v3.1 header byte: 0x{span[0]:X2}.");
        }

        if (span.Length < TslUmdConstants.V31PacketLength)
        {
            return false;
        }

        var address = span[0] - TslUmdConstants.V31HeaderBase;
        var control = span[1];
        var brightness = (byte)((control >> 4) & 0x03);
        var tallies = new TslV31Tallies(
            Tally1: (control & 0x01) != 0,
            Tally2: (control & 0x02) != 0,
            Tally3: (control & 0x04) != 0,
            Tally4: (control & 0x08) != 0);

        var text = Encoding.Latin1.GetString(span.Slice(2, TslUmdConstants.V31TextLength)).TrimEnd('\0', ' ');

        var update = new UmdUpdate(
            Index: address,
            Text: text,
            LeftTally: tallies.Tally2 ? TallyState.Green : TallyState.Off,
            RightTally: tallies.Tally1 ? TallyState.Red : TallyState.Off,
            TextTally: tallies.Tally3 ? TallyState.Red : TallyState.Off,
            Screen: 0);

        message = new TslUmdMessage(
            Version: TslUmdVersion.V31,
            Update: update,
            Brightness: brightness,
            UseDleStx: false,
            V31Tallies: tallies);

        buffer = buffer[TslUmdConstants.V31PacketLength..];
        return true;
    }

    private static ReadOnlyMemory<byte> EncodeV50(TslUmdMessage message)
    {
        var screen = message.Update.Screen;
        var index = message.Update.Index;
        if (screen is < 0 or > TslUmdConstants.MaxV50Field)
        {
            throw new ArgumentOutOfRangeException(nameof(message), screen, $"TSL v5.0 screen must be between 0 and {TslUmdConstants.MaxV50Field}.");
        }

        if (index is < 0 or > TslUmdConstants.MaxV50Field)
        {
            throw new ArgumentOutOfRangeException(nameof(message), index, $"TSL v5.0 index must be between 0 and {TslUmdConstants.MaxV50Field}.");
        }

        if (message.Brightness > TslUmdConstants.MaxBrightness)
        {
            throw new ArgumentOutOfRangeException(nameof(message), message.Brightness, $"TSL v5.0 brightness must be between 0 and {TslUmdConstants.MaxBrightness}.");
        }

        var (textBytes, flags) = EncodeV50Text(message.Update.Text ?? string.Empty);

        var control = (ushort)(
            ToColorBits(message.Update.RightTally) |
            (ToColorBits(message.Update.TextTally) << 2) |
            (ToColorBits(message.Update.LeftTally) << 4) |
            (message.Brightness << 6));

        var packet = new byte[TslUmdConstants.V50HeaderLength + textBytes.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(0, 2), (ushort)(packet.Length - 2));
        packet[2] = TslUmdConstants.V50Version;
        packet[3] = flags;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), (ushort)screen);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6, 2), (ushort)index);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(8, 2), control);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(10, 2), (ushort)textBytes.Length);
        textBytes.CopyTo(packet, TslUmdConstants.V50HeaderLength);

        return message.UseDleStx ? WrapDleStx(packet) : packet;
    }

    private static (byte[] Bytes, byte Flags) EncodeV50Text(string text)
    {
        var isAscii = true;
        foreach (var ch in text)
        {
            if (ch > 0x7F)
            {
                isAscii = false;
                break;
            }
        }

        if (isAscii)
        {
            var len = Math.Min(text.Length, TslUmdConstants.V50MaxTextBytes);
            return (Encoding.Latin1.GetBytes(text[..len]), 0x00);
        }

        var sb = new StringBuilder();
        var totalBytes = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            var runeBytes = rune.Utf16SequenceLength * 2;
            if (totalBytes + runeBytes > TslUmdConstants.V50MaxTextBytes)
            {
                break;
            }

            sb.Append(rune.ToString());
            totalBytes += runeBytes;
        }

        return (Encoding.Unicode.GetBytes(sb.ToString()), TslUmdConstants.V50FlagUtf16Le);
    }

    private static byte[] WrapDleStx(byte[] packet)
    {
        var wrapped = new List<byte>(packet.Length + 4)
        {
            TslUmdConstants.Dle,
            TslUmdConstants.Stx
        };

        foreach (var b in packet)
        {
            wrapped.Add(b);
            if (b == TslUmdConstants.Dle)
            {
                wrapped.Add(TslUmdConstants.Dle);
            }
        }

        return [.. wrapped];
    }

    private static bool TryDecodeV50(ref ReadOnlyMemory<byte> buffer, out TslUmdMessage? message)
    {
        message = null;
        var span = buffer.Span;

        if (span.Length < 2)
        {
            return false;
        }

        if (span[0] == TslUmdConstants.Dle && span[1] == TslUmdConstants.Stx)
        {
            return TryDecodeV50Wrapped(ref buffer, out message);
        }

        return TryDecodeV50Payload(span, out message, out var consumed) && Advance(ref buffer, consumed);
    }

    private static bool TryDecodeV50Wrapped(ref ReadOnlyMemory<byte> buffer, out TslUmdMessage? message)
    {
        message = null;
        var span = buffer.Span;
        var unescaped = new List<byte>(Math.Min(span.Length, TslUmdConstants.V50MaxPacketLength));
        var expectedTotal = -1;
        var i = 2;

        while (i < span.Length)
        {
            var b = span[i];
            if (b == TslUmdConstants.Dle)
            {
                if (i + 1 >= span.Length)
                {
                    // Incomplete DLE escape sequence; wait for next chunk.
                    return false;
                }

                var next = span[i + 1];
                if (next == TslUmdConstants.Dle)
                {
                    unescaped.Add(TslUmdConstants.Dle);
                    i += 2;
                }
                else
                {
                    throw new InvalidDataException($"Unexpected unescaped DLE sequence 0xFE 0x{next:X2} in TSL v5.0 frame.");
                }
            }
            else
            {
                unescaped.Add(b);
                i += 1;
            }

            if (expectedTotal < 0 && unescaped.Count >= 2)
            {
                var pbc = BinaryPrimitives.ReadUInt16LittleEndian(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(unescaped));
                if (pbc < TslUmdConstants.V50HeaderLength - 2 || pbc > TslUmdConstants.V50MaxPacketLength - 2)
                {
                    throw new InvalidDataException($"Invalid TSL v5.0 PBC value: {pbc}.");
                }

                expectedTotal = pbc + 2;
            }

            if (expectedTotal > 0 && unescaped.Count >= expectedTotal)
            {
                var payloadSpan = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(unescaped)[..expectedTotal];
                if (!TryDecodeV50Payload(payloadSpan, out var inner, out _))
                {
                    return false;
                }

                message = inner! with { UseDleStx = true };
                buffer = buffer[i..];
                return true;
            }
        }

        return false;
    }

    private static bool TryDecodeV50Payload(ReadOnlySpan<byte> span, out TslUmdMessage? message, out int consumed)
    {
        message = null;
        consumed = 0;

        if (span.Length < 2)
        {
            return false;
        }

        var pbc = BinaryPrimitives.ReadUInt16LittleEndian(span[..2]);
        if (pbc < TslUmdConstants.V50HeaderLength - 2 || pbc > TslUmdConstants.V50MaxPacketLength - 2)
        {
            throw new InvalidDataException($"Invalid TSL v5.0 PBC value: {pbc}.");
        }

        var totalLength = pbc + 2;
        if (span.Length < totalLength)
        {
            return false;
        }

        var flags = span[3];
        var screen = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(4, 2));
        var index = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(6, 2));
        var control = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(8, 2));
        var textLength = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(10, 2));

        if (TslUmdConstants.V50HeaderLength + textLength > totalLength)
        {
            throw new InvalidDataException($"TSL v5.0 text length ({textLength}) exceeds packet length ({totalLength}).");
        }

        var textSpan = span.Slice(TslUmdConstants.V50HeaderLength, textLength);
        var text = (flags & TslUmdConstants.V50FlagUtf16Le) != 0
            ? Encoding.Unicode.GetString(textSpan)
            : Encoding.Latin1.GetString(textSpan);

        var right = FromColorBits(control & 0x03);
        var textTally = FromColorBits((control >> 2) & 0x03);
        var left = FromColorBits((control >> 4) & 0x03);
        var brightness = (byte)((control >> 6) & 0x03);

        message = new TslUmdMessage(
            Version: TslUmdVersion.V50,
            Update: new UmdUpdate(index, text, left, right, textTally, screen),
            Brightness: brightness,
            UseDleStx: false);

        consumed = totalLength;
        return true;
    }

    private static bool Advance(ref ReadOnlyMemory<byte> buffer, int consumed)
    {
        buffer = buffer[consumed..];
        return true;
    }

    private static byte ToColorBits(TallyState state) => state switch
    {
        TallyState.Off => 0,
        TallyState.Red => 1,
        TallyState.Green => 2,
        TallyState.Amber => 3,
        _ => 0
    };

    private static TallyState FromColorBits(int bits) => (bits & 0x03) switch
    {
        1 => TallyState.Red,
        2 => TallyState.Green,
        3 => TallyState.Amber,
        _ => TallyState.Off
    };
}
