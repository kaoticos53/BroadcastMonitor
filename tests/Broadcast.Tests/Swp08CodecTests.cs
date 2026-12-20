using Broadcast.Protocols.Swp08;

namespace Broadcast.Tests;

public sealed class Swp08CodecTests
{
    private readonly Swp08Codec _codec = new();

    [Fact]
    public void EncodeAndDecode_CrosspointConnectAndTally_MatchesWireSpec()
    {
        var connect = new Swp08CrosspointConnectMessage(Matrix: 0, Level: 1, Destination: 2, Source: 5);
        var encodedConnect = _codec.Encode(connect).ToArray();

        // DATA: [02, 01, 00, 02, 05], BYTE_COUNT: 05
        // sum + byteCount = 2 + 1 + 0 + 2 + 5 + 5 = 15 (0x0F) => checksum = 0xF1
        Assert.Equal([0x10, 0x02, 0x02, 0x01, 0x00, 0x02, 0x05, 0x05, 0xF1, 0x10, 0x03], encodedConnect);

        ReadOnlyMemory<byte> buffer = encodedConnect;
        Assert.True(_codec.TryDecode(ref buffer, out var decodedConnect));
        Assert.Equal(connect, decodedConnect);
        Assert.True(buffer.IsEmpty);

        var tally = new Swp08CrosspointTallyMessage(Matrix: 1, Level: 2, Destination: 4, Source: 7);
        var encodedTally = _codec.Encode(tally).ToArray();

        // DATA: [03, 12, 00, 04, 07], BYTE_COUNT: 05
        // sum + byteCount = 3 + 0x12 + 0 + 4 + 7 + 5 = 37 (0x25) => checksum = 0xDB
        Assert.Equal([0x10, 0x02, 0x03, 0x12, 0x00, 0x04, 0x07, 0x05, 0xDB, 0x10, 0x03], encodedTally);

        buffer = encodedTally;
        Assert.True(_codec.TryDecode(ref buffer, out var decodedTally));
        Assert.Equal(tally, decodedTally);
        Assert.True(buffer.IsEmpty);
    }

    [Fact]
    public void EncodeAndDecode_WhenDestinationOrSourceIs16_AppliesByteStuffing()
    {
        // Destination = 16 (0x10), Source = 5
        var destStuffed = new Swp08CrosspointConnectMessage(Matrix: 0, Level: 0, Destination: 16, Source: 5);
        var destBytes = _codec.Encode(destStuffed).ToArray();
        Assert.Equal([0x10, 0x02, 0x02, 0x00, 0x00, 0x10, 0x10, 0x05, 0x05, 0xE4, 0x10, 0x03], destBytes);

        ReadOnlyMemory<byte> buf = destBytes;
        Assert.True(_codec.TryDecode(ref buf, out var decodedDest));
        Assert.Equal(destStuffed, decodedDest);
        Assert.True(buf.IsEmpty);

        // Destination = 16 (0x10), Source = 16 (0x10)
        var bothStuffed = new Swp08CrosspointTallyMessage(Matrix: 0, Level: 0, Destination: 16, Source: 16);
        var bothBytes = _codec.Encode(bothStuffed).ToArray();
        // DATA: [03, 00, 00, 10, 10], BYTE_COUNT: 05 => sum = 3 + 16 + 16 + 5 = 40 (0x28) => chk = 0xD8
        Assert.Equal([0x10, 0x02, 0x03, 0x00, 0x00, 0x10, 0x10, 0x10, 0x10, 0x05, 0xD8, 0x10, 0x03], bothBytes);

        buf = bothBytes;
        Assert.True(_codec.TryDecode(ref buf, out var decodedBoth));
        Assert.Equal(bothStuffed, decodedBoth);

        // Case where CHECKSUM itself equals 0x10 (must also be stuffed):
        // cmd=02, matLvl=00, mult=00, byteCount=05 => need (2 + 5 + dest + src) = 0xF0 = 240 => dest=120, src=113
        var checksumStuffed = new Swp08CrosspointConnectMessage(Matrix: 0, Level: 0, Destination: 120, Source: 113);
        var chkBytes = _codec.Encode(checksumStuffed).ToArray();
        Assert.Equal([0x10, 0x02, 0x02, 0x00, 0x00, 120, 113, 0x05, 0x10, 0x10, 0x10, 0x03], chkBytes);

        buf = chkBytes;
        Assert.True(_codec.TryDecode(ref buf, out var decodedChk));
        Assert.Equal(checksumStuffed, decodedChk);

        // High indices (> 127) whose low 7 bits are 0x10: Destination = 272 (2*128 + 16), Source = 144 (1*128 + 16)
        var highIndices = new Swp08CrosspointConnectMessage(Matrix: 0, Level: 0, Destination: 272, Source: 144);
        var highBytes = _codec.Encode(highIndices).ToArray();
        buf = highBytes;
        Assert.True(_codec.TryDecode(ref buf, out var decodedHigh));
        Assert.Equal(highIndices, decodedHigh);
    }

