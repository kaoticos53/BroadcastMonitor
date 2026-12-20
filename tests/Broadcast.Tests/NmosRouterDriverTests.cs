using System.Net;
using System.Text;
using System.Text.Json;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Nmos;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Transports;

namespace Broadcast.Tests;

public sealed class NmosRouterDriverTests
{
    private const string RegistryBase = "http://nmos-registry.local:8080";
    private const string NodeId = "node-1";
    private const string DeviceId = "dev-1";
    private const string Sender1Id = "tx-cam-1";
    private const string Sender2Id = "tx-cam-2";
    private const string Receiver1Id = "rx-mv-1";
    private const string SampleSdp = "v=0\r\no=- 1 1 IN IP4 10.0.0.10\r\ns=CAM2\r\n";

    private static Device CreateDevice() =>
        new("nmos-1", "NMOS Registry", "VideoRouter", "Nmos", "nmos-registry.local:8080");

    [Fact]
    public async Task StartAsync_DiscoversSendersAndReceivers_AndEmitsInventoryEvent()
    {
        var handler = new FakeHttpMessageHandler(BuildDefaultHandler());
        await using var transport = new HttpRestTransport(
            new HttpRestTransportOptions(new Uri(RegistryBase)),
            handler);
        using var bus = new InMemoryEventBus();

        var events = new List<IDomainEvent>();
        using var cts = new CancellationTokenSource();
        var subTask = CollectEventsAsync(bus, events, cts.Token);

        await using var driver = new NmosRouterDriver(CreateDevice(), transport, bus);
        await driver.StartAsync();

        await WaitUntilAsync(() => events.OfType<RouterInventoryChangedEvent>().Any());

        Assert.Equal(ConnectionState.Connected, driver.ConnectionState);
        IDeviceDriver deviceDriver = driver;
        Assert.IsAssignableFrom<IRouterControl>(deviceDriver);
        Assert.False(deviceDriver is ITelemetryProvider);
        Assert.False(deviceDriver is IAlarmSource);
        Assert.False(deviceDriver is ITallyDisplay);

        var ports = await driver.GetPortsAsync();
        Assert.Equal(2, ports.Count(p => p.Direction == RouterPortDirection.Input));
        Assert.Equal(1, ports.Count(p => p.Direction == RouterPortDirection.Output));
        Assert.Contains(ports, p => p.Label == "CAM 1" && p.Direction == RouterPortDirection.Input);
        Assert.Contains(ports, p => p.Label == "CAM 2" && p.Direction == RouterPortDirection.Input);
        Assert.Contains(ports, p => p.Label == "MV PIP 1" && p.Direction == RouterPortDirection.Output && p.Level == "Video");

        var crosspoints = await driver.GetCrosspointsAsync();
        Assert.Single(crosspoints);
        Assert.Equal(0, crosspoints[0].DestinationIndex);
        Assert.Equal(0, crosspoints[0].SourceIndex);

        Assert.Contains(events.OfType<ParameterChangedEvent>(), e => e.Parameter.Id == "nmos.senders");

        await cts.CancelAsync();
        await IgnoreCancellationAsync(subTask);
    }

