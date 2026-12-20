using Broadcast.Contracts;

namespace Broadcast.Protocols.Swp08;

public sealed class Swp08Codec : IProtocolCodec<Swp08Message>
{
    private readonly List<byte> _internalBuffer = new();

    public int BufferedByteCount => _internalBuffer.Count;

    public void ResetBuffer()
    {
        _internalBuffer.Clear();
    }

    public IReadOnlyList<Swp08Message> Feed(ReadOnlySpan<byte> chunk)
    {
        if (!chunk.IsEmpty)
        {
            _internalBuffer.AddRange(chunk);
        }

        if (_internalBuffer.Count == 0)
        {
            return Array.Empty<Swp08Message>();
        }

        var working = _internalBuffer.ToArray();
        ReadOnlyMemory<byte> slice = working;
        var messages = new List<Swp08Message>();

        try
        {
            while (TryDecode(ref slice, out var message))
            {
                if (message is not null)
                {
                    messages.Add(message);
                }
            }
        }
        finally
        {
            _internalBuffer.Clear();
            if (!slice.IsEmpty)
            {
                _internalBuffer.AddRange(slice.Span);
            }
        }

        return messages;
    }

    public ReadOnlyMemory<byte> Encode(Swp08Message message)
    {
        ArgumentNullException.ThrowIfNull(message);

        switch (message)
        {
            case Swp08AckMessage:
                return new[] { Swp08Constants.Dle, Swp08Constants.Ack };

            case Swp08NakMessage:
                return new[] { Swp08Constants.Dle, Swp08Constants.Nak };

            case Swp08CrosspointConnectMessage connect:
                return EncodeCrosspointFrame(
                    Swp08Constants.CommandCrosspointConnect,
                    connect.Matrix,
                    connect.Level,
                    connect.Destination,
                    connect.Source);

            case Swp08CrosspointTallyMessage tally:
                return EncodeCrosspointFrame(
                    Swp08Constants.CommandCrosspointTally,
                    tally.Matrix,
                    tally.Level,
                    tally.Destination,
                    tally.Source);

            case Swp08UnknownMessage unknown:
            {
                var data = new byte[1 + unknown.Payload.Length];
                data[0] = unknown.Command;
                unknown.Payload.CopyTo(data, 1);
                return WrapFrame(data);
            }

            default:
                throw new NotSupportedException($"Unsupported SW-P-08 message type: {message.GetType().Name}");
        }
    }

    public bool TryDecode(ref ReadOnlyMemory<byte> buffer, out Swp08Message? message)
    {
        message = null;
        var span = buffer.Span;

        if (span.IsEmpty)
        {
            return false;
        }

        var dleIndex = span.IndexOf(Swp08Constants.Dle);
        if (dleIndex < 0)
        {
            // No DLE start byte present; discard noise bytes.
            buffer = ReadOnlyMemory<byte>.Empty;
            return false;
        }

        if (dleIndex > 0)
        {
            buffer = buffer[dleIndex..];
            span = buffer.Span;
        }

        if (span.Length < 2)
        {
            return false;
        }

        var secondByte = span[1];

        if (secondByte == Swp08Constants.Ack)
        {
            buffer = buffer[2..];
            message = new Swp08AckMessage();
            return true;
        }

        if (secondByte == Swp08Constants.Nak)
        {
            buffer = buffer[2..];
            message = new Swp08NakMessage();
            return true;
        }

        if (secondByte != Swp08Constants.Stx)
        {
            // Unexpected control byte after DLE; advance past it and keep searching.
            buffer = buffer[1..];
            return TryDecode(ref buffer, out message);
        }

        // Scan frame body starting after DLE STX, unstuffing DLE DLE -> DLE until DLE ETX.
        var unstuffed = new List<byte>(16);
        var i = 2;
        var foundEnd = false;

        while (i < span.Length)
        {
            var b = span[i];
            if (b == Swp08Constants.Dle)
            {
                if (i + 1 >= span.Length)
                {
                    // Incomplete escape sequence at packet boundary; wait for more bytes.
                    return false;
                }

                var next = span[i + 1];
                if (next == Swp08Constants.Dle)
                {
                    unstuffed.Add(Swp08Constants.Dle);
                    i += 2;
                    continue;
                }

                if (next == Swp08Constants.Etx)
                {
                    i += 2;
                    foundEnd = true;
                    break;
                }

                // Unexpected DLE sequence; skip framing error past DLE STX.
                buffer = buffer[2..];
                throw new InvalidDataException($"Unexpected byte 0x{next:X2} after DLE inside SW-P-08 frame.");
            }

            unstuffed.Add(b);
            i++;
        }

        if (!foundEnd)
        {
            return false;
        }

        // Always advance buffer past DLE ETX so caller can recover from corrupt frames.
        buffer = buffer[i..];

        if (unstuffed.Count < 3)
        {
            throw new InvalidDataException($"SW-P-08 frame too short ({unstuffed.Count} unstuffed bytes).");
        }

        var checksum = unstuffed[^1];
        var byteCount = unstuffed[^2];
        var dataLength = unstuffed.Count - 2;

        if (byteCount != dataLength)
        {
            throw new InvalidDataException(
                $"SW-P-08 BYTE_COUNT mismatch: header declared {byteCount}, received {dataLength} data bytes.");
        }

        var sum = byteCount + checksum;
        for (var d = 0; d < dataLength; d++)
        {
            sum += unstuffed[d];
        }

        if ((sum & 0xFF) != 0)
        {
            throw new InvalidDataException(
                $"SW-P-08 checksum validation failed (sum mod 256 = {sum & 0xFF}, expected 0).");
        }

        message = ParseFrameData(unstuffed, dataLength);
        return true;
    }

