using Broadcast.Core;

namespace Broadcast.Protocols.Videohub;

public static class VideohubConstants
{
    public const int DefaultPort = 9990;
}

public enum VideohubLabelSection
{
    Input,
    Output,
    MonitoringOutput,
    SerialPort
}

public enum VideohubRoutingSection
{
    VideoOutput,
    VideoMonitoringOutput,
    SerialPort
}

public enum VideohubLockSection
{
    VideoOutput,
    MonitoringOutput,
    SerialPort
}

public enum VideohubStatusSection
{
    VideoInput,
    VideoOutput,
    SerialPort
}

public enum VideohubLockState
{
    Unlocked,
    Locked,
    Owned,
    ForceUnlock
}

public abstract record VideohubMessage;

public sealed record VideohubAckMessage() : VideohubMessage;

public sealed record VideohubNakMessage() : VideohubMessage;

public sealed record VideohubPingMessage() : VideohubMessage;

public sealed record VideohubProtocolPreambleMessage(string Version) : VideohubMessage;

public sealed record VideohubEndPreludeMessage() : VideohubMessage;

public sealed record VideohubConfigurationMessage(
    bool? GlobalTakeMode,
    IReadOnlyDictionary<int, bool> OutputTakeModes,
    IReadOnlyDictionary<string, string>? Attributes = null) : VideohubMessage;

public sealed record VideohubSerialDirectionsMessage(
    IReadOnlyDictionary<int, SerialPortDirection> Directions) : VideohubMessage;

public sealed record VideohubDeviceInfoMessage(
    string? ModelName,
    int? VideoInputs,
    int? VideoOutputs,
    int? VideoMonitoringOutputs,
    int? SerialPorts,
    IReadOnlyDictionary<string, string> Attributes) : VideohubMessage;

public sealed record VideohubLabelsMessage(
    VideohubLabelSection Section,
    IReadOnlyDictionary<int, string> Labels) : VideohubMessage;

public sealed record VideohubRoutingMessage(
    VideohubRoutingSection Section,
    IReadOnlyDictionary<int, int> Routes) : VideohubMessage;

public sealed record VideohubLocksMessage(
    VideohubLockSection Section,
    IReadOnlyDictionary<int, VideohubLockState> Locks) : VideohubMessage;

public sealed record VideohubStatusMessage(
    VideohubStatusSection Section,
    IReadOnlyDictionary<int, string> Statuses) : VideohubMessage;

public sealed record VideohubUnknownBlockMessage(
    string Header,
    IReadOnlyList<string> Lines) : VideohubMessage;
