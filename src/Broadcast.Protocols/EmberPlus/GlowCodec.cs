using System.Buffers.Binary;
using System.Text;

namespace Broadcast.Protocols.EmberPlus;

public static class GlowCodec
{
    private const byte ClassUniversal = 0x00;
    private const byte ClassApplication = 0x40;
    private const byte ClassContext = 0x80;
    private const byte ConstructedFlag = 0x20;

    private const int UniversalBoolean = 1;
    private const int UniversalInteger = 2;
    private const int UniversalReal = 9;
    private const int UniversalUtf8String = 12;
    private const int UniversalRelativeOid = 13;

    public static ReadOnlyMemory<byte> EncodeGetDirectory(int[]? path = null)
    {
        var commandBody = new List<byte>();
        WriteContextTlv(commandBody, 0, EncodeInteger(GlowConstants.CommandGetDirectory));
        var commandElement = WrapApplicationTlv(GlowConstants.TagCommand, commandBody.ToArray());

        byte[] innerElement;
        if (path is null || path.Length == 0)
        {
            innerElement = commandElement;
        }
        else
        {
            var children = WrapApplicationTlv(GlowConstants.TagElementCollection, WrapContextTlv(0, commandElement));
            var qNodeBody = new List<byte>();
            WriteContextTlv(qNodeBody, 0, EncodeRelativeOid(path));
            WriteContextTlv(qNodeBody, 2, children);
            innerElement = WrapApplicationTlv(GlowConstants.TagQualifiedNode, qNodeBody.ToArray());
        }

        return WrapApplicationTlv(GlowConstants.TagRootElementCollection, WrapContextTlv(0, innerElement));
    }

    public static ReadOnlyMemory<byte> EncodeTreePacket(GlowTreePacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);

        var rootElements = new List<byte>();

        foreach (var node in packet.Nodes)
        {
            var qNodeBody = new List<byte>();
            WriteContextTlv(qNodeBody, 0, EncodeRelativeOid(node.Path));

            var contents = new List<byte>();
            WriteContextTlv(contents, 0, EncodeUtf8String(node.Identifier));
            if (node.Description is not null)
            {
                WriteContextTlv(contents, 1, EncodeUtf8String(node.Description));
            }

            if (node.IsOnline.HasValue)
            {
                WriteContextTlv(contents, 3, EncodeBoolean(node.IsOnline.Value));
            }

            WriteContextTlv(qNodeBody, 1, WrapUniversalSet(contents.ToArray()));
            WriteContextTlv(rootElements, 0, WrapApplicationTlv(GlowConstants.TagQualifiedNode, qNodeBody.ToArray()));
        }

        foreach (var param in packet.Parameters)
        {
            var qParamBody = new List<byte>();
            WriteContextTlv(qParamBody, 0, EncodeRelativeOid(param.Path));

            var contents = new List<byte>();
            WriteContextTlv(contents, 0, EncodeUtf8String(param.Identifier));
            if (param.Description is not null)
            {
                WriteContextTlv(contents, 1, EncodeUtf8String(param.Description));
            }

            if (param.Value is not null)
            {
                WriteContextTlv(contents, 2, EncodePrimitiveValue(param.Value));
            }

            WriteContextTlv(qParamBody, 1, WrapUniversalSet(contents.ToArray()));
            WriteContextTlv(rootElements, 0, WrapApplicationTlv(GlowConstants.TagQualifiedParameter, qParamBody.ToArray()));
        }

