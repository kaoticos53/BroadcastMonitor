using System.Text;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.TslUmd;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Protocols.TslUmd;
using Broadcast.Tests.Fakes;

namespace Broadcast.Tests;

public sealed class TslUmdDriverTests
{
    [Fact]
    public void Driver_EnforcesInterfaceSegregation()
    {
        using var eventBus = new InMemoryEventBus();
        var transport = new FakeTransport();
        var device = new Device("tsl-isp", "TSL Multiviewer", "TallyDisplay", "TslUmd", "127.0.0.1:40001");
        IDeviceDriver driver = new TslUmdDriver(device, transport, eventBus);

        Assert.True(driver is ITallyDisplay);
        Assert.False(driver is IRouterControl);
        Assert.False(driver is ITelemetryProvider);
        Assert.False(driver is IAlarmSource);
    }

    [Fact]
    public async Task V31_SendUmdAndReceive_PublishesTallyChangedEvent_AndUpdatesDisplays()
    {
        using var eventBus = new InMemoryEventBus();
        await using var transport = new FakeTransport();
        var device = new Device("tsl-v31", "TSL 3.1 Display", "TallyDisplay", "TslUmd", "127.0.0.1:40001");
        await using var driver = new TslUmdDriver(
            device,
            transport,
            eventBus,
            version: TslUmdVersion.V31,
            useDleStx: false,
            defaultBrightness: 3);

        var receivedEvents = new List<TallyChangedEvent>();
        using var subCts = new CancellationTokenSource();
        var subReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = eventBus.SubscribeAsync<TallyChangedEvent>(subCts.Token);
        var readTask = Task.Run(async () =>
        {
            subReady.SetResult();
            await foreach (var evt in stream.ConfigureAwait(false))
            {
                lock (receivedEvents)
                {
                    receivedEvents.Add(evt);
                }
            }
        });
        await subReady.Task;

        await driver.StartAsync();

        var update = new UmdUpdate(Index: 3, Text: "CAM 4", LeftTally: TallyState.Off, RightTally: TallyState.Red, TextTally: TallyState.Off);
        await driver.SendUmdAsync(update);

        Assert.Single(transport.SentPayloads);
        var sent = transport.SentPayloads[0];
        Assert.Equal(18, sent.Length);
        Assert.Equal(0x83, sent[0]);
        Assert.Equal(0x31, sent[1]); // brightness 3 (0x30) | right tally bit 0
        Assert.Equal("CAM 4", Encoding.ASCII.GetString(sent, 2, 5));

        // Incoming v3.1 packet from remote peer
        var incoming = new byte[18];
        incoming[0] = 0x84; // address 4
        incoming[1] = 0x32; // brightness 3 | left tally bit 1
        Encoding.ASCII.GetBytes("GFX 1").CopyTo(incoming, 2);
        transport.EnqueueIncoming(incoming);

        await WaitForConditionAsync(() =>
        {
            lock (receivedEvents)
            {
                return receivedEvents.Count >= 2;
            }
        });

        var displays = await driver.GetDisplaysAsync();
        Assert.Equal(2, displays.Count);
        Assert.Contains(displays, d => d.Index == 3 && d.Text == "CAM 4" && d.RightTally == TallyState.Red);
        Assert.Contains(displays, d => d.Index == 4 && d.Text == "GFX 1" && d.LeftTally == TallyState.Green);

        await subCts.CancelAsync();
        await driver.StopAsync();
        try { await readTask; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task V50_TcpDleStx_SendCommandAndReceiveFragmented_PublishesTallyChangedEvent()
    {
        using var eventBus = new InMemoryEventBus();
        await using var transport = new FakeTransport();
        var device = new Device("tsl-v50", "TSL 5.0 MV", "TallyDisplay", "TslUmd", "127.0.0.1:40001");
        await using var driver = new TslUmdDriver(
            device,
            transport,
            eventBus,
            version: TslUmdVersion.V50,
            useDleStx: true,
            defaultBrightness: 3);

        var receivedEvents = new List<TallyChangedEvent>();
        using var subCts = new CancellationTokenSource();
        var stream = eventBus.SubscribeAsync<TallyChangedEvent>(subCts.Token);
        var readTask = Task.Run(async () =>
        {
            await foreach (var evt in stream.ConfigureAwait(false))
            {
                lock (receivedEvents)
                {
                    receivedEvents.Add(evt);
                }
            }
        });

        await driver.StartAsync();

        var cmd = new Command(
            Id: "cmd-1",
            DeviceId: device.Id,
            Action: "send_umd",
            Arguments: new Dictionary<string, object?>
            {
                ["index"] = 12,
                ["screen"] = 1,
                ["text"] = "SERVER A",
                ["leftTally"] = "Amber",
                ["rightTally"] = "Green",
                ["textTally"] = "Red"
            },
            CreatedAt: DateTimeOffset.UtcNow);

        var cmdResult = await driver.ExecuteCommandAsync(cmd);
        Assert.True(cmdResult.Succeeded);

        Assert.Single(transport.SentPayloads);
        Assert.Equal(0xFE, transport.SentPayloads[0][0]);
        Assert.Equal(0x02, transport.SentPayloads[0][1]);

        // Enqueue a fragmented DLE/STX v5.0 frame (split into 2 chunks)
        var codec = new TslUmdCodec(TslUmdVersion.V50);
        var wireBytes = codec.Encode(new TslUmdMessage(
            TslUmdVersion.V50,
            new UmdUpdate(Index: 20, Text: "STUDIO B", LeftTally: TallyState.Red, RightTally: TallyState.Off, TextTally: TallyState.Amber, Screen: 0xFE),
            Brightness: 2,
            UseDleStx: true)).ToArray();

        transport.EnqueueIncoming(wireBytes[..7]);
        transport.EnqueueIncoming(wireBytes[7..]);

        await WaitForConditionAsync(() =>
        {
            lock (receivedEvents)
            {
                return receivedEvents.Any(e => e.Update.Index == 20 && e.Update.Screen == 0xFE);
            }
        });

        var displays = await driver.GetDisplaysAsync();
        Assert.Contains(displays, d => d.Screen == 1 && d.Index == 12 && d.Text == "SERVER A" && d.LeftTally == TallyState.Amber);
        Assert.Contains(displays, d => d.Screen == 0xFE && d.Index == 20 && d.Text == "STUDIO B" && d.TextTally == TallyState.Amber);

        await subCts.CancelAsync();
        await driver.StopAsync();
        try { await readTask; } catch (OperationCanceledException) { }
    }

    private static async Task WaitForConditionAsync(Func<bool> predicate, int timeoutSeconds = 3)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (predicate())
            {
                return;
            }
            await Task.Delay(15);
        }

        throw new TimeoutException("Timed out waiting for expected TSL UMD event.");
    }
}
