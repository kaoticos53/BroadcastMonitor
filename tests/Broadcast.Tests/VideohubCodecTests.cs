using System.Text;
using Broadcast.Protocols.Videohub;

namespace Broadcast.Tests;

public sealed class VideohubCodecTests
{
    private readonly VideohubCodec _codec = new();

    [Fact]
    public void TryDecode_ParsesInitialMultiBlockDump()
    {
        const string dump =
            "PROTOCOL PREAMBLE:\n" +
            "Version: 2.3\n\n" +
            "VIDEOHUB DEVICE:\n" +
            "Device present: true\n" +
            "Model name: Smart Videohub 20x20\n" +
            "Video inputs: 20\n" +
            "Video outputs: 20\n" +
            "Video monitoring outputs: 2\n" +
            "Serial ports: 1\n\n" +
            "INPUT LABELS:\n" +
            "0 Cam 1\n" +
            "1 Cam 2 Main\n\n" +
            "OUTPUT LABELS:\n" +
            "0 Program\n\n" +
            "MONITORING OUTPUT LABELS:\n" +
            "0 Multiview 1\n\n" +
            "VIDEO OUTPUT ROUTING:\n" +
            "0 1\n" +
            "1 0\n\n" +
            "VIDEO OUTPUT LOCKS:\n" +
            "0 U\n" +
            "1 O\n" +
            "2 L\n\n" +
            "VIDEO INPUT STATUS:\n" +
            "0 BNC\n" +
            "1 Optical\n\n" +
            "END PRELUDE:\n\n";

        ReadOnlyMemory<byte> buffer = Encoding.UTF8.GetBytes(dump);
        var messages = new List<VideohubMessage>();

        while (_codec.TryDecode(ref buffer, out var message))
        {
            Assert.NotNull(message);
            messages.Add(message!);
        }

        Assert.True(buffer.IsEmpty);
        Assert.Equal(9, messages.Count);

        var preamble = Assert.IsType<VideohubUnknownBlockMessage>(messages[0]);
        Assert.Equal("PROTOCOL PREAMBLE", preamble.Header);
        Assert.Equal(["Version: 2.3"], preamble.Lines);

        var device = Assert.IsType<VideohubDeviceInfoMessage>(messages[1]);
        Assert.Equal("Smart Videohub 20x20", device.ModelName);
        Assert.Equal(20, device.VideoInputs);
        Assert.Equal(20, device.VideoOutputs);
        Assert.Equal(2, device.VideoMonitoringOutputs);
        Assert.Equal(1, device.SerialPorts);

        var inputLabels = Assert.IsType<VideohubLabelsMessage>(messages[2]);
        Assert.Equal(VideohubLabelSection.Input, inputLabels.Section);
        Assert.Equal("Cam 1", inputLabels.Labels[0]);
        Assert.Equal("Cam 2 Main", inputLabels.Labels[1]);

        var outputLabels = Assert.IsType<VideohubLabelsMessage>(messages[3]);
        Assert.Equal(VideohubLabelSection.Output, outputLabels.Section);
        Assert.Equal("Program", outputLabels.Labels[0]);

        var monitoringLabels = Assert.IsType<VideohubLabelsMessage>(messages[4]);
        Assert.Equal(VideohubLabelSection.MonitoringOutput, monitoringLabels.Section);
        Assert.Equal("Multiview 1", monitoringLabels.Labels[0]);

        var routing = Assert.IsType<VideohubRoutingMessage>(messages[5]);
        Assert.Equal(VideohubRoutingSection.VideoOutput, routing.Section);
        Assert.Equal(1, routing.Routes[0]);
        Assert.Equal(0, routing.Routes[1]);

        var locks = Assert.IsType<VideohubLocksMessage>(messages[6]);
        Assert.Equal(VideohubLockSection.VideoOutput, locks.Section);
        Assert.Equal(VideohubLockState.Unlocked, locks.Locks[0]);
        Assert.Equal(VideohubLockState.Owned, locks.Locks[1]);
        Assert.Equal(VideohubLockState.Locked, locks.Locks[2]);

        var status = Assert.IsType<VideohubStatusMessage>(messages[7]);
        Assert.Equal(VideohubStatusSection.VideoInput, status.Section);
        Assert.Equal("BNC", status.Statuses[0]);
        Assert.Equal("Optical", status.Statuses[1]);

        var endPrelude = Assert.IsType<VideohubUnknownBlockMessage>(messages[8]);
        Assert.Equal("END PRELUDE", endPrelude.Header);
    }

