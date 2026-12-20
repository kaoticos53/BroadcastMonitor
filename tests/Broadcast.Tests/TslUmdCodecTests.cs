using System.Text;
using Broadcast.Core;
using Broadcast.Protocols.TslUmd;

namespace Broadcast.Tests;

public sealed class TslUmdCodecTests
{
    [Fact]
    public void V31_EncodeAndDecode_ProducesExact18ByteWireFrame()
    {
        var codec = new TslUmdCodec(TslUmdVersion.V31);
        var message = new TslUmdMessage(
            Version: TslUmdVersion.V31,
            Update: new UmdUpdate(Index: 5, Text: "CAM 1", LeftTally: TallyState.Off, RightTally: TallyState.Red, TextTally: TallyState.Red),
            Brightness: 3,
            V31Tallies: new TslV31Tallies(Tally1: true, Tally2: false, Tally3: true, Tally4: false));

        var encoded = codec.Encode(message);
        Assert.Equal(18, encoded.Length);

        var expected = new byte[18];
        expected[0] = 0x85; // 0x80 + 5
        expected[1] = 0x35; // 0x30 (brightness 3) | bit0 | bit2
        Encoding.ASCII.GetBytes("CAM 1").CopyTo(expected, 2);
        Assert.Equal(expected, encoded.ToArray());

        ReadOnlyMemory<byte> buffer = encoded;
        Assert.True(codec.TryDecode(ref buffer, out var decoded));
        Assert.True(buffer.IsEmpty);
        Assert.NotNull(decoded);
        Assert.Equal(TslUmdVersion.V31, decoded!.Version);
        Assert.Equal(5, decoded.Update.Index);
        Assert.Equal("CAM 1", decoded.Update.Text);
        Assert.Equal(3, decoded.Brightness);
        Assert.Equal(new TslV31Tallies(true, false, true, false), decoded.V31Tallies);
        Assert.Equal(TallyState.Red, decoded.Update.RightTally);
        Assert.Equal(TallyState.Off, decoded.Update.LeftTally);
        Assert.Equal(TallyState.Red, decoded.Update.TextTally);
    }

    [Fact]
    public void V31_ValidatesAddress_TruncatesTo16Chars_AndSanitizesNonDisplayableAscii()
    {
        var codec = new TslUmdCodec(TslUmdVersion.V31);

        // Address 126 -> header 0xFE
        var maxAddr = codec.Encode(new TslUmdMessage(TslUmdVersion.V31, new UmdUpdate(126, "", TallyState.Off, TallyState.Off, TallyState.Off)));
        Assert.Equal(0xFE, maxAddr.Span[0]);

        // Address 127 -> throws
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            codec.Encode(new TslUmdMessage(TslUmdVersion.V31, new UmdUpdate(127, "BAD", TallyState.Off, TallyState.Off, TallyState.Off))));

        // Truncate to 16 chars
        var longMsg = codec.Encode(new TslUmdMessage(TslUmdVersion.V31, new UmdUpdate(0, "ABCDEFGHIJKLMNOPQRSTUVWXYZ", TallyState.Off, TallyState.Off, TallyState.Off)));
        Assert.Equal(18, longMsg.Length);
        Assert.Equal("ABCDEFGHIJKLMNOP", Encoding.Latin1.GetString(longMsg.Span.Slice(2, 16)));

        // Non-displayable ASCII replaced with '?'
        var sanitized = codec.Encode(new TslUmdMessage(TslUmdVersion.V31, new UmdUpdate(0, "Ünï ✓\tA", TallyState.Off, TallyState.Off, TallyState.Off)));
        Assert.Equal("?n? ??A", Encoding.Latin1.GetString(sanitized.Span.Slice(2, 7)));
        for (var i = 2; i < 18; i++)
        {
            var b = sanitized.Span[i];
            Assert.True(b == 0 || (b >= 0x20 && b <= 0x7E));
        }

        // Non-BMP emoji counts as a single '?' character
        var emoji = codec.Encode(new TslUmdMessage(TslUmdVersion.V31, new UmdUpdate(0, "😀" + new string('B', 20), TallyState.Off, TallyState.Off, TallyState.Off)));
        Assert.Equal("?" + new string('B', 15), Encoding.Latin1.GetString(emoji.Span.Slice(2, 16)));

