using System.Globalization;
using System.Text;
using Broadcast.Contracts;
using Broadcast.Core;

namespace Broadcast.Protocols.HyperDeck;

public sealed class HyperDeckCodec : IProtocolCodec<HyperDeckMessage>
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public ReadOnlyMemory<byte> Encode(HyperDeckMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var sb = new StringBuilder();
        var isMultiLine = message.Fields.Count > 0 || message.Clips.Count > 0 ||
                          message.Kind is HyperDeckMessageKind.ConnectionInfo
                              or HyperDeckMessageKind.TransportInfo
                              or HyperDeckMessageKind.AsyncTransportInfo
                              or HyperDeckMessageKind.SlotInfo
                              or HyperDeckMessageKind.AsyncSlotInfo
                              or HyperDeckMessageKind.ClipsInfo;

        sb.Append(message.StatusCode.ToString(CultureInfo.InvariantCulture));
        sb.Append(' ');
        sb.Append(message.StatusText.TrimEnd(':'));
        if (isMultiLine)
        {
            sb.Append(':');
        }

        sb.Append(HyperDeckConstants.LineEnding);

        if (isMultiLine)
        {
            foreach (var (key, value) in message.Fields)
            {
                sb.Append(key);
                sb.Append(": ");
                sb.Append(value);
                sb.Append(HyperDeckConstants.LineEnding);
            }

            foreach (var clip in message.Clips)
            {
                sb.Append(clip.ClipId.ToString(CultureInfo.InvariantCulture));
                sb.Append(": ");
                sb.Append(clip.Name);
                sb.Append(' ');
                sb.Append(clip.StartTimecode);
                sb.Append(' ');
                sb.Append(clip.Duration);
                sb.Append(HyperDeckConstants.LineEnding);
            }

            sb.Append(HyperDeckConstants.LineEnding);
        }

        return Utf8NoBom.GetBytes(sb.ToString());
    }

    public ReadOnlyMemory<byte> EncodeCommand(HyperDeckCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return Utf8NoBom.GetBytes(command.Line + HyperDeckConstants.LineEnding);
    }

    public bool TryDecode(ref ReadOnlyMemory<byte> buffer, out HyperDeckMessage? message)
    {
        message = null;
        if (buffer.IsEmpty)
        {
            return false;
        }

        var span = buffer.Span;

        // Skip leading blank lines if any stray CRLF appears between frames.
        var start = 0;
        while (start < span.Length && (span[start] == '\r' || span[start] == '\n'))
        {
            start++;
        }

        if (start > 0)
        {
            buffer = buffer.Slice(start);
            span = buffer.Span;
            if (span.IsEmpty)
            {
                return false;
            }
        }

        // Find end of first header line.
        var firstLineEnd = span.IndexOf((byte)'\n');
        if (firstLineEnd < 0)
        {
            return false;
        }

        var headerLength = firstLineEnd > 0 && span[firstLineEnd - 1] == '\r'
            ? firstLineEnd - 1
            : firstLineEnd;
        var headerLine = Utf8NoBom.GetString(span.Slice(0, headerLength)).Trim();

        // Multi-line HyperDeck blocks end their header with ':'.
        if (headerLine.EndsWith(':'))
        {
            var bodyStart = firstLineEnd + 1;
            var blockEnd = FindBlankLineEnd(span, bodyStart, out var consumed);
            if (blockEnd < 0)
            {
                return false;
            }

            var bodyBytes = span.Slice(bodyStart, blockEnd - bodyStart);
            var bodyText = Utf8NoBom.GetString(bodyBytes);
            message = ParseMessage(headerLine, bodyText);
            buffer = buffer.Slice(consumed);
            return true;
        }

        // Single-line response (e.g. "200 ok", "105 no disk").
        message = ParseMessage(headerLine, null);
        buffer = buffer.Slice(firstLineEnd + 1);
        return true;
    }

    private static int FindBlankLineEnd(ReadOnlySpan<byte> span, int startIndex, out int consumed)
    {
        var i = startIndex;
        while (i < span.Length)
        {
            var lf = span.Slice(i).IndexOf((byte)'\n');
            if (lf < 0)
            {
                consumed = 0;
                return -1;
            }

            var lineEnd = i + lf;
            var contentEnd = lineEnd > i && span[lineEnd - 1] == '\r' ? lineEnd - 1 : lineEnd;
            if (contentEnd == i)
            {
                consumed = lineEnd + 1;
                return i;
            }

            i = lineEnd + 1;
        }

        consumed = 0;
        return -1;
    }

    private static HyperDeckMessage ParseMessage(string headerLine, string? bodyText)
    {
        var trimmedHeader = headerLine.TrimEnd(':').Trim();
        var spaceIdx = trimmedHeader.IndexOf(' ');
        var statusCode = 0;
        var statusText = trimmedHeader;

        if (spaceIdx > 0 && int.TryParse(trimmedHeader.AsSpan(0, spaceIdx), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedCode))
        {
            statusCode = parsedCode;
            statusText = trimmedHeader[(spaceIdx + 1)..].Trim();
        }

        var kind = ClassifyKind(statusCode, statusText);
        var isAsync = statusCode is >= 500 and < 600;
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var clips = new List<MediaClipInfo>();

        if (!string.IsNullOrEmpty(bodyText))
        {
            var lines = bodyText.Split('\n');
            foreach (var rawLine in lines)
            {
                var line = rawLine.TrimEnd('\r').Trim();
                if (string.IsNullOrEmpty(line))
                {
                    continue;
                }

                var colonIdx = line.IndexOf(':');
                if (colonIdx <= 0)
                {
                    continue;
                }

                var key = line[..colonIdx].Trim();
                var value = line[(colonIdx + 1)..].Trim();

                if (kind == HyperDeckMessageKind.ClipsInfo &&
                    int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var clipId))
                {
                    if (TryParseClipValue(clipId, value, out var clipInfo))
                    {
                        clips.Add(clipInfo!);
                        continue;
                    }
                }

                fields[key] = value;
            }
        }

        return new HyperDeckMessage(
            StatusCode: statusCode,
            StatusText: statusText,
            Kind: kind,
            IsAsyncNotification: isAsync,
            Fields: fields,
            Clips: clips,
            RawHeader: headerLine);
    }

    private static bool TryParseClipValue(int clipId, string value, out MediaClipInfo? clip)
    {
        // Format: "<name> <startTimecode> <duration>" — split from right so names with spaces stay intact.
        var lastSpace = value.LastIndexOf(' ');
        if (lastSpace <= 0)
        {
            clip = null;
            return false;
        }

        var duration = value[(lastSpace + 1)..].Trim();
        var beforeDuration = value[..lastSpace].TrimEnd();
        var secondLastSpace = beforeDuration.LastIndexOf(' ');
        if (secondLastSpace <= 0)
        {
            clip = null;
            return false;
        }

        var startTc = beforeDuration[(secondLastSpace + 1)..].Trim();
        var name = beforeDuration[..secondLastSpace].Trim();
        clip = new MediaClipInfo(clipId, name, startTc, duration);
        return true;
    }

    private static HyperDeckMessageKind ClassifyKind(int statusCode, string statusText) =>
        statusCode switch
        {
            200 => HyperDeckMessageKind.Ok,
            202 => HyperDeckMessageKind.SlotInfo,
            205 => HyperDeckMessageKind.ClipsInfo,
            208 => HyperDeckMessageKind.TransportInfo,
            500 => HyperDeckMessageKind.ConnectionInfo,
            502 => HyperDeckMessageKind.AsyncSlotInfo,
            508 => HyperDeckMessageKind.AsyncTransportInfo,
            >= 100 and < 200 => HyperDeckMessageKind.Error,
            _ when statusText.Contains("transport info", StringComparison.OrdinalIgnoreCase) => HyperDeckMessageKind.TransportInfo,
            _ when statusText.Contains("slot info", StringComparison.OrdinalIgnoreCase) => HyperDeckMessageKind.SlotInfo,
            _ when statusText.Contains("clips info", StringComparison.OrdinalIgnoreCase) => HyperDeckMessageKind.ClipsInfo,
            _ => HyperDeckMessageKind.Unknown
        };
}
