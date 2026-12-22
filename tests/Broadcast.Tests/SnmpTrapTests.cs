using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Snmp;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Runtime;
using Broadcast.Infrastructure.Snmp;
using Broadcast.Protocols.Snmp;
using Broadcast.Transports;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Broadcast.Tests;

public sealed class SnmpTrapTests
{
    private static string LoadProfileJson(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "profiles", fileName);
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate);
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate profiles/{fileName}.");
    }

    [Fact]
    public void SnmpTrapMapper_MapsUpsAndLinkDownTraps_SubstitutesVarbinds_ClearsMatchingAlarm_AndIgnoresUnknown()
    {
        var upsProfile = SnmpProfileParser.Parse(LoadProfileJson("ups-rfc1628.json"));
        var now = DateTimeOffset.UtcNow;

        var onBattery = SnmpTrapMapper.Map(
            upsProfile,
            "ups-1",
            "1.3.6.1.2.1.33.2.1",
            [
                new SnmpVariable("1.3.6.1.2.1.33.1.2.3.0", "Integer32", 18),
                new SnmpVariable("1.3.6.1.2.1.33.1.2.2.0", "Integer32", 45)
            ],
            now);

        Assert.True(onBattery.Matched);
        Assert.NotNull(onBattery.RaisedAlarm);
        Assert.Equal("UPS_TRAP_ON_BATTERY", onBattery.RaisedAlarm!.Code);
        Assert.Equal(AlarmSeverity.Warning, onBattery.RaisedAlarm.Severity);
        Assert.Contains("18 min remaining", onBattery.RaisedAlarm.Message);
        Assert.Contains("45s on battery", onBattery.RaisedAlarm.Message);
        Assert.Equal(2, onBattery.Parameters.Count);
        Assert.Contains(onBattery.Parameters, p => p.Id == "ups_estimated_minutes_remaining" && Equals(p.Value, 18));

        var unknown = SnmpTrapMapper.Map(upsProfile, "ups-1", "1.3.6.1.4.1.99999.1", [], now);
        Assert.False(unknown.Matched);
        Assert.Null(unknown.RaisedAlarm);
        Assert.Null(unknown.ClearedAlarmId);
    }

    [Fact]
    public void SnmpTrapMapper_HandlesIndexedVarbindSuffixes_ForPerInterfaceLinkDownAndLinkUp()
    {
        var switchProfile = SnmpProfileParser.Parse(LoadProfileJson("switch-ifmib.json"));
        var now = DateTimeOffset.UtcNow;

        var down3 = SnmpTrapMapper.Map(
            switchProfile,
            "sw-1",
            "1.3.6.1.6.3.1.1.5.3",
            [
                new SnmpVariable("1.3.6.1.2.1.2.2.1.1.3", "Integer32", 3),
                new SnmpVariable("1.3.6.1.2.1.2.2.1.7.3", "Integer32", 1),
                new SnmpVariable("1.3.6.1.2.1.2.2.1.8.3", "Integer32", 2)
            ],
            now);

        Assert.True(down3.Matched);
        Assert.Equal("sw-1:trap:LINK_DOWN:3", down3.RaisedAlarm!.Id);
        Assert.Contains("Interface 3 link down", down3.RaisedAlarm.Message);

        var up3 = SnmpTrapMapper.Map(
            switchProfile,
            "sw-1",
            "1.3.6.1.6.3.1.1.5.4",
            [
                new SnmpVariable("1.3.6.1.2.1.2.2.1.1.3", "Integer32", 3),
                new SnmpVariable("1.3.6.1.2.1.2.2.1.7.3", "Integer32", 1),
                new SnmpVariable("1.3.6.1.2.1.2.2.1.8.3", "Integer32", 1)
            ],
            now);

        Assert.True(up3.Matched);
        Assert.Equal("sw-1:trap:LINK_DOWN:3", up3.ClearedAlarmId);
    }

    [Fact]
    public async Task SnmpTrapDispatcherService_CorrelatesSourceIp_AndPublishesEventsToEventBus()
    {
        var switchProfile = SnmpProfileParser.Parse(LoadProfileJson("switch-ifmib.json"));
        using var eventBus = new InMemoryEventBus();
        var events = new List<IDomainEvent>();
        using var subCts = new CancellationTokenSource();
        var collector = Task.Run(async () =>
        {
            await foreach (var ev in eventBus.SubscribeAllAsync(subCts.Token))
            {
                lock (events)
                {
                    events.Add(ev);
                }
            }
        });

        await using var fakeSnmp = new FakeSnmpTransport();
        var device = new Device("sw-trap", "Core Switch", "NetworkSwitch", "SnmpGeneric", "10.0.10.20:161");
        await using var driver = new SnmpGenericDriver(device, fakeSnmp, switchProfile, eventBus);
        var registry = new InMemoryDeviceRegistry();
        registry.Register(driver);

        await using var receiver = new FakeSnmpTrapReceiver();
        var dispatcher = new SnmpTrapDispatcherService(receiver, registry, NullLogger<SnmpTrapDispatcherService>.Instance);
        await dispatcher.StartAsync(CancellationToken.None);

        var now = DateTimeOffset.UtcNow;
        // Unknown IP -> ignored.
        receiver.Push(new RawSnmpTrapMessage("10.0.99.99", 55000, "public", "1.3.6.1.6.3.1.1.5.3", 100,
            [new SnmpVariable("1.3.6.1.2.1.2.2.1.1.7", "Integer32", 7)], now));

        // Matching IP -> raises alarm.
        receiver.Push(new RawSnmpTrapMessage("10.0.10.20", 55001, "public", "1.3.6.1.6.3.1.1.5.3", 200,
            [
                new SnmpVariable("1.3.6.1.2.1.2.2.1.1.7", "Integer32", 7),
                new SnmpVariable("1.3.6.1.2.1.2.2.1.7.7", "Integer32", 1),
                new SnmpVariable("1.3.6.1.2.1.2.2.1.8.7", "Integer32", 2)
            ], now));

        // Matching clear trap -> clears alarm.
        receiver.Push(new RawSnmpTrapMessage("10.0.10.20", 55002, "public", "1.3.6.1.6.3.1.1.5.4", 300,
            [
                new SnmpVariable("1.3.6.1.2.1.2.2.1.1.7", "Integer32", 7),
                new SnmpVariable("1.3.6.1.2.1.2.2.1.7.7", "Integer32", 1),
                new SnmpVariable("1.3.6.1.2.1.2.2.1.8.7", "Integer32", 1)
            ], now.AddSeconds(1)));

        await WaitUntilAsync(() =>
        {
            lock (events)
            {
                return events.OfType<AlarmRaisedEvent>().Any(e => e.Alarm.Id == "sw-trap:trap:LINK_DOWN:7") &&
                       events.OfType<AlarmClearedEvent>().Any(e => e.Alarm.Id == "sw-trap:trap:LINK_DOWN:7");
            }
        }, TimeSpan.FromSeconds(3));

        await dispatcher.StopAsync(CancellationToken.None);
        await subCts.CancelAsync();
        try { await collector; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task SnmpTrapTransport_ReceivesRealUdpSnmpV2cTrap_OnEphemeralPort()
    {
        await using var receiver = new SnmpTrapTransport(new SnmpTrapTransportOptions(Port: 0, BindAddress: "127.0.0.1"));
        Assert.True(receiver.BoundPort > 0);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var readTask = Task.Run(async () =>
        {
            await foreach (var trap in receiver.ReceiveAllAsync(cts.Token))
            {
                return trap;
            }

            return null;
        }, cts.Token);

        await Task.Delay(50, cts.Token);

        var message = new TrapV2Message(
            requestId: 1,
            version: VersionCode.V2,
            community: new OctetString("public"),
            enterprise: new ObjectIdentifier("1.3.6.1.2.1.33.2.1"),
            time: 12345,
            variables:
            [
                new Variable(new ObjectIdentifier("1.3.6.1.2.1.33.1.2.3.0"), new Integer32(15))
            ]);

        using var sender = new UdpClient();
        var bytes = message.ToBytes();
        await sender.SendAsync(bytes, new IPEndPoint(IPAddress.Loopback, receiver.BoundPort), cts.Token);

        var received = await readTask;
        Assert.NotNull(received);
        Assert.Equal("public", received!.Community);
        Assert.Equal("1.3.6.1.2.1.33.2.1", received.TrapOid);
        Assert.Contains(received.Variables, v => v.Oid == "1.3.6.1.2.1.33.1.2.3.0" && Equals(v.Value, 15));
    }

    [Fact]
    public void SnmpProfileParser_RejectsInvalidTrapOidSyntax()
    {
        var invalidJson = """
        {
          "profileId": "bad-trap",
          "name": "Bad Trap",
          "deviceType": "Switch",
          "version": "v2c",
          "pollIntervalSeconds": 10,
          "traps": [
            {
              "trapOid": "not-an-oid",
              "alarmCode": "BAD",
              "severity": "warning",
              "messageTemplate": "Bad trap"
            }
          ]
        }
        """;

        Assert.Throws<FormatException>(() => SnmpProfileParser.Parse(invalidJson));
    }

    private sealed class FakeSnmpTrapReceiver : ISnmpTrapReceiver
    {
        private readonly Channel<RawSnmpTrapMessage> _channel = Channel.CreateUnbounded<RawSnmpTrapMessage>();
        public int BoundPort => 162;
        public void Push(RawSnmpTrapMessage message) => _channel.Writer.TryWrite(message);

        public async IAsyncEnumerable<RawSnmpTrapMessage> ReceiveAllAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var item in _channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return item;
            }
        }

        public ValueTask DisposeAsync()
        {
            _channel.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeSnmpTransport : ISnmpTransport
    {
        public ConnectionState State => ConnectionState.Connected;
        public event EventHandler<ConnectionState>? StateChanged { add { } remove { } }
        public Task ConnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);
        public Task<IReadOnlyList<SnmpVariable>> GetAsync(IReadOnlyList<string> oids, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SnmpVariable>>(Array.Empty<SnmpVariable>());
        public Task<IReadOnlyList<SnmpVariable>> WalkAsync(string rootOid, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SnmpVariable>>(Array.Empty<SnmpVariable>());
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (predicate())
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.True(predicate(), $"Condition not met within {timeout}.");
    }
}
