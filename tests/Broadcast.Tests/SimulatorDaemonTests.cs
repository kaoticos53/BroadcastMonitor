using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Core;
using Broadcast.Protocols.TslUmd;
using Broadcast.Simulators;
using Broadcast.Simulators.Profiles;

namespace Broadcast.Tests;

public sealed class SimulatorDaemonTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void WireLog_CapturesEntries_WithBoundedCapacityAndMonotonicSeq()
    {
        var log = new ProtocolWireLog(capacity: 5);

        for (var i = 1; i <= 8; i++)
        {
            log.Record("RX", "127.0.0.1:50000", $"CMD {i}", $"raw-{i}", latencyMs: i * 0.5);
        }

        Assert.Equal(8, log.LatestSeq);

        var all = log.GetEntries(sinceSeq: 0, limit: 10);
        Assert.Equal(5, all.Count);
        Assert.Equal([4L, 5L, 6L, 7L, 8L], all.Select(e => e.Seq).ToArray());

        var tail = log.GetEntries(sinceSeq: 5, limit: 10);
        Assert.Equal([6L, 7L, 8L], tail.Select(e => e.Seq).ToArray());

        log.Clear();
        Assert.Empty(log.GetEntries(sinceSeq: 0, limit: 10));
        Assert.Equal(8, log.LatestSeq);
    }

    [Fact]
    public async Task Daemon_CreatesTwoVideohubs_OnDistinctLoopbackIps_WithSamePort_AndDeletesCleanly()
    {
        await using var manager = SimulatorHostManager.CreateEmpty();
        await using var control = new SimulatorControlHttpServer(manager, port: 0, IPAddress.Loopback);
        await control.StartAsync();

        var sharedPort = FindFreePort(IPAddress.Parse("127.0.10.21"), IPAddress.Parse("127.0.10.22"));

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{control.Port}") };

        var createA = await http.PostAsJsonAsync("/control/instances", new
        {
            id = "vh-a",
            protocol = "Videohub",
            bindAddress = "127.0.10.21",
            port = sharedPort,
            options = new { videoInputs = 8, videoOutputs = 8, modelName = "Videohub A" }
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createA.StatusCode);

        var createB = await http.PostAsJsonAsync("/control/instances", new
        {
            id = "vh-b",
            protocol = "Videohub",
            bindAddress = "127.0.10.22",
            port = sharedPort,
            options = new { videoInputs = 12, videoOutputs = 12, modelName = "Videohub B" }
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createB.StatusCode);

        // Duplicate bind on same IP+port with a different ID -> 409 Conflict.
        var conflict = await http.PostAsJsonAsync("/control/instances", new
        {
            id = "vh-conflict",
            protocol = "Videohub",
            bindAddress = "127.0.10.21",
            port = sharedPort,
            options = new { videoInputs = 8, videoOutputs = 8 }
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        var statusJson = await http.GetFromJsonAsync<JsonElement>("/control/status");
        Assert.Equal(JsonValueKind.Array, statusJson.ValueKind);
        var items = statusJson.EnumerateArray().ToArray();
        Assert.Equal(2, items.Length);

        var itemA = items.Single(i => i.GetProperty("id").GetString() == "vh-a");
        var itemB = items.Single(i => i.GetProperty("id").GetString() == "vh-b");
        Assert.True(itemA.GetProperty("isListening").GetBoolean());
        Assert.True(itemB.GetProperty("isListening").GetBoolean());
        Assert.Equal("127.0.10.21", itemA.GetProperty("bindAddress").GetString());
        Assert.Equal("127.0.10.22", itemB.GetProperty("bindAddress").GetString());
        Assert.Equal(sharedPort, itemA.GetProperty("port").GetInt32());
        Assert.Equal(sharedPort, itemB.GetProperty("port").GetInt32());

        var deleteA = await http.DeleteAsync("/control/instances/vh-a");
        Assert.Equal(HttpStatusCode.NoContent, deleteA.StatusCode);

        var deleteAAgain = await http.DeleteAsync("/control/instances/vh-a");
        Assert.Equal(HttpStatusCode.NotFound, deleteAAgain.StatusCode);
    }

    [Fact]
    public async Task FaultInjector_ForceNakTimeoutNoAckAndWireLog_AffectRealVideohubTraffic()
    {
        await using var manager = SimulatorHostManager.CreateEmpty();
        await using var control = new SimulatorControlHttpServer(manager, port: 0, IPAddress.Loopback);
        await control.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{control.Port}") };

        var createResp = await http.PostAsJsonAsync("/control/instances", new
        {
            id = "vh-fault",
            protocol = "Videohub",
            bindAddress = "127.0.10.23",
            port = 0,
            options = new { videoInputs = 8, videoOutputs = 8 }
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<JsonElement>();
        var simPort = created.GetProperty("port").GetInt32();

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Parse("127.0.10.23"), simPort);
        await using var stream = tcp.GetStream();

        await ReadUntilContainsAsync(stream, "END PRELUDE:\n\n", TimeSpan.FromSeconds(2));

        // Normal route command -> routing update + ACK.
        await SendAsciiAsync(stream, "VIDEO OUTPUT ROUTING:\n0 2\n\n");
        var normalReply = await ReadUntilContainsAsync(stream, "ACK\n\n", TimeSpan.FromSeconds(2));
        Assert.Contains("0 2", normalReply);

        var wire1 = await http.GetFromJsonAsync<JsonElement>("/control/instances/vh-fault/wire-log?sinceSeq=0&limit=100");
        var entries1 = wire1.GetProperty("entries").EnumerateArray().ToArray();
        Assert.Contains(entries1, e => e.GetProperty("direction").GetString() == "RX");
        Assert.Contains(entries1, e => e.GetProperty("direction").GetString() == "TX");

        // Force NAK.
        var nakResp = await http.PostAsJsonAsync("/control/faults", new
        {
            deviceId = "vh-fault",
            faultType = "force_nak",
            enabled = true
        });
        Assert.Equal(HttpStatusCode.OK, nakResp.StatusCode);

        await SendAsciiAsync(stream, "VIDEO OUTPUT ROUTING:\n0 4\n\n");
        var nakReply = await ReadUntilContainsAsync(stream, "NAK\n\n", TimeSpan.FromSeconds(2));
        Assert.Contains("NAK", nakReply);

        var wire2 = await http.GetFromJsonAsync<JsonElement>("/control/instances/vh-fault/wire-log?sinceSeq=0&limit=100");
        Assert.Contains(wire2.GetProperty("entries").EnumerateArray(), e => e.GetProperty("direction").GetString() == "FAULT");

        // Clear, then enable timeout_no_ack.
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/faults", new { deviceId = "vh-fault", faultType = "clear" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/faults", new { deviceId = "vh-fault", faultType = "timeout_no_ack", enabled = true })).StatusCode);

        await SendAsciiAsync(stream, "PING:\n\n");
        var buf = new byte[256];
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            _ = await stream.ReadAsync(buf, timeoutCts.Token);
        });

        var wire3 = await http.GetFromJsonAsync<JsonElement>("/control/instances/vh-fault/wire-log?sinceSeq=0&limit=100");
        Assert.Contains(
            wire3.GetProperty("entries").EnumerateArray(),
            e => e.GetProperty("direction").GetString() == "FAULT" &&
                 (e.GetProperty("summary").GetString() ?? string.Empty).Contains("timeout", StringComparison.OrdinalIgnoreCase));

        // Clear faults -> PING receives ACK again.
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/faults", new { deviceId = "vh-fault", faultType = "clear" })).StatusCode);
        await SendAsciiAsync(stream, "PING:\n\n");
        var pingReply = await ReadUntilContainsAsync(stream, "ACK\n\n", TimeSpan.FromSeconds(2));
        Assert.Contains("ACK", pingReply);

        // Clear wire log.
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync("/control/instances/vh-fault/wire-log")).StatusCode);
        var wireAfterClear = await http.GetFromJsonAsync<JsonElement>("/control/instances/vh-fault/wire-log?sinceSeq=0&limit=100");
        Assert.Empty(wireAfterClear.GetProperty("entries").EnumerateArray());
    }

    [Fact]
    public async Task InstanceStateAndFrontPanelActions_VideohubTslUmdHyperDeckAndNmos_WorkOverHttp()
    {
        await using var manager = SimulatorHostManager.CreateEmpty();
        await using var control = new SimulatorControlHttpServer(manager, port: 0, IPAddress.Loopback);
        await control.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{control.Port}") };

        // 1. Videohub front-panel take & external lock.
        var vhCreate = await http.PostAsJsonAsync("/control/instances", new
        {
            id = "vh-panel",
            protocol = "Videohub",
            bindAddress = "127.0.10.24",
            port = 0,
            options = new { videoInputs = 8, videoOutputs = 8 }
        });
        Assert.Equal(HttpStatusCode.Created, vhCreate.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/instances/vh-panel/action", new
        {
            action = "front_panel_take",
            destination = 1,
            source = 4
        })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/instances/vh-panel/action", new
        {
            action = "external_lock",
            destination = 2,
            locked = true
        })).StatusCode);

        var vhState = await http.GetFromJsonAsync<JsonElement>("/control/instances/vh-panel/state");
        Assert.Equal(4, vhState.GetProperty("routing").GetProperty("1").GetInt32());
        Assert.Contains(vhState.GetProperty("lockedOutputs").EnumerateArray(), x => x.GetInt32() == 2);

        // 2. TSL UMD v5.0 UDP real packet + packet_loss.
        var tslCreate = await http.PostAsJsonAsync("/control/instances", new
        {
            id = "umd-panel",
            protocol = "TslUmd",
            bindAddress = "127.0.10.25",
            port = 0,
            options = new { version = "5.0", transport = "udp" }
        });
        Assert.Equal(HttpStatusCode.Created, tslCreate.StatusCode);
        var tslPort = (await tslCreate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("port").GetInt32();

        var codec = new TslUmdCodec(TslUmdVersion.V50);
        var packet = codec.Encode(new TslUmdMessage(
            TslUmdVersion.V50,
            new UmdUpdate(Index: 3, Text: "CAM 4 LIVE", LeftTally: TallyState.Red, RightTally: TallyState.Green, TextTally: TallyState.Off, Screen: 0),
            Brightness: 3));

        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var sentBytes = await udp.SendAsync(packet, new IPEndPoint(IPAddress.Parse("127.0.10.25"), tslPort));

        string? lastUmdState = null;
        await WaitUntilAsync(async () =>
        {
            var s = await http.GetFromJsonAsync<JsonElement>("/control/instances/umd-panel/state");
            lastUmdState = s.GetRawText();
            return s.GetProperty("displays").EnumerateArray().Any(d => d.GetProperty("text").GetString() == "CAM 4 LIVE");
        }, messageProvider: () =>
        {
            var w = http.GetStringAsync("/control/instances/umd-panel/wire-log?sinceSeq=0&limit=50").GetAwaiter().GetResult();
            return $"TSL port={tslPort}, sent={sentBytes}/{packet.Length}, lastState={lastUmdState}, wire={w}";
        });

        var umdWire = await http.GetFromJsonAsync<JsonElement>("/control/instances/umd-panel/wire-log?sinceSeq=0&limit=50");
        Assert.Contains(umdWire.GetProperty("entries").EnumerateArray(), e => e.GetProperty("direction").GetString() == "RX");

        // Packet loss 100% drops next packet and records FAULT.
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/faults", new
        {
            deviceId = "umd-panel",
            faultType = "packet_loss",
            percent = 100
        })).StatusCode);

        var droppedPacket = codec.Encode(new TslUmdMessage(
            TslUmdVersion.V50,
            new UmdUpdate(Index: 3, Text: "SHOULD DROP", LeftTally: TallyState.Amber, RightTally: TallyState.Off, TextTally: TallyState.Off, Screen: 0),
            Brightness: 2));
        await udp.SendAsync(droppedPacket, new IPEndPoint(IPAddress.Parse("127.0.10.25"), tslPort));

        await WaitUntilAsync(async () =>
        {
            var w = await http.GetFromJsonAsync<JsonElement>("/control/instances/umd-panel/wire-log?sinceSeq=0&limit=50");
            return w.GetProperty("entries").EnumerateArray().Any(e => e.GetProperty("direction").GetString() == "FAULT");
        });

        var umdStateAfterDrop = await http.GetFromJsonAsync<JsonElement>("/control/instances/umd-panel/state");
        Assert.Contains(umdStateAfterDrop.GetProperty("displays").EnumerateArray(), d => d.GetProperty("text").GetString() == "CAM 4 LIVE");
        Assert.DoesNotContain(umdStateAfterDrop.GetProperty("displays").EnumerateArray(), d => d.GetProperty("text").GetString() == "SHOULD DROP");

        // 3. HyperDeck actions.
        var hdCreate = await http.PostAsJsonAsync("/control/instances", new
        {
            id = "hd-panel",
            protocol = "HyperDeck",
            bindAddress = "127.0.10.26",
            port = 0
        });
        Assert.Equal(HttpStatusCode.Created, hdCreate.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/instances/hd-panel/action", new { action = "play" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/instances/hd-panel/action", new { action = "toggle_slot_media", slotId = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/instances/hd-panel/action", new { action = "set_disk_full", slotId = 2, remainingSeconds = 0 })).StatusCode);

        var hdState = await http.GetFromJsonAsync<JsonElement>("/control/instances/hd-panel/state");
        Assert.Equal("Playing", hdState.GetProperty("status").GetString());
        var slots = hdState.GetProperty("slots").EnumerateArray().ToArray();
        Assert.Equal("empty", slots.Single(s => s.GetProperty("slotId").GetInt32() == 1).GetProperty("status").GetString());
        Assert.Equal(0, slots.Single(s => s.GetProperty("slotId").GetInt32() == 2).GetProperty("recordingTimeSeconds").GetInt32());

        // 4. NMOS dynamic sender.
        var nmosCreate = await http.PostAsJsonAsync("/control/instances", new
        {
            id = "nmos-panel",
            protocol = "Nmos",
            bindAddress = "127.0.10.27",
            port = 0,
            options = new { senderCount = 2, receiverCount = 2 }
        });
        Assert.Equal(HttpStatusCode.Created, nmosCreate.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/instances/nmos-panel/action", new
        {
            action = "add_sender",
            label = "CAM DYN"
        })).StatusCode);

        var nmosState = await http.GetFromJsonAsync<JsonElement>("/control/instances/nmos-panel/state");
        Assert.Contains(nmosState.GetProperty("senders").EnumerateArray(), s => s.GetProperty("label").GetString() == "CAM DYN");
    }

    [Fact]
    public async Task LegacyEndpoints_StatusAndFaults_RemainBackwardsCompatible()
    {
        var scenario = new SimulatorScenario(
            Id: "legacy-test",
            Name: "Legacy Test",
            Devices:
            [
                new ResolvedScenarioDevice(
                    Id: "legacy-vh",
                    Profile: new SimulatorProfile(
                        Id: "vh-prof",
                        Name: "VH",
                        Protocol: SimulatorProtocol.Videohub,
                        Videohub: new VideohubProfileOptions { VideoInputs = 4, VideoOutputs = 4 }),
                    Port: 0)
            ]);

        await using var manager = SimulatorHostManager.FromScenario(scenario, IPAddress.Loopback);
        await manager.StartAllAsync();
        await using var control = new SimulatorControlHttpServer(manager, port: 0, IPAddress.Loopback);
        await control.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{control.Port}") };

        var status = await http.GetFromJsonAsync<JsonElement>("/control/status");
        Assert.Equal(JsonValueKind.Array, status.ValueKind);
        var entry = status.EnumerateArray().Single();
        Assert.Equal("legacy-vh", entry.GetProperty("id").GetString());
        Assert.Equal("Videohub", entry.GetProperty("protocol").GetString());
        Assert.True(entry.GetProperty("port").GetInt32() > 0);
        Assert.True(entry.GetProperty("isListening").GetBoolean());
        Assert.True(entry.TryGetProperty("connectedClientCount", out _));
        Assert.True(entry.TryGetProperty("extraLatencyMs", out _));
        Assert.True(entry.TryGetProperty("summary", out _));

        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/faults", new { deviceId = "legacy-vh", faultType = "drop_connection" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/faults", new { deviceId = "legacy-vh", faultType = "resume" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/faults", new { deviceId = "legacy-vh", faultType = "latency", latencyMs = 150 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/faults", new { deviceId = "legacy-vh", faultType = "signal_loss", inputIndex = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/control/faults", new { deviceId = "legacy-vh", faultType = "clear" })).StatusCode);
    }

    private static int FindFreePort(params IPAddress[] addresses)
    {
        for (var candidate = 29990; candidate < 30100; candidate++)
        {
            var listeners = new List<TcpListener>();
            try
            {
                foreach (var addr in addresses)
                {
                    var l = new TcpListener(addr, candidate);
                    l.Start();
                    listeners.Add(l);
                }
                return candidate;
            }
            catch (SocketException)
            {
                // Try next port.
            }
            finally
            {
                foreach (var l in listeners)
                {
                    l.Stop();
                }
            }
        }

        throw new InvalidOperationException("Could not find a free port across the requested loopback addresses.");
    }

    private static Task SendAsciiAsync(NetworkStream stream, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return stream.WriteAsync(bytes, 0, bytes.Length);
    }

    private static async Task<string> ReadUntilContainsAsync(NetworkStream stream, string marker, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var buffer = new byte[4096];
        var sb = new StringBuilder();

        while (!cts.IsCancellationRequested)
        {
            var read = await stream.ReadAsync(buffer, cts.Token);
            if (read == 0)
            {
                break;
            }

            sb.Append(Encoding.UTF8.GetString(buffer, 0, read));
            if (sb.ToString().Contains(marker, StringComparison.Ordinal))
            {
                return sb.ToString();
            }
        }

        throw new TimeoutException($"Timed out waiting for '{marker}'. Received: {sb}");
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> predicate, int timeoutMs = 2000, Func<string>? messageProvider = null)
    {
        var deadline = DateTimeOffset.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await predicate())
            {
                return;
            }
            await Task.Delay(25);
        }

        Assert.Fail(messageProvider?.Invoke() ?? "Condition not met within timeout.");
    }

    [Fact]
    public async Task ControlServer_GetRoot_ReturnsHtmlLandingPageWithInstancesAndBenchLink()
    {
        await using var manager = SimulatorHostManager.CreateEmpty();
        await using var control = new SimulatorControlHttpServer(manager, port: 0, IPAddress.Loopback);
        await control.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{control.Port}") };
        var createResp = await http.PostAsJsonAsync("/control/instances", new
        {
            id = "mtx-landing-1",
            protocol = "Videohub",
            bindAddress = "127.0.10.44",
            port = 0,
            options = new { videoInputs = 8, videoOutputs = 4 }
        });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);

        var resp = await http.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("text/html", resp.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", resp.Content.Headers.ContentType?.CharSet, ignoreCase: true);

        var html = await resp.Content.ReadAsStringAsync();
        Assert.Contains("mtx-landing-1", html);
        Assert.Contains("127.0.10.44", html);
        Assert.Contains("http://localhost:5173/?view=simulators", html);
        Assert.Contains("/control/status", html);
    }
}