        return WrapApplicationTlv(GlowConstants.TagRootElementCollection, rootElements.ToArray());
    }

    public static GlowTreePacket DecodeTreePacket(ReadOnlyMemory<byte> payload)
    {
        var nodes = new List<GlowNodeInfo>();
        var parameters = new List<GlowParameterInfo>();

        var span = payload.Span;
        var offset = 0;
        while (offset < span.Length)
        {
            if (!TryReadTlv(span, ref offset, out var tagClass, out var tagNumber, out _, out var value))
            {
                break;
            }

            if (tagClass == ClassApplication && tagNumber == GlowConstants.TagRootElementCollection)
            {
                ParseElementCollection(value, Array.Empty<int>(), nodes, parameters);
            }
            else if (tagClass == ClassApplication)
            {
                ParseSingleApplicationElement(tagNumber, value, Array.Empty<int>(), nodes, parameters);
            }
        }

        return new GlowTreePacket(nodes, parameters);
    }

    private static void ParseElementCollection(
        ReadOnlySpan<byte> content,
        int[] parentPath,
        List<GlowNodeInfo> nodes,
        List<GlowParameterInfo> parameters)
    {
        var offset = 0;
        while (offset < content.Length)
        {
            if (!TryReadTlv(content, ref offset, out var tagClass, out var tagNumber, out _, out var value))
            {
                break;
            }

            if (tagClass == ClassContext && tagNumber == 0)
            {
                var innerOffset = 0;
                while (innerOffset < value.Length)
                {
                    if (!TryReadTlv(value, ref innerOffset, out var innerClass, out var innerTag, out _, out var innerVal))
                    {
                        break;
                    }

                    if (innerClass == ClassApplication)
                    {
                        ParseSingleApplicationElement(innerTag, innerVal, parentPath, nodes, parameters);
                    }
                }
            }
            else if (tagClass == ClassApplication)
            {
                ParseSingleApplicationElement(tagNumber, value, parentPath, nodes, parameters);
            }
        }
    }

    private static void ParseSingleApplicationElement(
        int tagNumber,
        ReadOnlySpan<byte> content,
        int[] parentPath,
        List<GlowNodeInfo> nodes,
        List<GlowParameterInfo> parameters)
    {
        if (tagNumber is GlowConstants.TagNode or GlowConstants.TagQualifiedNode)
        {
            var isQualified = tagNumber == GlowConstants.TagQualifiedNode;
            var path = parentPath;
            string? identifier = null;
            string? description = null;
            bool? isOnline = null;
            byte[]? childrenBytes = null;
            var hasChildren = false;

            var offset = 0;
            while (offset < content.Length)
            {
                if (!TryReadTlv(content, ref offset, out var cls, out var num, out _, out var val))
                {
                    break;
                }

                if (cls != ClassContext)
                {
                    continue;
                }

                switch (num)
                {
                    case 0:
                        path = isQualified ? DecodeRelativeOid(val) : AppendPath(parentPath, (int)DecodeInteger(val));
                        break;
                    case 1:
                        ParseNodeContents(val, out identifier, out description, out isOnline);
                        break;
                    case 2:
                        childrenBytes = val.ToArray();
                        hasChildren = true;
                        break;
                }
            }

            if (identifier is not null)
            {
                nodes.Add(new GlowNodeInfo(path, identifier, description, isOnline));
            }

            if (hasChildren && childrenBytes is not null)
            {
                var childrenSpan = childrenBytes.AsSpan();
                var childOffset = 0;
                while (childOffset < childrenSpan.Length)
                {
                    if (!TryReadTlv(childrenSpan, ref childOffset, out var cCls, out var cTag, out _, out var cVal))
                    {
                        break;
                    }

                    if (cCls == ClassApplication && cTag == GlowConstants.TagElementCollection)
                    {
                        ParseElementCollection(cVal, path, nodes, parameters);
                    }
                }
            }
        }
        else if (tagNumber is GlowConstants.TagParameter or GlowConstants.TagQualifiedParameter)
        {
            var isQualified = tagNumber == GlowConstants.TagQualifiedParameter;
            var path = parentPath;
            string? identifier = null;
            string? description = null;
            object? paramValue = null;

            var offset = 0;
            while (offset < content.Length)
            {
                if (!TryReadTlv(content, ref offset, out var cls, out var num, out _, out var val))
                {
                    break;
                }

                if (cls != ClassContext)
                {
                    continue;
                }

                switch (num)
                {
                    case 0:
                        path = isQualified ? DecodeRelativeOid(val) : AppendPath(parentPath, (int)DecodeInteger(val));
                        break;
                    case 1:
                        ParseParameterContents(val, out identifier, out description, out paramValue);
                        break;
                }
            }

            if (identifier is not null)
            {
                parameters.Add(new GlowParameterInfo(path, identifier, description, paramValue));
            }
        }
    }

    private static void ParseNodeContents(
        ReadOnlySpan<byte> wrapper,
        out string? identifier,
        out string? description,
        out bool? isOnline)
    {
        identifier = null;
        description = null;
        isOnline = null;

        var setContent = UnwrapIfSet(wrapper);
        var offset = 0;
        while (offset < setContent.Length)
        {
            if (!TryReadTlv(setContent, ref offset, out var cls, out var num, out _, out var val))
            {
                break;
            }

            if (cls != ClassContext)
            {
                continue;
            }

            switch (num)
            {
                case 0:
                    identifier = DecodeStringFromContext(val);
                    break;
                case 1:
                    description = DecodeStringFromContext(val);
                    break;
                case 3:
                    isOnline = DecodeBooleanFromContext(val);
                    break;
            }
        }
    }

    private static void ParseParameterContents(
        ReadOnlySpan<byte> wrapper,
        out string? identifier,
        out string? description,
        out object? paramValue)
    {
        identifier = null;
        description = null;
        paramValue = null;

        var setContent = UnwrapIfSet(wrapper);
        var offset = 0;
        while (offset < setContent.Length)
        {
            if (!TryReadTlv(setContent, ref offset, out var cls, out var num, out _, out var val))
            {
                break;
            }

            if (cls != ClassContext)
            {
                continue;
            }

            switch (num)
            {
                case 0:
                    identifier = DecodeStringFromContext(val);
                    break;
                case 1:
                    description = DecodeStringFromContext(val);
                    break;
                case 2:
                    paramValue = DecodePrimitiveValue(val);
                    break;
            }
        }
    }

    private static byte[] UnwrapIfSet(ReadOnlySpan<byte> data)
    {
        var offset = 0;
        if (TryReadTlv(data, ref offset, out var cls, out var num, out var constructed, out var inner) &&
            cls == ClassUniversal && constructed && num == 17)
        {
            return inner.ToArray();
        }

        return data.ToArray();
    }

    private static string? DecodeStringFromContext(ReadOnlySpan<byte> data)
    {
        var offset = 0;
        if (TryReadTlv(data, ref offset, out _, out _, out _, out var inner))
        {
            return Encoding.UTF8.GetString(inner);
        }

        return Encoding.UTF8.GetString(data);
    }

    private static bool? DecodeBooleanFromContext(ReadOnlySpan<byte> data)
    {
        var offset = 0;
        if (TryReadTlv(data, ref offset, out _, out _, out _, out var inner) && inner.Length > 0)
        {
            return inner[0] != 0;
        }

        return null;
    }

    private static object? DecodePrimitiveValue(ReadOnlySpan<byte> data)
    {
        var offset = 0;
        if (!TryReadTlv(data, ref offset, out _, out var tagNumber, out _, out var inner))
        {
            return null;
        }

        return tagNumber switch
        {
            UniversalBoolean => inner.Length > 0 && inner[0] != 0,
            UniversalInteger => DecodeInteger(inner),
            UniversalReal => DecodeReal(inner),
            UniversalUtf8String => Encoding.UTF8.GetString(inner),
            _ => inner.ToArray()
        };
    }

    private static byte[] EncodePrimitiveValue(object value) => value switch
    {
        bool b => EncodeBoolean(b),
        int i => EncodeInteger(i),
        long l => EncodeInteger(l),
        double d => EncodeReal(d),
        float f => EncodeReal(f),
        _ => EncodeUtf8String(value.ToString() ?? string.Empty)
    };

    private static byte[] EncodeBoolean(bool value) =>
        WrapTlv(ClassUniversal | UniversalBoolean, [value ? (byte)0xFF : (byte)0x00]);

    private static byte[] EncodeInteger(long value)
    {
        var bytes = new List<byte>(8);
        var v = value;
        do
        {
            bytes.Add((byte)(v & 0xFF));
            v >>= 8;
        } while (v != 0 && v != -1);

        var last = bytes[^1];
        if (value >= 0 && (last & 0x80) != 0)
        {
            bytes.Add(0x00);
        }
        else if (value < 0 && (last & 0x80) == 0)
        {
            bytes.Add(0xFF);
        }

        bytes.Reverse();
        return WrapTlv(ClassUniversal | UniversalInteger, bytes.ToArray());
    }

    private static long DecodeInteger(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return 0;
        }

        long result = (bytes[0] & 0x80) != 0 ? -1 : 0;
        foreach (var b in bytes)
        {
            result = (result << 8) | b;
        }

        return result;
    }

    private static byte[] EncodeReal(double value)
    {
        if (value == 0.0)
        {
            return WrapTlv(ClassUniversal | UniversalReal, Array.Empty<byte>());
        }

        // IEEE 754 binary64 encoding per ASN.1 BER (mantissa * 2^exp):
        var bits = BitConverter.DoubleToUInt64Bits(value);
        var negative = (bits >> 63) != 0;
        var biasedExp = (int)((bits >> 52) & 0x7FF);
        var mantissa = (bits & ((1UL << 52) - 1)) | (1UL << 52);
        var exponent = biasedExp - 1023 - 52;

        while (mantissa != 0 && (mantissa & 1) == 0)
        {
            mantissa >>= 1;
            exponent++;
        }

        var expBytes = EncodeMinimalSignedInt(exponent);
        var header = (byte)(0x80 | (negative ? 0x40 : 0x00) | (expBytes.Length - 1));
        var content = new List<byte>(1 + expBytes.Length + 8) { header };
        content.AddRange(expBytes);
        var mantissaBytes = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(mantissaBytes, mantissa);
        var firstNonZero = 0;
        while (firstNonZero < 7 && mantissaBytes[firstNonZero] == 0)
        {
            firstNonZero++;
        }

        content.AddRange(mantissaBytes[firstNonZero..]);
        return WrapTlv(ClassUniversal | UniversalReal, content.ToArray());
    }

    private static double DecodeReal(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return 0.0;
        }

        var header = bytes[0];
        if ((header & 0x80) == 0)
        {
            return double.NaN;
        }

        var negative = (header & 0x40) != 0;
        var expLen = (header & 0x03) + 1;
        if (bytes.Length < 1 + expLen)
        {
            return double.NaN;
        }

        var exponent = (int)DecodeInteger(bytes.Slice(1, expLen));
        ulong mantissa = 0;
        foreach (var b in bytes.Slice(1 + expLen))
        {
            mantissa = (mantissa << 8) | b;
        }

        var value = Math.ScaleB(mantissa, exponent);
        return negative ? -value : value;
    }

    private static byte[] EncodeMinimalSignedInt(int value)
    {
        if (value is >= -128 and <= 127)
        {
            return [(byte)(value & 0xFF)];
        }

        if (value is >= -32768 and <= 32767)
        {
            return [(byte)((value >> 8) & 0xFF), (byte)(value & 0xFF)];
        }

        return [(byte)((value >> 16) & 0xFF), (byte)((value >> 8) & 0xFF), (byte)(value & 0xFF)];
    }

    private static byte[] EncodeUtf8String(string value) =>
        WrapTlv(ClassUniversal | UniversalUtf8String, Encoding.UTF8.GetBytes(value));

    private static byte[] EncodeRelativeOid(IReadOnlyList<int> path)
    {
        var bytes = new List<byte>(path.Count * 2);
        foreach (var subId in path)
        {
            var v = (uint)subId;
            var chunk = new Stack<byte>();
            chunk.Push((byte)(v & 0x7F));
            v >>= 7;
            while (v > 0)
            {
                chunk.Push((byte)((v & 0x7F) | 0x80));
                v >>= 7;
            }

            while (chunk.Count > 0)
            {
                bytes.Add(chunk.Pop());
            }
        }

        return WrapTlv(ClassUniversal | UniversalRelativeOid, bytes.ToArray());
    }

    private static int[] DecodeRelativeOid(ReadOnlySpan<byte> data)
    {
        var offset = 0;
        var inner = TryReadTlv(data, ref offset, out var cls, out var num, out _, out var oidBytes) &&
                    cls == ClassUniversal && num == UniversalRelativeOid
            ? oidBytes
            : data;

        var result = new List<int>();
        var current = 0;
        foreach (var b in inner)
        {
            current = (current << 7) | (b & 0x7F);
            if ((b & 0x80) == 0)
            {
                result.Add(current);
                current = 0;
            }
        }

        return result.ToArray();
    }

    private static void WriteContextTlv(List<byte> target, int contextTag, ReadOnlySpan<byte> content)
    {
        target.AddRange(WrapContextTlv(contextTag, content));
    }

    private static byte[] WrapContextTlv(int contextTag, ReadOnlySpan<byte> content) =>
        WrapTlv((byte)(ClassContext | ConstructedFlag | contextTag), content);

    private static byte[] WrapApplicationTlv(int appTag, ReadOnlySpan<byte> content) =>
        WrapTlv((byte)(ClassApplication | ConstructedFlag | appTag), content);

    private static byte[] WrapUniversalSet(ReadOnlySpan<byte> content) =>
        WrapTlv(ClassUniversal | ConstructedFlag | 17, content);

    private static byte[] WrapTlv(byte tagByte, ReadOnlySpan<byte> content)
    {
        var result = new List<byte>(content.Length + 6) { tagByte };
        WriteLength(result, content.Length);
        result.AddRange(content);
        return result.ToArray();
    }

    private static void WriteLength(List<byte> target, int length)
    {
        if (length < 0x80)
        {
            target.Add((byte)length);
            return;
        }

        var lenBytes = new Stack<byte>();
        var remaining = length;
        while (remaining > 0)
        {
            lenBytes.Push((byte)(remaining & 0xFF));
            remaining >>= 8;
        }

        target.Add((byte)(0x80 | lenBytes.Count));
        while (lenBytes.Count > 0)
        {
            target.Add(lenBytes.Pop());
        }
    }

    private static bool TryReadTlv(
        ReadOnlySpan<byte> span,
        ref int offset,
        out byte tagClass,
        out int tagNumber,
        out bool constructed,
        out ReadOnlySpan<byte> value)
    {
        tagClass = 0;
        tagNumber = 0;
        constructed = false;
        value = default;

        if (offset >= span.Length)
        {
            return false;
        }

        var firstTag = span[offset++];
        tagClass = (byte)(firstTag & 0xC0);
        constructed = (firstTag & ConstructedFlag) != 0;
        tagNumber = firstTag & 0x1F;

        if (tagNumber == 0x1F)
        {
            tagNumber = 0;
            while (offset < span.Length)
            {
                var next = span[offset++];
                tagNumber = (tagNumber << 7) | (next & 0x7F);
                if ((next & 0x80) == 0)
                {
                    break;
                }
            }
        }

        if (offset >= span.Length)
        {
            return false;
        }

        var lenByte = span[offset++];
        if (lenByte == 0x80)
        {
            // Indefinite length: find matching end-of-contents (0x00 0x00) respecting nesting.
            var start = offset;
            var depth = 1;
            var scan = offset;
            while (scan + 1 < span.Length && depth > 0)
            {
                if (span[scan] == 0x00 && span[scan + 1] == 0x00)
                {
                    depth--;
                    if (depth == 0)
                    {
                        value = span.Slice(start, scan - start);
                        offset = scan + 2;
                        return true;
                    }

                    scan += 2;
                    continue;
                }

                var childScan = scan;
                if (childScan >= span.Length)
                {
                    break;
                }

                var cTag = span[childScan++];
                if ((cTag & 0x1F) == 0x1F)
                {
                    while (childScan < span.Length && (span[childScan++] & 0x80) != 0)
                    {
                    }
                }

                if (childScan >= span.Length)
                {
                    break;
                }

                var cLen = span[childScan++];
                if (cLen == 0x80)
                {
                    depth++;
                    scan = childScan;
                }
                else if ((cLen & 0x80) == 0)
                {
                    scan = childScan + cLen;
                }
                else
                {
                    var count = cLen & 0x7F;
                    var definite = 0;
                    for (var k = 0; k < count && childScan < span.Length; k++)
                    {
                        definite = (definite << 8) | span[childScan++];
                    }

                    scan = childScan + definite;
                }
            }

            return false;
        }

        int length;
        if ((lenByte & 0x80) == 0)
        {
            length = lenByte;
        }
        else
        {
            var numLenBytes = lenByte & 0x7F;
            length = 0;
            for (var i = 0; i < numLenBytes; i++)
            {
                if (offset >= span.Length)
                {
                    return false;
                }

                length = (length << 8) | span[offset++];
            }
        }

        if (offset + length > span.Length)
        {
            return false;
        }

        value = span.Slice(offset, length);
        offset += length;
        return true;
    }

    private static int[] AppendPath(int[] parent, int child)
    {
        var next = new int[parent.Length + 1];
        parent.CopyTo(next, 0);
        next[^1] = child;
        return next;
    }
}
