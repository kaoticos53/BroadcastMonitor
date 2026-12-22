using System.Globalization;
using System.Text;
using Broadcast.Contracts;
using Broadcast.Core;

namespace Broadcast.Protocols.Videohub;

public sealed class VideohubCodec : IProtocolCodec<VideohubMessage>
{
    private const string ProtocolPreambleHeader = "PROTOCOL PREAMBLE";
    private const string EndPreludeHeader = "END PRELUDE";
    private const string ConfigurationHeader = "CONFIGURATION";
    private const string SerialPortDirectionsHeader = "SERIAL PORT DIRECTIONS";
    private const string DeviceHeader = "VIDEOHUB DEVICE";

    private const string InputLabelsHeader = "INPUT LABELS";
    private const string OutputLabelsHeader = "OUTPUT LABELS";
    private const string MonitoringOutputLabelsHeader = "MONITORING OUTPUT LABELS";
    private const string SerialPortLabelsHeader = "SERIAL PORT LABELS";

    private const string VideoOutputRoutingHeader = "VIDEO OUTPUT ROUTING";
    private const string VideoMonitoringOutputRoutingHeader = "VIDEO MONITORING OUTPUT ROUTING";
    private const string SerialPortRoutingHeader = "SERIAL PORT ROUTING";

    private const string VideoOutputLocksHeader = "VIDEO OUTPUT LOCKS";
    private const string MonitoringOutputLocksHeader = "MONITORING OUTPUT LOCKS";
    private const string VideoMonitoringOutputLocksHeader = "VIDEO MONITORING OUTPUT LOCKS";
    private const string SerialPortLocksHeader = "SERIAL PORT LOCKS";

    private const string VideoInputStatusHeader = "VIDEO INPUT STATUS";
    private const string VideoOutputStatusHeader = "VIDEO OUTPUT STATUS";
    private const string SerialPortStatusHeader = "SERIAL PORT STATUS";

