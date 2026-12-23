using System.Text;

namespace Broadcast.Simulators;

public sealed record WireLogEntry(
    long Seq,
    DateTimeOffset Timestamp,
    string Direction,
    string Remote,
    string Summary,
    string? RawPreview = null,
    double? LatencyMs = null);

public sealed class ProtocolWireLog
{
    private readonly int _capacity;
    private readonly object _lock = new();
    private readonly Queue<WireLogEntry> _entries;
    private long _seq;

    public ProtocolWireLog(int capacity = 200)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
        _entries = new Queue<WireLogEntry>(capacity);
    }

    public int Capacity => _capacity;

    public long LatestSeq => Volatile.Read(ref _seq);

    public WireLogEntry Record(
        string direction,
        string remote,
        string summary,
        string? rawPreview = null,
        double? latencyMs = null,
        DateTimeOffset? timestamp = null)
    {
        var dir = string.IsNullOrWhiteSpace(direction) ? "SYS" : direction.Trim().ToUpperInvariant();
        var rem = string.IsNullOrWhiteSpace(remote) ? "local" : remote.Trim();
        var sum = string.IsNullOrWhiteSpace(summary) ? dir : summary.Trim();
        var preview = string.IsNullOrEmpty(rawPreview) ? null : TruncatePreview(rawPreview, 240);

        lock (_lock)
        {
            var nextSeq = ++_seq;
            var entry = new WireLogEntry(
                Seq: nextSeq,
                Timestamp: timestamp ?? DateTimeOffset.UtcNow,
                Direction: dir,
                Remote: rem,
                Summary: sum,
                RawPreview: preview,
                LatencyMs: latencyMs.HasValue ? Math.Round(latencyMs.Value, 2) : null);

            if (_entries.Count >= _capacity)
            {
                _entries.Dequeue();
            }

            _entries.Enqueue(entry);
            return entry;
        }
    }

    public IReadOnlyList<WireLogEntry> GetEntries(long sinceSeq = 0, int limit = 100)
    {
        var clampedLimit = Math.Clamp(limit, 1, _capacity);
        lock (_lock)
        {
            if (_entries.Count == 0)
            {
                return [];
            }

            var matching = _entries.Where(e => e.Seq > sinceSeq).ToList();
            if (matching.Count <= clampedLimit)
            {
                return matching;
            }

            return matching.Skip(matching.Count - clampedLimit).ToArray();
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
        }
    }

    public static string FormatAsciiPreview(string text, int maxLength = 160)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var normalized = text
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);

        return TruncatePreview(normalized, maxLength);
    }

    public static string FormatAsciiPreview(ReadOnlySpan<byte> bytes, int maxLength = 160)
    {
        if (bytes.IsEmpty)
        {
            return string.Empty;
        }

        var slice = bytes.Length > maxLength ? bytes[..maxLength] : bytes;
        var text = Encoding.ASCII.GetString(slice);
        var normalized = text
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);

        return bytes.Length > maxLength ? normalized + "..." : normalized;
    }

    public static string FormatHexPreview(ReadOnlySpan<byte> bytes, int maxBytes = 32)
    {
        if (bytes.IsEmpty)
        {
            return string.Empty;
        }

        var count = Math.Min(bytes.Length, maxBytes);
        var sb = new StringBuilder(count * 3 + 3);
        for (var i = 0; i < count; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(bytes[i].ToString("X2"));
        }

        if (bytes.Length > maxBytes)
        {
            sb.Append(" ...");
        }

        return sb.ToString();
    }

    private static string TruncatePreview(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..maxLength] + "...";
}
