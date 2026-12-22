namespace Broadcast.Core;

public enum MediaTransportStatus
{
    Unknown = 0,
    Stopped = 1,
    Playing = 2,
    Recording = 3,
    Preview = 4,
    Shuttle = 5
}

public sealed record StorageSlotInfo(
    int SlotId,
    string Status,
    string? VolumeName,
    int RecordingTimeSeconds,
    string? VideoFormat);

public sealed record MediaClipInfo(
    int ClipId,
    string Name,
    string StartTimecode,
    string Duration);

public sealed record MediaRecorderState(
    string DeviceId,
    MediaTransportStatus Status,
    int Speed,
    int? ActiveSlotId,
    int? ActiveClipId,
    string Timecode,
    string? VideoFormat,
    string? ModelName,
    IReadOnlyList<StorageSlotInfo> Slots,
    IReadOnlyList<MediaClipInfo> Clips,
    DateTimeOffset UpdatedAt);
