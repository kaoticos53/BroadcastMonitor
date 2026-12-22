using Broadcast.Contracts;

namespace Broadcast.Protocols.EmberPlus;

public sealed class S101Codec : IProtocolCodec<S101Frame>
{
    public ReadOnlyMemory<byte> Encode(S101Frame message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var body = BuildUnescapedBody(message);
        var crc = ComputeCrc16(body);
        var inverted = (ushort)~crc;

        var output = new List<byte>(body.Length + 8) { S101Constants.Bof };
        AppendEscaped(output, body);
        AppendEscaped(output, (byte)(inverted & 0xFF));
        AppendEscaped(output, (byte)((inverted >> 8) & 0xFF));
        output.Add(S101Constants.Eof);
        return output.ToArray();
    }

    public bool TryDecode(ref ReadOnlyMemory<byte> buffer, out S101Frame? message)
    {
        message = null;

        while (!buffer.IsEmpty)
        {
            var span = buffer.Span;
            var bofIdx = span.IndexOf(S101Constants.Bof);
            if (bofIdx < 0)
            {
                buffer = ReadOnlyMemory<byte>.Empty;
                return false;
            }

            if (bofIdx > 0)
            {
                buffer = buffer.Slice(bofIdx);
                span = buffer.Span;
            }

            var eofIdx = span.Slice(1).IndexOf(S101Constants.Eof);
            if (eofIdx < 0)
            {
                return false;
            }

            var frameEndExclusive = eofIdx + 2;
            var rawInner = span.Slice(1, eofIdx);
            buffer = buffer.Slice(frameEndExclusive);

            if (!TryUnescape(rawInner, out var unescaped) || unescaped.Length < 6)
            {
                continue;
            }

            if (ComputeCrc16(unescaped) != S101Constants.CrcValidResidue)
            {
                continue;
            }

            var body = unescaped.AsSpan(0, unescaped.Length - 2);
            var parsed = ParseFrame(body);
            if (parsed is not null)
            {
                message = parsed;
                return true;
            }
        }

        return false;
    }

    private static byte[] BuildUnescapedBody(S101Frame message)
    {
        if (message.Command is S101Command.KeepAliveRequest or S101Command.KeepAliveResponse)
        {
            return [message.Slot, message.MessageType, (byte)message.Command, message.Version];
        }

        var appLen = message.AppBytes.Length;
        var body = new byte[7 + appLen + message.Payload.Length];
        body[0] = message.Slot;
        body[1] = message.MessageType;
        body[2] = (byte)message.Command;
        body[3] = message.Version;
        body[4] = message.Flags;
        body[5] = message.Dtd;
        body[6] = (byte)appLen;
        if (appLen > 0)
        {
            message.AppBytes.Span.CopyTo(body.AsSpan(7, appLen));
        }

        if (!message.Payload.IsEmpty)
        {
            message.Payload.Span.CopyTo(body.AsSpan(7 + appLen));
        }

        return body;
    }

    private static S101Frame? ParseFrame(ReadOnlySpan<byte> body)
    {
        if (body.Length < 4)
        {
            return null;
        }

        var slot = body[0];
        var messageType = body[1];
        var commandByte = body[2];
        var version = body[3];

        if (messageType != S101Constants.MessageTypeEmber)
        {
            return null;
        }

        var command = commandByte switch
        {
            0x00 => S101Command.EmberPacket,
            0x01 => S101Command.KeepAliveRequest,
            0x02 => S101Command.KeepAliveResponse,
            _ => (S101Command)commandByte
        };

        if (command is S101Command.KeepAliveRequest or S101Command.KeepAliveResponse)
        {
            return new S101Frame(
                slot,
                messageType,
                command,
                version,
                S101Constants.FlagSinglePacket,
                S101Constants.DtdGlow,
                ReadOnlyMemory<byte>.Empty,
                ReadOnlyMemory<byte>.Empty);
        }

        if (body.Length < 7)
        {
            return null;
        }

        var flags = body[4];
        var dtd = body[5];
        var appLen = body[6];
        var payloadStart = 7 + appLen;
        if (body.Length < payloadStart)
        {
            return null;
        }

        var appBytes = appLen > 0 ? body.Slice(7, appLen).ToArray() : Array.Empty<byte>();
        var payload = body.Slice(payloadStart).ToArray();
        return new S101Frame(slot, messageType, command, version, flags, dtd, appBytes, payload);
    }

    private static bool TryUnescape(ReadOnlySpan<byte> input, out byte[] unescaped)
    {
        var list = new List<byte>(input.Length);
        for (var i = 0; i < input.Length; i++)
        {
            var b = input[i];
            if (b == S101Constants.Ce)
            {
                if (i + 1 >= input.Length)
                {
                    unescaped = Array.Empty<byte>();
                    return false;
                }

                list.Add((byte)(input[++i] ^ S101Constants.Xor));
            }
            else
            {
                list.Add(b);
            }
        }

        unescaped = list.ToArray();
        return true;
    }

    private static void AppendEscaped(List<byte> target, ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
        {
            AppendEscaped(target, b);
        }
    }

    private static void AppendEscaped(List<byte> target, byte b)
    {
        if (b >= S101Constants.EscapeThreshold)
        {
            target.Add(S101Constants.Ce);
            target.Add((byte)(b ^ S101Constants.Xor));
        }
        else
        {
            target.Add(b);
        }
    }

    public static ushort ComputeCrc16(ReadOnlySpan<byte> data)
    {
        ushort crc = S101Constants.CrcInitial;
        foreach (var b in data)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                if ((crc & 1) != 0)
                {
                    crc = (ushort)((crc >> 1) ^ S101Constants.CrcPolynomial);
                }
                else
                {
                    crc >>= 1;
                }
            }
        }

        return crc;
    }
}