    [Fact]
    public void EncodeAndDecode_AckAndNak_RoundTrips()
    {
        var ackBytes = _codec.Encode(new Swp08AckMessage()).ToArray();
        var nakBytes = _codec.Encode(new Swp08NakMessage()).ToArray();

        Assert.Equal([0x10, 0x06], ackBytes);
        Assert.Equal([0x10, 0x15], nakBytes);

        var combined = ackBytes.Concat(nakBytes).ToArray();
        ReadOnlyMemory<byte> buffer = combined;

        Assert.True(_codec.TryDecode(ref buffer, out var first));
        Assert.IsType<Swp08AckMessage>(first);

        Assert.True(_codec.TryDecode(ref buffer, out var second));
        Assert.IsType<Swp08NakMessage>(second);
        Assert.True(buffer.IsEmpty);
    }

    [Fact]
    public void Feed_WithFragmentedPacketsAcrossStuffingAndDelimiters_DecodesAllMessages()
    {
        var ack = _codec.Encode(new Swp08AckMessage()).ToArray();
        var stuffedConnect = _codec.Encode(new Swp08CrosspointConnectMessage(0, 0, 16, 16)).ToArray();
        var tally = _codec.Encode(new Swp08CrosspointTallyMessage(0, 0, 3, 16)).ToArray();

        var fullStream = ack.Concat(stuffedConnect).Concat(tally).ToArray();

        // Split deliberately right through DLE/ACK, DLE/STX, stuffed 0x10 0x10, and DLE/ETX.
        var collected = new List<Swp08Message>();
        foreach (var b in fullStream)
        {
            collected.AddRange(_codec.Feed([b]));
        }

        Assert.Equal(0, _codec.BufferedByteCount);
        Assert.Equal(3, collected.Count);
        Assert.IsType<Swp08AckMessage>(collected[0]);
        Assert.Equal(new Swp08CrosspointConnectMessage(0, 0, 16, 16), collected[1]);
        Assert.Equal(new Swp08CrosspointTallyMessage(0, 0, 3, 16), collected[2]);
    }

    [Fact]
    public void TryDecode_InvalidChecksumOrByteCount_ThrowsInvalidDataExceptionAndRecovers()
    {
        var valid = _codec.Encode(new Swp08CrosspointTallyMessage(0, 0, 1, 2)).ToArray();

        // Corrupt checksum byte.
        var badChecksum = valid.ToArray();
        badChecksum[^3] ^= 0xFF;

        // Corrupt BYTE_COUNT byte.
        var badByteCount = valid.ToArray();
        badByteCount[^4] = 0x09;

        var stream = badChecksum.Concat(badByteCount).Concat(valid).ToArray();
        ReadOnlyMemory<byte> buffer = stream;

        Assert.Throws<InvalidDataException>(() => _codec.TryDecode(ref buffer, out _));
        Assert.Throws<InvalidDataException>(() => _codec.TryDecode(ref buffer, out _));

        Assert.True(_codec.TryDecode(ref buffer, out var recovered));
        Assert.Equal(new Swp08CrosspointTallyMessage(0, 0, 1, 2), recovered);
        Assert.True(buffer.IsEmpty);
    }
}