    [Fact]
    public async Task TakeAsync_FetchesSdpAndPatchesStagedEndpoint_AndEmitsCrosspointChanged()
    {
        HttpRequestMessage? capturedPatch = null;
        string? capturedPatchBody = null;
        var sdpRequested = false;

        var inner = BuildDefaultHandler();
        var handler = new FakeHttpMessageHandler(async (req, ct) =>
        {
            var url = req.RequestUri!.ToString();
            if (req.Method == HttpMethod.Get && url.Contains("/manifest/tx-cam-2.sdp", StringComparison.Ordinal))
            {
                sdpRequested = true;
                return TextResponse(HttpStatusCode.OK, SampleSdp, "application/sdp");
            }

            if (req.Method == HttpMethod.Patch && url.EndsWith($"/single/receivers/{Receiver1Id}/staged", StringComparison.Ordinal))
            {
                capturedPatch = req;
                capturedPatchBody = await req.Content!.ReadAsStringAsync(ct);
                return JsonResponse(HttpStatusCode.OK, """
                    {
                      "sender_id": "tx-cam-2",
                      "master_enable": true,
                      "activation": { "mode": "activate_immediate", "requested_time": null, "activation_time": "1700000020:0" },
                      "transport_file": { "data": "v=0", "type": "application/sdp" },
                      "transport_params": []
                    }
                    """);
            }

            return await inner(req, ct);
        });

        await using var transport = new HttpRestTransport(new HttpRestTransportOptions(new Uri(RegistryBase)), handler);
        using var bus = new InMemoryEventBus();

        var events = new List<IDomainEvent>();
        using var cts = new CancellationTokenSource();
        var subTask = CollectEventsAsync(bus, events, cts.Token);

        await using var driver = new NmosRouterDriver(CreateDevice(), transport, bus);
        await driver.StartAsync();

        var result = await driver.TakeAsync(destinationIndex: 0, sourceIndex: 1, level: "Video");

        Assert.True(sdpRequested);
        Assert.NotNull(capturedPatch);
        Assert.Equal("http://10.0.0.20:8080/x-nmos/connection/v1.1/single/receivers/rx-mv-1/staged", capturedPatch!.RequestUri!.ToString());

        using var doc = JsonDocument.Parse(capturedPatchBody!);
        Assert.Equal(Sender2Id, doc.RootElement.GetProperty("sender_id").GetString());
        Assert.True(doc.RootElement.GetProperty("master_enable").GetBoolean());
        Assert.Equal("activate_immediate", doc.RootElement.GetProperty("activation").GetProperty("mode").GetString());
        Assert.Equal("application/sdp", doc.RootElement.GetProperty("transport_file").GetProperty("type").GetString());
        Assert.Equal(SampleSdp, doc.RootElement.GetProperty("transport_file").GetProperty("data").GetString());

        Assert.Equal(1, result.SourceIndex);
        Assert.Equal(0, result.DestinationIndex);

        await WaitUntilAsync(() => events.OfType<CrosspointChangedEvent>().Any(e => e.Crosspoint.SourceIndex == 1));
        var latestXpts = await driver.GetCrosspointsAsync();
        Assert.Equal(1, latestXpts[0].SourceIndex);

        await cts.CancelAsync();
        await IgnoreCancellationAsync(subTask);
    }

    [Fact]
    public async Task TakeAsync_FallsBackToSenderTransportFile_WhenManifestHrefIsNull()
    {
        var fallbackRequested = false;
        var inner = BuildDefaultHandler(includeManifestForCam2: false);
        var handler = new FakeHttpMessageHandler(async (req, ct) =>
        {
            var url = req.RequestUri!.ToString();
            if (req.Method == HttpMethod.Get && url.EndsWith($"/single/senders/{Sender2Id}/transportfile", StringComparison.Ordinal))
            {
                fallbackRequested = true;
                return TextResponse(HttpStatusCode.OK, SampleSdp, "application/sdp");
            }

            if (req.Method == HttpMethod.Patch && url.EndsWith($"/single/receivers/{Receiver1Id}/staged", StringComparison.Ordinal))
            {
                return JsonResponse(HttpStatusCode.OK, """{"sender_id":"tx-cam-2","master_enable":true}""");
            }

            return await inner(req, ct);
        });

        await using var transport = new HttpRestTransport(new HttpRestTransportOptions(new Uri(RegistryBase)), handler);
        using var bus = new InMemoryEventBus();
        await using var driver = new NmosRouterDriver(CreateDevice(), transport, bus);
        await driver.StartAsync();

        var xpt = await driver.TakeAsync(0, 1);
        Assert.True(fallbackRequested);
        Assert.Equal(1, xpt.SourceIndex);
    }

    [Fact]
    public async Task TakeAsync_PatchFailure_RaisesRouteFailedAlarm_AndClearsOnRecovery()
    {
        var failPatch = true;
        var inner = BuildDefaultHandler();
        var handler = new FakeHttpMessageHandler(async (req, ct) =>
        {
            if (req.Method == HttpMethod.Patch)
            {
                return failPatch
                    ? JsonResponse(HttpStatusCode.InternalServerError, "{\"error\":\"device busy\"}")
                    : JsonResponse(HttpStatusCode.OK, "{\"sender_id\":\"tx-cam-2\",\"master_enable\":true}");
            }

            return await inner(req, ct);
        });

        await using var transport = new HttpRestTransport(new HttpRestTransportOptions(new Uri(RegistryBase)), handler);
        using var bus = new InMemoryEventBus();
        var events = new List<IDomainEvent>();
        using var cts = new CancellationTokenSource();
        var subTask = CollectEventsAsync(bus, events, cts.Token);

        await using var driver = new NmosRouterDriver(CreateDevice(), transport, bus);
        await driver.StartAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => driver.TakeAsync(0, 1));
        await WaitUntilAsync(() => events.OfType<AlarmRaisedEvent>().Any(e => e.Alarm.Code == NmosRouterDriver.RouteFailedAlarmCode));