    [Fact]
    public void TryDecode_HandlesFragmentedChunks_WithoutLosingData()
    {
        var fullBytes = Encoding.UTF8.GetBytes("VIDEO OUTPUT ROUTING:\n3 7\n\nACK\n\n");

        var splitPoint = 14;
        ReadOnlyMemory<byte> partial = fullBytes.AsMemory(0, splitPoint);
        Assert.False(_codec.TryDecode(ref partial, out var message));
        Assert.Null(message);
        Assert.Equal(splitPoint, partial.Length);

        var combined = new byte[fullBytes.Length];
        partial.CopyTo(combined);
        fullBytes.AsMemory(splitPoint).CopyTo(combined.AsMemory(splitPoint));

        ReadOnlyMemory<byte> complete = combined;
        Assert.True(_codec.TryDecode(ref complete, out var routingMsg));
        var routing = Assert.IsType<VideohubRoutingMessage>(routingMsg);
        Assert.Equal(7, routing.Routes[3]);

        Assert.True(_codec.TryDecode(ref complete, out var ackMsg));
        Assert.IsType<VideohubAckMessage>(ackMsg);
        Assert.True(complete.IsEmpty);
    }

    [Fact]
    public void TryDecode_SupportsAckNakAndCrLf()
    {
        ReadOnlyMemory<byte> buffer = Encoding.UTF8.GetBytes("ACK\r\n\r\nNAK\r\n\r\n");

        Assert.True(_codec.TryDecode(ref buffer, out var first));
        Assert.IsType<VideohubAckMessage>(first);

        Assert.True(_codec.TryDecode(ref buffer, out var second));
        Assert.IsType<VideohubNakMessage>(second);

        Assert.True(buffer.IsEmpty);
    }

    [Fact]
    public void Encode_RoundTripsCommands_Accurately()
    {
        var messages = new VideohubMessage[]
        {
            new VideohubPingMessage(),
            new VideohubRoutingMessage(
                VideohubRoutingSection.VideoOutput,
                new Dictionary<int, int> { [0] = 2, [4] = 1 }),
            new VideohubRoutingMessage(
                VideohubRoutingSection.VideoMonitoringOutput,
                new Dictionary<int, int> { [1] = 3 }),
            new VideohubRoutingMessage(
                VideohubRoutingSection.SerialPort,
                new Dictionary<int, int> { [0] = 1 }),
            new VideohubLabelsMessage(
                VideohubLabelSection.Input,
                new Dictionary<int, string> { [0] = "Studio A" }),
            new VideohubLocksMessage(
                VideohubLockSection.VideoOutput,
                new Dictionary<int, VideohubLockState>
                {
                    [0] = VideohubLockState.Unlocked,
                    [1] = VideohubLockState.Owned,
                    [2] = VideohubLockState.ForceUnlock
                })
        };

        var stream = new MemoryStream();
        foreach (var msg in messages)
        {
            var encoded = _codec.Encode(msg);
            stream.Write(encoded.Span);
        }

        ReadOnlyMemory<byte> buffer = stream.ToArray();
        var decoded = new List<VideohubMessage>();
        while (_codec.TryDecode(ref buffer, out var msg))
        {
            decoded.Add(msg!);
        }

        Assert.True(buffer.IsEmpty);
        Assert.Equal(messages.Length, decoded.Count);
        Assert.IsType<VideohubPingMessage>(decoded[0]);

        var videoRoute = Assert.IsType<VideohubRoutingMessage>(decoded[1]);
        Assert.Equal(VideohubRoutingSection.VideoOutput, videoRoute.Section);
        Assert.Equal(2, videoRoute.Routes[0]);
        Assert.Equal(1, videoRoute.Routes[4]);

        var monRoute = Assert.IsType<VideohubRoutingMessage>(decoded[2]);
        Assert.Equal(VideohubRoutingSection.VideoMonitoringOutput, monRoute.Section);
        Assert.Equal(3, monRoute.Routes[1]);

        var serialRoute = Assert.IsType<VideohubRoutingMessage>(decoded[3]);
        Assert.Equal(VideohubRoutingSection.SerialPort, serialRoute.Section);
        Assert.Equal(1, serialRoute.Routes[0]);

        var labels = Assert.IsType<VideohubLabelsMessage>(decoded[4]);
        Assert.Equal("Studio A", labels.Labels[0]);

        var locks = Assert.IsType<VideohubLocksMessage>(decoded[5]);
        Assert.Equal(VideohubLockState.Unlocked, locks.Locks[0]);
        Assert.Equal(VideohubLockState.Owned, locks.Locks[1]);
        Assert.Equal(VideohubLockState.ForceUnlock, locks.Locks[2]);
    }

