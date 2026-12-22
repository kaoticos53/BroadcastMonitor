using Broadcast.Core;

namespace Broadcast.Protocols.HyperDeck;

public static class HyperDeckConstants
{
    public const int DefaultPort = 9993;
    public const string ProtocolName = "Blackmagic HyperDeck Ethernet Protocol";
    public const string LineEnding = "\r\n";
}

public enum HyperDeckMessageKind
{
    Unknown = 0,
    Ok = 1,
    Error = 2,
    ConnectionInfo = 3,
    TransportInfo = 4,
    SlotInfo = 5,
    ClipsInfo = 6,
    AsyncTransportInfo = 7,
    AsyncSlotInfo = 8
}

public sealed record HyperDeckTransportSnapshot(
    MediaTransportStatus Status,
    int Speed,
    int? SlotId,
    int? ClipId,
    string Timecode,
    string? VideoFormat);

public sealed record HyperDeckMessage(
    int StatusCode,
    string StatusText,
    HyperDeckMessageKind Kind,
    bool IsAsyncNotification,
    IReadOnlyDictionary<string, string> Fields,
    IReadOnlyList<MediaClipInfo> Clips,
    string? RawHeader = null)
{
    public bool IsError => StatusCode >= 100 && StatusCode < 200;

    public bool TryToConnectionInfo(out string? modelName, out string? protocolVersion)
    {
        if (Kind != HyperDeckMessageKind.ConnectionInfo)
        {
            modelName = null;
            protocolVersion = null;
            return false;
        }

        Fields.TryGetValue("model", out modelName);
        Fields.TryGetValue("protocol version", out protocolVersion);
        return true;
    }

    public bool TryToTransportUpdate(out HyperDeckTransportSnapshot? snapshot)
    {
        if (Kind is not (HyperDeckMessageKind.TransportInfo or HyperDeckMessageKind.AsyncTransportInfo))
        {
            snapshot = null;
            return false;
        }

        var statusRaw = Fields.GetValueOrDefault("status");
        var status = ParseTransportStatus(statusRaw);
        var speed = int.TryParse(Fields.GetValueOrDefault("speed"), out var parsedSpeed) ? parsedSpeed : 0;
        var slotId = ParseNullableInt(Fields.GetValueOrDefault("slot id"));
        var clipId = ParseNullableInt(Fields.GetValueOrDefault("clip id"));
        var timecode = Fields.GetValueOrDefault("display timecode")
            ?? Fields.GetValueOrDefault("timecode")
            ?? "00:00:00:00";
        var videoFormat = Fields.GetValueOrDefault("video format");

        snapshot = new HyperDeckTransportSnapshot(status, speed, slotId, clipId, timecode, videoFormat);
        return true;
    }

    public bool TryToSlotInfo(out StorageSlotInfo? slot)
    {
        if (Kind is not (HyperDeckMessageKind.SlotInfo or HyperDeckMessageKind.AsyncSlotInfo))
        {
            slot = null;
            return false;
        }

        if (!int.TryParse(Fields.GetValueOrDefault("slot id"), out var slotId) || slotId <= 0)
        {
            slot = null;
            return false;
        }

        var status = Fields.GetValueOrDefault("status") ?? "empty";
        var volumeName = Fields.GetValueOrDefault("volume name");
        var recTime = int.TryParse(Fields.GetValueOrDefault("recording time"), out var parsedRec)
            ? parsedRec
            : 0;
        var videoFormat = Fields.GetValueOrDefault("video format");

        slot = new StorageSlotInfo(slotId, status, string.IsNullOrWhiteSpace(volumeName) ? null : volumeName, recTime, videoFormat);
        return true;
    }

    public bool TryToClips(out IReadOnlyList<MediaClipInfo> clips)
    {
        if (Kind != HyperDeckMessageKind.ClipsInfo)
        {
            clips = Array.Empty<MediaClipInfo>();
            return false;
        }

        clips = Clips;
        return true;
    }

    public static MediaTransportStatus ParseTransportStatus(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "stopped" => MediaTransportStatus.Stopped,
            "play" => MediaTransportStatus.Playing,
            "record" => MediaTransportStatus.Recording,
            "preview" => MediaTransportStatus.Preview,
            "forward" or "rewind" or "jog" or "shuttle" => MediaTransportStatus.Shuttle,
            _ => MediaTransportStatus.Unknown
        };

    public static string FormatTransportStatus(MediaTransportStatus status) =>
        status switch
        {
            MediaTransportStatus.Stopped => "stopped",
            MediaTransportStatus.Playing => "play",
            MediaTransportStatus.Recording => "record",
            MediaTransportStatus.Preview => "preview",
            MediaTransportStatus.Shuttle => "shuttle",
            _ => "stopped"
        };

    private static int? ParseNullableInt(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), "none", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return int.TryParse(value.Trim(), out var parsed) ? parsed : null;
    }
}

public sealed record HyperDeckCommand(string Line)
{
    public static HyperDeckCommand TransportInfo { get; } = new("transport info");
    public static HyperDeckCommand ClipsGet { get; } = new("clips get");
    public static HyperDeckCommand Stop { get; } = new("stop");

    public static HyperDeckCommand SlotInfo(int slotId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotId);
        return new($"slot info: slot id: {slotId}");
    }

    public static HyperDeckCommand Notify(bool? transport = null, bool? slot = null)
    {
        var parts = new List<string>(2);
        if (transport.HasValue)
        {
            parts.Add($"transport: {(transport.Value ? "true" : "false")}");
        }

        if (slot.HasValue)
        {
            parts.Add($"slot: {(slot.Value ? "true" : "false")}");
        }

        if (parts.Count == 0)
        {
            throw new ArgumentException("At least one notification flag must be specified.");
        }

        return new($"notify: {string.Join(" ", parts)}");
    }

    public static HyperDeckCommand Play(int speed = 100) =>
        speed == 100
            ? new("play")
            : new($"play: speed: {speed}");

    public static HyperDeckCommand Record(string? clipName = null)
    {
        if (string.IsNullOrWhiteSpace(clipName))
        {
            return new("record");
        }

        var sanitized = clipName.Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal)
            .Trim();
        return new($"record: name: {sanitized}");
    }

    public static HyperDeckCommand SlotSelect(int slotId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotId);
        return new($"slot select: slot id: {slotId}");
    }

    public static HyperDeckCommand GotoClip(int clipId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clipId);
        return new($"goto: clip id: {clipId}");
    }
}
