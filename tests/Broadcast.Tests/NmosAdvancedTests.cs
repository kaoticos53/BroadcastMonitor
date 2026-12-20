using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Core;
using Broadcast.Drivers.Nmos;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Scheduling;
using Broadcast.Transports;

namespace Broadcast.Tests;

public sealed class NmosAdvancedTests
{
    private const string RegistryBase = "http://nmos-ws.local:8080";
    private const string DeviceId = "dev-1";
    private const string Sender1Id = "tx-1";
    private const string Sender2Id = "tx-2";
    private const string Receiver1Id = "rx-1";

    private static Device CreateDevice() =>
        new("nmos-adv-1", "NMOS Adv", "VideoRouter", "Nmos", "nmos-ws.local:8080");

    [Fact]
    public async Task DisconnectReceiverAsync_SendsIs05DisablePayload_AndRemovesCrosspoint()
    {
        string? capturedPatchBody = null;
        var inner = BuildDefaultQueryHandler();
        var handler = new FakeHttpMessageHandler(async (req, ct) =>
        {
            if (req.Method == HttpMethod.Patch && req.RequestUri!.ToString().EndsWith($"/single/receivers/{Receiver1Id}/staged", StringComparison.Ordinal))
            {
                capturedPatchBody = await req.Content!.ReadAsStringAsync(ct);
                return JsonResponse(HttpStatusCode.OK, "{\"sender_id\":null,\"master_enable\":false}");
            }

            return await inner(req, ct);
        });

        await using var transport = new HttpRestTransport(new HttpRestTransportOptions(new Uri(RegistryBase)), handler);
        using var bus = new InMemoryEventBus();
        await using var driver = new NmosRouterDriver(CreateDevice(), transport, bus, enableWebSocketSubscriptions: false);

        await driver.StartAsync();
        Assert.Single(await driver.GetCrosspointsAsync());

        await driver.DisconnectReceiverAsync(destinationIndex: 0);

        Assert.NotNull(capturedPatchBody);
        using var doc = JsonDocument.Parse(capturedPatchBody!);
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("sender_id").ValueKind);
        Assert.False(doc.RootElement.GetProperty("master_enable").GetBoolean());
        Assert.Equal("activate_immediate", doc.RootElement.GetProperty("activation").GetProperty("mode").GetString());
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("transport_file").GetProperty("data").ValueKind);
        Assert.Empty(await driver.GetCrosspointsAsync());

        // Command interface supports "disconnect".
        var cmdResult = await driver.ExecuteCommandAsync(new Command(
            "cmd-disc",
            "nmos-adv-1",
            "disconnect",
            new Dictionary<string, object?> { ["destination"] = 0 },
            DateTimeOffset.UtcNow));
        Assert.True(cmdResult.Succeeded);
    }

    [Fact]
    public async Task WebSocketSubscriptions_AppliesRealTimeGrains_ForNewSenderAndRouteChange()
    {
        var wsFactory = new FakeWebSocketClientFactory();
        var inner = BuildDefaultQueryHandler();
        var handler = new FakeHttpMessageHandler(async (req, ct) =>
        {
            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath.EndsWith("/subscriptions", StringComparison.Ordinal))
            {
                var body = await req.Content!.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(body);
                var resourcePath = doc.RootElement.GetProperty("resource_path").GetString()!;
                var subId = resourcePath.Trim('/');
                return JsonResponse(HttpStatusCode.Created,
                    $$"""{"id":"{{subId}}","ws_href":"ws://nmos-ws.local:8080/ws/{{subId}}","resource_path":"{{resourcePath}}"}""");
            }

            return await inner(req, ct);
        });

        await using var transport = new HttpRestTransport(new HttpRestTransportOptions(new Uri(RegistryBase)), handler);
        using var bus = new InMemoryEventBus();
        await using var scheduler = new PollingScheduler();
        var events = new List<IDomainEvent>();
        using var cts = new CancellationTokenSource();
        var collectTask = CollectEventsAsync(bus, events, cts.Token);

        await using var driver = new NmosRouterDriver(
            CreateDevice(),
            transport,
            bus,
            pollingScheduler: scheduler,
            webSocketClientFactory: wsFactory,
            enableWebSocketSubscriptions: true);

        await driver.StartAsync();

        Assert.True(driver.IsWebSocketActive);
        Assert.DoesNotContain($"nmos:{driver.Device.Id}", scheduler.ActiveJobs);

        // Push a new sender grain over /ws/senders.
        wsFactory.Connections["ws://nmos-ws.local:8080/ws/senders"].Push(
            $$"""
            {
              "grain_type": "event",
              "grain": {
                "type": "urn:x-nmos:format:data.event",
                "topic": "/senders/",
                "data": [
                  {
                    "path": "tx-3",
                    "post": {
                      "id": "tx-3",
                      "label": "WS CAM 3",
                      "device_id": "{{DeviceId}}",
                      "manifest_href": "{{RegistryBase}}/manifest/tx-3.sdp"
                    }
                  }
                ]
              }
            }
            """);

        await WaitUntilAsync(async () => (await driver.GetPortsAsync()).Any(p => p.Label == "WS CAM 3"));

        // Push a receiver subscription change grain over /ws/receivers.
        wsFactory.Connections["ws://nmos-ws.local:8080/ws/receivers"].Push(
            $$"""
            {
              "grain_type": "event",
              "grain": {
                "type": "urn:x-nmos:format:data.event",
                "topic": "/receivers/",
                "data": [
                  {
                    "path": "{{Receiver1Id}}",
                    "post": {
                      "id": "{{Receiver1Id}}",
                      "label": "MV 1",
                      "format": "urn:x-nmos:format:video",
                      "device_id": "{{DeviceId}}",
                      "subscription": {
                        "sender_id": "{{Sender2Id}}",
                        "active": true
                      }
                    }
                  }
                ]
              }
            }
            """);

        await WaitUntilAsync(() => Task.FromResult(events.OfType<CrosspointChangedEvent>().Any(e => e.Crosspoint.SourceIndex == 1)));
        await WaitUntilAsync(() => Task.FromResult(events.OfType<RouterInventoryChangedEvent>().Count() >= 2));

        await cts.CancelAsync();
        await IgnoreCancellationAsync(collectTask);
    }

    [Fact]
    public async Task WebSocketSubscriptions_FallsBackAutomaticallyToPolling_WhenUnsupportedOrDisconnected()
    {
        // Case 1: POST /subscriptions returns 404 -> immediate fallback to polling.
        var wsFactory = new FakeWebSocketClientFactory();
        var inner = BuildDefaultQueryHandler();
        var handler404 = new FakeHttpMessageHandler((req, ct) =>
        {
            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath.EndsWith("/subscriptions", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.NotFound, "{\"error\":\"subscriptions not supported\"}"));
            }

            return inner(req, ct);
        });

        await using (var transport = new HttpRestTransport(new HttpRestTransportOptions(new Uri(RegistryBase)), handler404))
        using (var bus = new InMemoryEventBus())
        await using (var scheduler = new PollingScheduler())
        await using (var driver = new NmosRouterDriver(
            new Device("nmos-fb-1", "NMOS 404", "VideoRouter", "Nmos", "nmos-ws.local:8080"),
            transport,
            bus,
            pollingScheduler: scheduler,
            webSocketClientFactory: wsFactory,
            pollInterval: TimeSpan.FromSeconds(30)))
        {
            await driver.StartAsync();
            Assert.False(driver.IsWebSocketActive);
            Assert.Contains("nmos:nmos-fb-1", scheduler.ActiveJobs);
        }

        // Case 2: Active WS connection drops -> automatic fallback to polling.
        var wsFactoryDrop = new FakeWebSocketClientFactory();
        var handlerOk = new FakeHttpMessageHandler(async (req, ct) =>
        {
            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath.EndsWith("/subscriptions", StringComparison.Ordinal))
            {
                var body = await req.Content!.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(body);
                var resourcePath = doc.RootElement.GetProperty("resource_path").GetString()!;
                var subId = resourcePath.Trim('/');
                return JsonResponse(HttpStatusCode.Created,
                    $$"""{"id":"{{subId}}","ws_href":"ws://nmos-ws.local:8080/ws/{{subId}}","resource_path":"{{resourcePath}}"}""");
            }

            return await inner(req, ct);
        });

        await using (var transport = new HttpRestTransport(new HttpRestTransportOptions(new Uri(RegistryBase)), handlerOk))
        using (var bus = new InMemoryEventBus())
        await using (var scheduler = new PollingScheduler())
        await using (var driver = new NmosRouterDriver(
            new Device("nmos-fb-2", "NMOS Drop", "VideoRouter", "Nmos", "nmos-ws.local:8080"),
            transport,
            bus,
            pollingScheduler: scheduler,
            webSocketClientFactory: wsFactoryDrop,
            pollInterval: TimeSpan.FromSeconds(30)))
        {
            await driver.StartAsync();
            Assert.True(driver.IsWebSocketActive);
            Assert.DoesNotContain("nmos:nmos-fb-2", scheduler.ActiveJobs);

            wsFactoryDrop.Connections["ws://nmos-ws.local:8080/ws/senders"].Complete();

            await WaitUntilAsync(() => Task.FromResult(!driver.IsWebSocketActive && scheduler.ActiveJobs.Contains("nmos:nmos-fb-2")));
        }
    }

    private static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> BuildDefaultQueryHandler() =>
        (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/nodes", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, "[{\"id\":\"node-1\",\"label\":\"Node 1\"}]"));
            }

            if (path.EndsWith("/devices", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK,
                    $$$"""[{"id":"{{{DeviceId}}}","label":"Dev 1","controls":[{"type":"urn:x-nmos:control:sr-ctrl/v1.1","href":"http://10.0.0.20:8080/x-nmos/connection/v1.1/"}]}]"""));
            }

            if (path.EndsWith("/senders", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK,
                    $$"""
                    [
                      {"id":"{{Sender1Id}}","label":"CAM 1","device_id":"{{DeviceId}}"},
                      {"id":"{{Sender2Id}}","label":"CAM 2","device_id":"{{DeviceId}}"}
                    ]
                    """));
            }

            if (path.EndsWith("/receivers", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK,
                    $$$"""
                    [
                      {"id":"{{{Receiver1Id}}}","label":"MV 1","format":"urn:x-nmos:format:video","device_id":"{{{DeviceId}}}","subscription":{"sender_id":"{{{Sender1Id}}}","active":true}}
                    ]
                    """));
            }

            return Task.FromResult(JsonResponse(HttpStatusCode.NotFound, "{}"));
        };

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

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

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(15);
        }

        Assert.True(await condition(), "Timed out waiting for expected condition.");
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

    private sealed class FakeWebSocketClientFactory : IWebSocketClientFactory
    {
        public ConcurrentDictionary<string, FakeWebSocketConnection> Connections { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<IWebSocketConnection> ConnectAsync(
            Uri uri,
            IReadOnlyDictionary<string, string>? headers = null,
            CancellationToken cancellationToken = default)
        {
            var conn = new FakeWebSocketConnection(uri);
            Connections[uri.ToString()] = conn;
            return Task.FromResult<IWebSocketConnection>(conn);
        }
    }

    private sealed class FakeWebSocketConnection(Uri uri) : IWebSocketConnection
    {
        private readonly Channel<string?> _channel = Channel.CreateUnbounded<string?>();

        public Uri Uri { get; } = uri;

        public void Push(string text) => _channel.Writer.TryWrite(text);

        public void Complete() => _channel.Writer.TryWrite(null);

        public async Task<string?> ReceiveTextAsync(CancellationToken cancellationToken = default) =>
            await _channel.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);

        public Task CloseAsync(CancellationToken cancellationToken = default)
        {
            _channel.Writer.TryComplete();
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            _channel.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }
}