    [Fact]
    public void TryDecode_ParsesVideoMonitoringLocksAndOutputSerialStatuses()
    {
        const string payload =
            "VIDEO MONITORING OUTPUT LOCKS:\n" +
            "0 L\n" +
            "1 U\n\n" +
            "VIDEO OUTPUT STATUS:\n" +
            "0 BNC\n" +
            "1 None\n\n" +
            "SERIAL PORT STATUS:\n" +
            "0 RS422\n" +
            "1 None\n\n";

        ReadOnlyMemory<byte> buffer = Encoding.UTF8.GetBytes(payload);
        var messages = new List<VideohubMessage>();

        while (_codec.TryDecode(ref buffer, out var msg))
        {
            messages.Add(msg!);
        }

        Assert.True(buffer.IsEmpty);
        Assert.Equal(3, messages.Count);

        var monLocks = Assert.IsType<VideohubLocksMessage>(messages[0]);
        Assert.Equal(VideohubLockSection.MonitoringOutput, monLocks.Section);
        Assert.Equal(VideohubLockState.Locked, monLocks.Locks[0]);
        Assert.Equal(VideohubLockState.Unlocked, monLocks.Locks[1]);

        var outputStatus = Assert.IsType<VideohubStatusMessage>(messages[1]);
        Assert.Equal(VideohubStatusSection.VideoOutput, outputStatus.Section);
        Assert.Equal("BNC", outputStatus.Statuses[0]);
        Assert.Equal("None", outputStatus.Statuses[1]);

        var serialStatus = Assert.IsType<VideohubStatusMessage>(messages[2]);
        Assert.Equal(VideohubStatusSection.SerialPort, serialStatus.Section);
        Assert.Equal("RS422", serialStatus.Statuses[0]);
        Assert.Equal("None", serialStatus.Statuses[1]);
    }

    [Fact]
    public void TryDecode_HandlesByteByByteFragmentation_AcrossMultipleBlocks()
    {
        var raw = Encoding.UTF8.GetBytes(
            "VIDEOHUB DEVICE:\n" +
            "Model name: Smart Videohub 12x12\n\n" +
            "VIDEO OUTPUT ROUTING:\n" +
            "2 5\n\n" +
            "ACK\n\n");

        var accumulator = new List<byte>();
        var decoded = new List<VideohubMessage>();

        foreach (var b in raw)
        {
            accumulator.Add(b);
            ReadOnlyMemory<byte> slice = accumulator.ToArray();

            while (_codec.TryDecode(ref slice, out var msg))
            {
                decoded.Add(msg!);
            }

            accumulator.Clear();
            accumulator.AddRange(slice.ToArray());
        }

        Assert.Empty(accumulator);
        Assert.Equal(3, decoded.Count);
        Assert.Equal("Smart Videohub 12x12", Assert.IsType<VideohubDeviceInfoMessage>(decoded[0]).ModelName);
        Assert.Equal(5, Assert.IsType<VideohubRoutingMessage>(decoded[1]).Routes[2]);
        Assert.IsType<VideohubAckMessage>(decoded[2]);
    }
}