    public ReadOnlyMemory<byte> Encode(VideohubMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var sb = new StringBuilder();

        switch (message)
        {
            case VideohubAckMessage:
                sb.Append("ACK\n\n");
                break;

            case VideohubNakMessage:
                sb.Append("NAK\n\n");
                break;

            case VideohubPingMessage:
                sb.Append("PING:\n\n");
                break;

            case VideohubProtocolPreambleMessage preamble:
                sb.Append(ProtocolPreambleHeader).Append(":\n")
                  .Append("Version: ").Append(preamble.Version).Append("\n\n");
                break;

            case VideohubEndPreludeMessage:
                sb.Append(EndPreludeHeader).Append(":\n\n");
                break;

            case VideohubConfigurationMessage config:
                sb.Append(ConfigurationHeader).Append(":\n");
                if (config.GlobalTakeMode.HasValue)
                {
                    sb.Append("Take Mode: ")
                      .Append(config.GlobalTakeMode.Value ? "true" : "false")
                      .Append('\n');
                }
                foreach (var (index, enabled) in config.OutputTakeModes.OrderBy(kvp => kvp.Key))
                {
                    sb.Append("Take Mode ")
                      .Append(index.ToString(CultureInfo.InvariantCulture))
                      .Append(": ")
                      .Append(enabled ? "true" : "false")
                      .Append('\n');
                }
                if (config.Attributes is not null)
                {
                    foreach (var (key, value) in config.Attributes)
                    {
                        if (!key.StartsWith("Take Mode", StringComparison.OrdinalIgnoreCase))
                        {
                            sb.Append(key).Append(": ").Append(value).Append('\n');
                        }
                    }
                }
                sb.Append('\n');
                break;

            case VideohubSerialDirectionsMessage serialDirections:
                sb.Append(SerialPortDirectionsHeader).Append(":\n");
                foreach (var (index, direction) in serialDirections.Directions.OrderBy(kvp => kvp.Key))
                {
                    sb.Append(index.ToString(CultureInfo.InvariantCulture))
                      .Append(' ')
                      .Append(FormatSerialDirection(direction))
                      .Append('\n');
                }
                sb.Append('\n');
                break;

            case VideohubDeviceInfoMessage info:
                sb.Append(DeviceHeader).Append(":\n");
                AppendDeviceInfoLines(sb, info);
                sb.Append('\n');
                break;

            case VideohubLabelsMessage labels:
                sb.Append(GetLabelHeader(labels.Section)).Append(":\n");
                foreach (var (index, label) in labels.Labels.OrderBy(kvp => kvp.Key))
                {
                    sb.Append(index.ToString(CultureInfo.InvariantCulture))
                      .Append(' ')
                      .Append(label)
                      .Append('\n');
                }
                sb.Append('\n');
                break;

            case VideohubRoutingMessage routing:
                sb.Append(GetRoutingHeader(routing.Section)).Append(":\n");
                foreach (var (destination, source) in routing.Routes.OrderBy(kvp => kvp.Key))
                {
                    sb.Append(destination.ToString(CultureInfo.InvariantCulture))
                      .Append(' ')
                      .Append(source.ToString(CultureInfo.InvariantCulture))
                      .Append('\n');
                }
                sb.Append('\n');
                break;

            case VideohubLocksMessage locks:
                sb.Append(GetLockHeader(locks.Section)).Append(":\n");
                foreach (var (index, state) in locks.Locks.OrderBy(kvp => kvp.Key))
                {
                    sb.Append(index.ToString(CultureInfo.InvariantCulture))
                      .Append(' ')
                      .Append(FormatLockState(state))
                      .Append('\n');
                }
                sb.Append('\n');
                break;

            case VideohubStatusMessage status:
                sb.Append(GetStatusHeader(status.Section)).Append(":\n");
                foreach (var (index, value) in status.Statuses.OrderBy(kvp => kvp.Key))
                {
                    sb.Append(index.ToString(CultureInfo.InvariantCulture))
                      .Append(' ')
                      .Append(value)
                      .Append('\n');
                }
                sb.Append('\n');
                break;

            case VideohubUnknownBlockMessage unknown:
                var trimmedHeader = unknown.Header.TrimEnd(':');
                sb.Append(trimmedHeader).Append(":\n");
                foreach (var line in unknown.Lines)
                {
                    sb.Append(line).Append('\n');
                }
                sb.Append('\n');
                break;

            default:
                throw new NotSupportedException($"Unsupported Videohub message type: {message.GetType().Name}");
        }

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    public bool TryDecode(ref ReadOnlyMemory<byte> buffer, out VideohubMessage? message)
    {
        message = null;

        var span = buffer.Span;
        if (span.IsEmpty)
        {
            return false;
        }

        var start = SkipLeadingBlankLines(span);
        if (start >= span.Length)
        {
            return false;
        }

        var remaining = span[start..];
        if (!TryFindBlockEnd(remaining, out var blockLength, out var terminatorLength))
        {
            return false;
        }

        var blockText = Encoding.UTF8.GetString(remaining[..blockLength]);
        buffer = buffer[(start + blockLength + terminatorLength)..];

        message = ParseBlock(blockText);
        return true;
    }

    private static int SkipLeadingBlankLines(ReadOnlySpan<byte> span)
    {
        var index = 0;
        while (index < span.Length)
        {
            if (span[index] == (byte)'\n')
            {
                index++;
            }
            else if (span[index] == (byte)'\r' && index + 1 < span.Length && span[index + 1] == (byte)'\n')
            {
                index += 2;
            }
            else
            {
                break;
            }
        }

        return index;
    }

    private static bool TryFindBlockEnd(ReadOnlySpan<byte> span, out int blockLength, out int terminatorLength)
    {
        for (var i = 0; i < span.Length; i++)
        {
            if (span[i] == (byte)'\n')
            {
                if (i + 1 < span.Length && span[i + 1] == (byte)'\n')
                {
                    blockLength = i;
                    terminatorLength = 2;
                    return true;
                }

                if (i + 2 < span.Length && span[i + 1] == (byte)'\r' && span[i + 2] == (byte)'\n')
                {
                    blockLength = i;
                    terminatorLength = 3;
                    return true;
                }
            }
            else if (span[i] == (byte)'\r' && i + 1 < span.Length && span[i + 1] == (byte)'\n')
            {
                if (i + 3 < span.Length && span[i + 2] == (byte)'\r' && span[i + 3] == (byte)'\n')
                {
                    blockLength = i;
                    terminatorLength = 4;
                    return true;
                }

                if (i + 2 < span.Length && span[i + 2] == (byte)'\n')
                {
                    blockLength = i;
                    terminatorLength = 3;
                    return true;
                }
            }
        }

        blockLength = 0;
        terminatorLength = 0;
        return false;
    }

    private static VideohubMessage ParseBlock(string blockText)
    {
        var rawLines = blockText.Split('\n');
        var headerLine = rawLines[0].TrimEnd('\r').Trim();

        var bodyLines = new List<string>(Math.Max(0, rawLines.Length - 1));
        for (var i = 1; i < rawLines.Length; i++)
        {
            var trimmed = rawLines[i].TrimEnd('\r').Trim();
            if (trimmed.Length > 0)
            {
                bodyLines.Add(trimmed);
            }
        }

        if (string.Equals(headerLine, "ACK", StringComparison.Ordinal))
        {
            return new VideohubAckMessage();
        }

        if (string.Equals(headerLine, "NAK", StringComparison.Ordinal))
        {
            return new VideohubNakMessage();
        }

        var header = headerLine.EndsWith(':') ? headerLine[..^1].Trim() : headerLine;

        return header switch
        {
            "PING" => new VideohubPingMessage(),
            ProtocolPreambleHeader => ParseProtocolPreamble(bodyLines),
            EndPreludeHeader => new VideohubEndPreludeMessage(),
            ConfigurationHeader => ParseConfiguration(bodyLines),
            SerialPortDirectionsHeader => ParseSerialDirections(bodyLines),
            DeviceHeader => ParseDeviceInfo(bodyLines),

            InputLabelsHeader => ParseLabels(VideohubLabelSection.Input, bodyLines),
            OutputLabelsHeader => ParseLabels(VideohubLabelSection.Output, bodyLines),
            MonitoringOutputLabelsHeader => ParseLabels(VideohubLabelSection.MonitoringOutput, bodyLines),
            SerialPortLabelsHeader => ParseLabels(VideohubLabelSection.SerialPort, bodyLines),

            VideoOutputRoutingHeader => ParseRouting(VideohubRoutingSection.VideoOutput, bodyLines),
            VideoMonitoringOutputRoutingHeader => ParseRouting(VideohubRoutingSection.VideoMonitoringOutput, bodyLines),
            SerialPortRoutingHeader => ParseRouting(VideohubRoutingSection.SerialPort, bodyLines),

            VideoOutputLocksHeader => ParseLocks(VideohubLockSection.VideoOutput, bodyLines),
            MonitoringOutputLocksHeader or VideoMonitoringOutputLocksHeader => ParseLocks(VideohubLockSection.MonitoringOutput, bodyLines),
            SerialPortLocksHeader => ParseLocks(VideohubLockSection.SerialPort, bodyLines),

            VideoInputStatusHeader => ParseStatus(VideohubStatusSection.VideoInput, bodyLines),
            VideoOutputStatusHeader => ParseStatus(VideohubStatusSection.VideoOutput, bodyLines),
            SerialPortStatusHeader => ParseStatus(VideohubStatusSection.SerialPort, bodyLines),

            _ => new VideohubUnknownBlockMessage(header, bodyLines)
        };
    }

    private static VideohubDeviceInfoMessage ParseDeviceInfo(List<string> lines)
    {
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        string? modelName = null;
        int? videoInputs = null;
        int? videoOutputs = null;
        int? monitoringOutputs = null;
        int? serialPorts = null;

        foreach (var line in lines)
        {
            var sep = line.IndexOf(": ", StringComparison.Ordinal);
            if (sep < 0)
            {
                sep = line.IndexOf(':');
                if (sep < 0)
                {
                    continue;
                }
            }

            var key = line[..sep].Trim();
            var value = line[(sep + 1)..].Trim();
            attributes[key] = value;

            switch (key)
            {
                case "Model name":
                    modelName = value;
                    break;
                case "Video inputs" when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var vin):
                    videoInputs = vin;
                    break;
                case "Video outputs" when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var vout):
                    videoOutputs = vout;
                    break;
                case "Video monitoring outputs" when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mout):
                    monitoringOutputs = mout;
                    break;
                case "Serial ports" when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ser):
                    serialPorts = ser;
                    break;
            }
        }

        return new VideohubDeviceInfoMessage(
            modelName,
            videoInputs,
            videoOutputs,
            monitoringOutputs,
            serialPorts,
            attributes);
    }

    private static VideohubLabelsMessage ParseLabels(VideohubLabelSection section, List<string> lines)
    {
        var labels = new Dictionary<int, string>();
        foreach (var line in lines)
        {
            var sep = line.IndexOf(' ');
            if (sep <= 0)
            {
                continue;
            }

            if (int.TryParse(line[..sep], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
            {
                labels[index] = line[(sep + 1)..];
            }
        }

        return new VideohubLabelsMessage(section, labels);
    }

    private static VideohubRoutingMessage ParseRouting(VideohubRoutingSection section, List<string> lines)
    {
        var routes = new Dictionary<int, int>();
        foreach (var line in lines)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var destination) &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var source))
            {
                routes[destination] = source;
            }
        }

        return new VideohubRoutingMessage(section, routes);
    }

    private static VideohubLocksMessage ParseLocks(VideohubLockSection section, List<string> lines)
    {
        var locks = new Dictionary<int, VideohubLockState>();
        foreach (var line in lines)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) &&
                TryParseLockState(parts[1], out var state))
            {
                locks[index] = state;
            }
        }

        return new VideohubLocksMessage(section, locks);
    }

    private static VideohubStatusMessage ParseStatus(VideohubStatusSection section, List<string> lines)
    {
        var statuses = new Dictionary<int, string>();
        foreach (var line in lines)
        {
            var sep = line.IndexOf(' ');
            if (sep <= 0)
            {
                continue;
            }

            if (int.TryParse(line[..sep], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
            {
                statuses[index] = line[(sep + 1)..];
            }
        }

        return new VideohubStatusMessage(section, statuses);
    }

    private static VideohubProtocolPreambleMessage ParseProtocolPreamble(List<string> lines)
    {
        var version = string.Empty;
        foreach (var line in lines)
        {
            var sep = line.IndexOf(':');
            if (sep < 0)
            {
                continue;
            }

            var key = line[..sep].Trim();
            var value = line[(sep + 1)..].Trim();
            if (string.Equals(key, "Version", StringComparison.OrdinalIgnoreCase))
            {
                version = value;
                break;
            }
        }

        return new VideohubProtocolPreambleMessage(version);
    }

    private static VideohubConfigurationMessage ParseConfiguration(List<string> lines)
    {
        bool? globalTakeMode = null;
        var outputTakeModes = new Dictionary<int, bool>();
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var line in lines)
        {
            var sep = line.IndexOf(':');
            if (sep < 0)
            {
                continue;
            }

            var key = line[..sep].Trim();
            var value = line[(sep + 1)..].Trim();
            attributes[key] = value;

            if (string.Equals(key, "Take Mode", StringComparison.OrdinalIgnoreCase))
            {
                if (bool.TryParse(value, out var parsedGlobal))
                {
                    globalTakeMode = parsedGlobal;
                }
            }
            else if (key.StartsWith("Take Mode ", StringComparison.OrdinalIgnoreCase))
            {
                var idxText = key["Take Mode ".Length..].Trim();
                if (int.TryParse(idxText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx) &&
                    bool.TryParse(value, out var parsedOutput))
                {
                    outputTakeModes[idx] = parsedOutput;
                }
            }
        }

        return new VideohubConfigurationMessage(globalTakeMode, outputTakeModes, attributes);
    }

    private static VideohubSerialDirectionsMessage ParseSerialDirections(List<string> lines)
    {
        var directions = new Dictionary<int, SerialPortDirection>();
        foreach (var line in lines)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) &&
                TryParseSerialDirection(parts[1], out var direction))
            {
                directions[index] = direction;
            }
        }

        return new VideohubSerialDirectionsMessage(directions);
    }

    private static string FormatSerialDirection(SerialPortDirection direction) => direction switch
    {
        SerialPortDirection.Control => "control",
        SerialPortDirection.Slave => "slave",
        SerialPortDirection.Auto => "auto",
        _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, null)
    };

    private static bool TryParseSerialDirection(string value, out SerialPortDirection direction)
    {
        if (string.Equals(value, "control", StringComparison.OrdinalIgnoreCase))
        {
            direction = SerialPortDirection.Control;
            return true;
        }
        if (string.Equals(value, "slave", StringComparison.OrdinalIgnoreCase))
        {
            direction = SerialPortDirection.Slave;
            return true;
        }
        if (string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase))
        {
            direction = SerialPortDirection.Auto;
            return true;
        }

        direction = default;
        return false;
    }

    private static void AppendDeviceInfoLines(StringBuilder sb, VideohubDeviceInfoMessage info)
    {
        if (info.Attributes.Count > 0)
        {
            foreach (var (key, value) in info.Attributes)
            {
                sb.Append(key).Append(": ").Append(value).Append('\n');
            }

            return;
        }

        if (info.ModelName is not null)
        {
            sb.Append("Model name: ").Append(info.ModelName).Append('\n');
        }
        if (info.VideoInputs is not null)
        {
            sb.Append("Video inputs: ").Append(info.VideoInputs.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
        if (info.VideoOutputs is not null)
        {
            sb.Append("Video outputs: ").Append(info.VideoOutputs.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
        if (info.VideoMonitoringOutputs is not null)
        {
            sb.Append("Video monitoring outputs: ").Append(info.VideoMonitoringOutputs.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
        if (info.SerialPorts is not null)
        {
            sb.Append("Serial ports: ").Append(info.SerialPorts.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
    }

    private static string GetLabelHeader(VideohubLabelSection section) => section switch
    {
        VideohubLabelSection.Input => InputLabelsHeader,
        VideohubLabelSection.Output => OutputLabelsHeader,
        VideohubLabelSection.MonitoringOutput => MonitoringOutputLabelsHeader,
        VideohubLabelSection.SerialPort => SerialPortLabelsHeader,
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, null)
    };

    private static string GetRoutingHeader(VideohubRoutingSection section) => section switch
    {
        VideohubRoutingSection.VideoOutput => VideoOutputRoutingHeader,
        VideohubRoutingSection.VideoMonitoringOutput => VideoMonitoringOutputRoutingHeader,
        VideohubRoutingSection.SerialPort => SerialPortRoutingHeader,
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, null)
    };

    private static string GetLockHeader(VideohubLockSection section) => section switch
    {
        VideohubLockSection.VideoOutput => VideoOutputLocksHeader,
        VideohubLockSection.MonitoringOutput => MonitoringOutputLocksHeader,
        VideohubLockSection.SerialPort => SerialPortLocksHeader,
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, null)
    };

    private static string GetStatusHeader(VideohubStatusSection section) => section switch
    {
        VideohubStatusSection.VideoInput => VideoInputStatusHeader,
        VideohubStatusSection.VideoOutput => VideoOutputStatusHeader,
        VideohubStatusSection.SerialPort => SerialPortStatusHeader,
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, null)
    };

    private static char FormatLockState(VideohubLockState state) => state switch
    {
        VideohubLockState.Unlocked => 'U',
        VideohubLockState.Locked => 'L',
        VideohubLockState.Owned => 'O',
        VideohubLockState.ForceUnlock => 'F',
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null)
    };

    private static bool TryParseLockState(string value, out VideohubLockState state)
    {
        switch (value)
        {
            case "U":
                state = VideohubLockState.Unlocked;
                return true;
            case "L":
                state = VideohubLockState.Locked;
                return true;
            case "O":
                state = VideohubLockState.Owned;
                return true;
            case "F":
                state = VideohubLockState.ForceUnlock;
                return true;
            default:
                state = default;
                return false;
        }
    }
}