        // Tally bits 1..4 map to bits 0..3 and brightness sits in bits 4..5
        Assert.Equal(0x31, codec.Encode(new TslUmdMessage(TslUmdVersion.V31, new UmdUpdate(0, "", TallyState.Off, TallyState.Off, TallyState.Off), 3, false, new TslV31Tallies(true, false, false, false))).Span[1]);
        Assert.Equal(0x32, codec.Encode(new TslUmdMessage(TslUmdVersion.V31, new UmdUpdate(0, "", TallyState.Off, TallyState.Off, TallyState.Off), 3, false, new TslV31Tallies(false, true, false, false))).Span[1]);
        Assert.Equal(0x34, codec.Encode(new TslUmdMessage(TslUmdVersion.V31, new UmdUpdate(0, "", TallyState.Off, TallyState.Off, TallyState.Off), 3, false, new TslV31Tallies(false, false, true, false))).Span[1]);
        Assert.Equal(0x38, codec.Encode(new TslUmdMessage(TslUmdVersion.V31, new UmdUpdate(0, "", TallyState.Off, TallyState.Off, TallyState.Off), 3, false, new TslV31Tallies(false, false, false, true))).Span[1]);
        Assert.Equal(0x1F, codec.Encode(new TslUmdMessage(TslUmdVersion.V31, new UmdUpdate(0, "", TallyState.Off, TallyState.Off, TallyState.Off), 1, false, new TslV31Tallies(true, true, true, true))).Span[1]);
    }

    [Fact]
    public void V50_EncodeAndDecode_MatchesSpecByteLayout()
    {
        var codec = new TslUmdCodec(TslUmdVersion.V50);
        var message = new TslUmdMessage(
            Version: TslUmdVersion.V50,
            Update: new UmdUpdate(
                Index: 0x0102,
                Text: "CAM 1",
                LeftTally: TallyState.Amber,
                RightTally: TallyState.Red,
                TextTally: TallyState.Green,
                Screen: 2),
            Brightness: 2,
            UseDleStx: false);

        var encoded = codec.Encode(message);
        // control = right(1) | text(2<<2) | left(3<<4) | brightness(2<<6) = 1 + 8 + 48 + 128 = 185 (0xB9)
        var expected = new byte[]
        {
            0x0F, 0x00, // PBC = 10 + 5 = 15
            0x00,       // VER = 0
            0x00,       // FLAGS = 0 (ASCII)
            0x02, 0x00, // SCREEN = 2
            0x02, 0x01, // INDEX = 0x0102
            0xB9, 0x00, // CONTROL = 0x00B9
            0x05, 0x00, // LENGTH = 5
            (byte)'C', (byte)'A', (byte)'M', (byte)' ', (byte)'1'
        };
        Assert.Equal(expected, encoded.ToArray());

        ReadOnlyMemory<byte> buffer = encoded;
        Assert.True(codec.TryDecode(ref buffer, out var decoded));
        Assert.True(buffer.IsEmpty);
        Assert.NotNull(decoded);
        Assert.Equal(TslUmdVersion.V50, decoded!.Version);
        Assert.Equal(2, decoded.Update.Screen);
        Assert.Equal(0x0102, decoded.Update.Index);
        Assert.Equal(TallyState.Red, decoded.Update.RightTally);
        Assert.Equal(TallyState.Green, decoded.Update.TextTally);
        Assert.Equal(TallyState.Amber, decoded.Update.LeftTally);
        Assert.Equal(2, decoded.Brightness);
        Assert.Equal("CAM 1", decoded.Update.Text);
    }

    [Fact]
    public void V50_Utf16LeAndTruncation_PreservesSurrogatePairs()
    {
        var codec = new TslUmdCodec(TslUmdVersion.V50);

        // Short UTF-16LE message with emoji surrogate pair
        var message = new TslUmdMessage(
            TslUmdVersion.V50,
            new UmdUpdate(1, "Ünï😀", TallyState.Green, TallyState.Off, TallyState.Amber, Screen: 0),
            Brightness: 3);

        var encoded = codec.Encode(message);
        Assert.Equal(0x01, encoded.Span[3]); // FLAGS bit 0 = UTF-16LE
        Assert.Equal(10, BitConverter.ToUInt16(encoded.Span.Slice(10, 2))); // 3*2 + 4 = 10 bytes
        Assert.Equal(20, BitConverter.ToUInt16(encoded.Span.Slice(0, 2)));  // PBC = 10 + 10 = 20

        ReadOnlyMemory<byte> buffer = encoded;
        Assert.True(codec.TryDecode(ref buffer, out var decoded));
        Assert.Equal("Ünï😀", decoded!.Update.Text);

        // Truncate UTF-16LE without splitting surrogate pair (max text = 2036 bytes)
        var longText = new string('Ü', 1017) + "😀"; // 2034 bytes + 4 bytes > 2036
        var longEncoded = codec.Encode(new TslUmdMessage(
            TslUmdVersion.V50,
            new UmdUpdate(0, longText, TallyState.Off, TallyState.Off, TallyState.Off)));
        Assert.Equal(2034, BitConverter.ToUInt16(longEncoded.Span.Slice(10, 2)));
        Assert.Equal(new string('Ü', 1017), Encoding.Unicode.GetString(longEncoded.Span.Slice(12, 2034)));
    }

    [Fact]
    public void V50_DleStxWrapping_Escapes0xFe_AndDecodesByteByByteViaFeed()
    {
        var codec = new TslUmdCodec(TslUmdVersion.V50);
        var message = new TslUmdMessage(
            TslUmdVersion.V50,
            new UmdUpdate(Index: 7, Text: "PGM", LeftTally: TallyState.Red, RightTally: TallyState.Green, TextTally: TallyState.Off, Screen: 0xFE),
            Brightness: 3,
            UseDleStx: true);

        var wrapped = codec.Encode(message).ToArray();
        Assert.Equal(0xFE, wrapped[0]); // DLE
        Assert.Equal(0x02, wrapped[1]); // STX
        // Raw screen low byte 0xFE at offset 4 becomes doubled [0xFE, 0xFE] at offsets 6..7
        Assert.Equal(0xFE, wrapped[6]);
        Assert.Equal(0xFE, wrapped[7]);

        var decodedMessages = new List<TslUmdMessage>();
        for (var i = 0; i < wrapped.Length; i++)
        {
            var chunk = wrapped.AsSpan(i, 1);
            var list = codec.Feed(chunk);
            if (i < wrapped.Length - 1)
            {
                Assert.Empty(list);
            }
            decodedMessages.AddRange(list);
        }

        Assert.Single(decodedMessages);
        Assert.Equal(0, codec.BufferedByteCount);
        Assert.Equal(0xFE, decodedMessages[0].Update.Screen);
        Assert.Equal(7, decodedMessages[0].Update.Index);
        Assert.Equal("PGM", decodedMessages[0].Update.Text);
        Assert.Equal(TallyState.Red, decodedMessages[0].Update.LeftTally);
        Assert.Equal(TallyState.Green, decodedMessages[0].Update.RightTally);
        Assert.Equal(TallyState.Off, decodedMessages[0].Update.TextTally);
        Assert.True(decodedMessages[0].UseDleStx);
    }
}