        failPatch = false;
        await driver.TakeAsync(0, 1);
        await WaitUntilAsync(() => events.OfType<AlarmClearedEvent>().Any(e => e.Alarm.Code == NmosRouterDriver.RouteFailedAlarmCode));

        await cts.CancelAsync();
        await IgnoreCancellationAsync(subTask);
    }

    [Fact]
    public async Task RefreshInventory_RegistryFailureAndTimeout_RaisesAndClearsConnectionLostAlarm()
    {
        var mode = 0; // 0 = 503, 1 = timeout, 2 = healthy
        var inner = BuildDefaultHandler();
        var handler = new FakeHttpMessageHandler(async (req, ct) =>
        {
            if (mode == 0)
            {
                return JsonResponse(HttpStatusCode.ServiceUnavailable, "{\"error\":\"down\"}");
            }

            if (mode == 1)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }

            return await inner(req, ct);
        });

        var options = new HttpRestTransportOptions(new Uri(RegistryBase))
        {
            ReadTimeout = TimeSpan.FromMilliseconds(100)
        };
        await using var transport = new HttpRestTransport(options, handler);
        using var bus = new InMemoryEventBus();
        var events = new List<IDomainEvent>();
        using var cts = new CancellationTokenSource();
        var subTask = CollectEventsAsync(bus, events, cts.Token);

        await using var driver = new NmosRouterDriver(CreateDevice(), transport, bus);
        await driver.StartAsync();

        Assert.Equal(ConnectionState.Faulted, driver.ConnectionState);
        await WaitUntilAsync(() => events.OfType<AlarmRaisedEvent>().Any(e =>
            e.Alarm.Code == NmosRouterDriver.ConnectionLostAlarmCode && e.Alarm.Severity == AlarmSeverity.Critical));

        mode = 1;
        Assert.False(await driver.RefreshInventoryAsync());
        Assert.Equal(ConnectionState.Faulted, driver.ConnectionState);

        mode = 2;
        Assert.True(await driver.RefreshInventoryAsync());
        Assert.Equal(ConnectionState.Connected, driver.ConnectionState);
        await WaitUntilAsync(() => events.OfType<AlarmClearedEvent>().Any(e => e.Alarm.Code == NmosRouterDriver.ConnectionLostAlarmCode));

        await cts.CancelAsync();
        await IgnoreCancellationAsync(subTask);
    }

    [Fact]
    public async Task RefreshInventory_DetectsNewSenderAndExternalRouteChange_PreservingExistingIndices()
    {
        var phase = 1;
        var handler = new FakeHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/nodes", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, $"[{{\"id\":\"{NodeId}\",\"label\":\"Node 1\"}}]"));
            }

            if (path.EndsWith("/devices", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, BuildDevicesJson()));
            }

            if (path.EndsWith("/senders", StringComparison.Ordinal))
            {
                var senders = phase == 1
                    ? BuildSendersJson(includeCam3: false, includeManifestForCam2: true)
                    : BuildSendersJson(includeCam3: true, includeManifestForCam2: true);
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, senders));
            }

            if (path.EndsWith("/receivers", StringComparison.Ordinal))
            {
                var activeSender = phase == 1 ? Sender1Id : Sender2Id;
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, BuildReceiversJson(activeSender)));
            }

            return Task.FromResult(JsonResponse(HttpStatusCode.NotFound, "{}"));
        });

        await using var transport = new HttpRestTransport(new HttpRestTransportOptions(new Uri(RegistryBase)), handler);
        using var bus = new InMemoryEventBus();
        var events = new List<IDomainEvent>();
        using var cts = new CancellationTokenSource();
        var subTask = CollectEventsAsync(bus, events, cts.Token);

        await using var driver = new NmosRouterDriver(CreateDevice(), transport, bus);
        await driver.StartAsync();

        var initialPorts = await driver.GetPortsAsync();
        Assert.Equal(2, initialPorts.Count(p => p.Direction == RouterPortDirection.Input));

        phase = 2;
        Assert.True(await driver.RefreshInventoryAsync());

        var updatedPorts = await driver.GetPortsAsync();
        Assert.Equal(3, updatedPorts.Count(p => p.Direction == RouterPortDirection.Input));
        Assert.Equal(0, updatedPorts.Single(p => p.Label == "CAM 1").Index);
        Assert.Equal(1, updatedPorts.Single(p => p.Label == "CAM 2").Index);
        Assert.Equal(2, updatedPorts.Single(p => p.Label == "AAA CAM 3").Index);

        await WaitUntilAsync(() => events.OfType<CrosspointChangedEvent>().Any(e => e.Crosspoint.SourceIndex == 1));
        await WaitUntilAsync(() => events.OfType<RouterInventoryChangedEvent>().Count() >= 2);

        await cts.CancelAsync();
        await IgnoreCancellationAsync(subTask);
    }

    private static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> BuildDefaultHandler(
        bool includeManifestForCam2 = true) =>
        (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/nodes", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, $"[{{\"id\":\"{NodeId}\",\"label\":\"Node 1\"}}]"));
            }

            if (path.EndsWith("/devices", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, BuildDevicesJson()));
            }

            if (path.EndsWith("/senders", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, BuildSendersJson(includeCam3: false, includeManifestForCam2)));
            }

            if (path.EndsWith("/receivers", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, BuildReceiversJson(Sender1Id)));
            }

            if (path.Contains("/manifest/tx-cam-2.sdp", StringComparison.Ordinal))
            {
                return Task.FromResult(TextResponse(HttpStatusCode.OK, SampleSdp, "application/sdp"));
            }

            return Task.FromResult(JsonResponse(HttpStatusCode.NotFound, "{}"));
        };

    private static string BuildDevicesJson() =>
        $$"""
        [
          {
            "id": "{{DeviceId}}",
            "label": "Studio Device",
            "node_id": "{{NodeId}}",
            "controls": [
              {
                "type": "urn:x-nmos:control:sr-ctrl/v1.1",
                "href": "http://10.0.0.20:8080/x-nmos/connection/v1.1"
              }
            ]
          }
        ]
        """;

    private static string BuildSendersJson(bool includeCam3, bool includeManifestForCam2)
    {
        var manifest2 = includeManifestForCam2
            ? $"\"{RegistryBase}/manifest/tx-cam-2.sdp\""
            : "null";

        var cam3 = includeCam3
            ? $$"""
              ,{
                "id": "tx-cam-3",
                "label": "AAA CAM 3",
                "device_id": "{{DeviceId}}",
                "manifest_href": "{{RegistryBase}}/manifest/tx-cam-3.sdp"
              }
              """
            : string.Empty;

        return $$"""
        [
          {
            "id": "{{Sender1Id}}",
            "label": "CAM 1",
            "device_id": "{{DeviceId}}",
            "manifest_href": "{{RegistryBase}}/manifest/tx-cam-1.sdp"
          },
          {
            "id": "{{Sender2Id}}",
            "label": "CAM 2",
            "device_id": "{{DeviceId}}",
            "manifest_href": {{manifest2}}
          }{{cam3}}
        ]
        """;
    }

    private static string BuildReceiversJson(string activeSenderId) =>
        $$"""
        [
          {
            "id": "{{Receiver1Id}}",
            "label": "MV PIP 1",
            "format": "urn:x-nmos:format:video",
            "device_id": "{{DeviceId}}",
            "subscription": {
              "sender_id": "{{activeSenderId}}",
              "active": true
            }
          }
        ]
        """;

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage TextResponse(HttpStatusCode status, string text, string mediaType) =>
        new(status) { Content = new StringContent(text, Encoding.UTF8, mediaType) };

    private static async Task CollectEventsAsync(InMemoryEventBus bus, List<IDomainEvent> events, CancellationToken ct)
    {
        await foreach (var evt in bus.SubscribeAllAsync(ct))
        {
            lock (events)
            {
                events.Add(evt);
            }
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.True(condition(), "Timed out waiting for expected condition.");
    }

    private static async Task IgnoreCancellationAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
        }
    }

    private sealed class FakeHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}