    public static byte ComputeChecksum(ReadOnlySpan<byte> data, byte byteCount)
    {
        var sum = (int)byteCount;
        foreach (var b in data)
        {
            sum += b;
        }

        return (byte)((256 - (sum & 0xFF)) & 0xFF);
    }

    private static ReadOnlyMemory<byte> EncodeCrosspointFrame(
        byte command,
        byte matrix,
        byte level,
        int destination,
        int source)
    {
        if (matrix > 15)
        {
            throw new ArgumentOutOfRangeException(nameof(matrix), matrix, "SW-P-08 matrix must be 0..15.");
        }

        if (level > 15)
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, "SW-P-08 level must be 0..15.");
        }

        if (destination is < 0 or > 1023)
        {
            throw new ArgumentOutOfRangeException(nameof(destination), destination, "SW-P-08 destination must be 0..1023.");
        }

        if (source is < 0 or > 1023)
        {
            throw new ArgumentOutOfRangeException(nameof(source), source, "SW-P-08 source must be 0..1023.");
        }

        var matrixLevel = (byte)((matrix << 4) | (level & 0x0F));
        var multiplier = (byte)(((destination >> 7) << 4) | ((source >> 7) & 0x07));
        var destLo = (byte)(destination & 0x7F);
        var srcLo = (byte)(source & 0x7F);

        ReadOnlySpan<byte> data = [command, matrixLevel, multiplier, destLo, srcLo];
        return WrapFrame(data);
    }

    private static ReadOnlyMemory<byte> WrapFrame(ReadOnlySpan<byte> data)
    {
        if (data.Length > byte.MaxValue)
        {
            throw new ArgumentException("SW-P-08 data payload exceeds 255 bytes.", nameof(data));
        }

        var byteCount = (byte)data.Length;
        var checksum = ComputeChecksum(data, byteCount);

        var output = new List<byte>(data.Length + 6)
        {
            Swp08Constants.Dle,
            Swp08Constants.Stx
        };

        foreach (var b in data)
        {
            AppendStuffed(output, b);
        }

        AppendStuffed(output, byteCount);
        AppendStuffed(output, checksum);

        output.Add(Swp08Constants.Dle);
        output.Add(Swp08Constants.Etx);

        return output.ToArray();
    }

    private static void AppendStuffed(List<byte> output, byte value)
    {
        output.Add(value);
        if (value == Swp08Constants.Dle)
        {
            output.Add(Swp08Constants.Dle);
        }
    }

    private static Swp08Message ParseFrameData(List<byte> unstuffed, int dataLength)
    {
        var command = unstuffed[0];

        if ((command == Swp08Constants.CommandCrosspointConnect || command == Swp08Constants.CommandCrosspointTally) &&
            dataLength >= 5)
        {
            var matrixLevel = unstuffed[1];
            var multiplier = unstuffed[2];
            var destLo = unstuffed[3];
            var srcLo = unstuffed[4];

            var matrix = (byte)((matrixLevel >> 4) & 0x0F);
            var level = (byte)(matrixLevel & 0x0F);
            var destination = (((multiplier >> 4) & 0x07) << 7) | (destLo & 0x7F);
            var source = ((multiplier & 0x07) << 7) | (srcLo & 0x7F);

            return command == Swp08Constants.CommandCrosspointConnect
                ? new Swp08CrosspointConnectMessage(matrix, level, destination, source)
                : new Swp08CrosspointTallyMessage(matrix, level, destination, source);
        }

        var payload = new byte[Math.Max(0, dataLength - 1)];
        for (var i = 1; i < dataLength; i++)
        {
            payload[i - 1] = unstuffed[i];
        }

        return new Swp08UnknownMessage(command, payload);
    }
}
