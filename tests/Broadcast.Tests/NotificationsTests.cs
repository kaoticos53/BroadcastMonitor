using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Notifications;
using Broadcast.Infrastructure.Persistence;
using Broadcast.Infrastructure.Runtime;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Broadcast.Tests;

public sealed class NotificationsTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void AlarmCorrelationPolicy_SuppressesDownstreamAlarms_WhenRootUpsHasCriticalAlarm()
    {
        var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        var topology = new TopologyLayout(
            Nodes:
            [
                new("ups-1", 0, 0),
                new("router-1", 200, 0),
                new("mv-1", 400, 0)
            ],
            Edges:
            [
                new("e1", "ups-1", "router-1", SignalType: SignalType.Power),
                new("e2", "router-1", "mv-1", SignalType: SignalType.Sdi)
            ],
            UpdatedAt: now);

        var upsAlarm = Alarm.Raise("a-ups", "ups-1", "UPS_FAIL", AlarmSeverity.Critical, "UPS power lost", now);
        var routerAlarm = Alarm.Raise("a-rtr", "router-1", "CONNECTION_LOST", AlarmSeverity.Critical, "Router lost", now);
        var mvAlarm = Alarm.Raise("a-mv", "mv-1", "SIGNAL_LOS", AlarmSeverity.Critical, "MV lost signal", now);

        var states = new Dictionary<string, SignalDeviceState>
        {
            ["ups-1"] = new("ups-1", ConnectionState.Connected, [upsAlarm], []),
            ["router-1"] = new("router-1", ConnectionState.Faulted, [routerAlarm], []),
            ["mv-1"] = new("mv-1", ConnectionState.Connected, [mvAlarm], [])
        };

        var channelSuppress = new NotificationChannelConfig(
            "ch-1", "MCR Slack", NotificationChannelKind.Slack,
            "https://hooks.slack.com/services/T1/B2/SECRET", null,
            AlarmSeverity.Warning, SuppressDownstream: true, CooldownSeconds: 30, Enabled: true, now);

        var channelNoSuppress = channelSuppress with { SuppressDownstream = false };
        var emptySent = new Dictionary<string, DateTimeOffset>();

        var upsDecision = AlarmCorrelationPolicy.Evaluate(channelSuppress, upsAlarm, topology, states, emptySent, now);
        Assert.Equal(NotificationDecisionKind.Send, upsDecision.Decision);

        var routerDecision = AlarmCorrelationPolicy.Evaluate(channelSuppress, routerAlarm, topology, states, emptySent, now);
        Assert.Equal(NotificationDecisionKind.SuppressedByDownstreamCorrelation, routerDecision.Decision);
        Assert.Contains("ups-1", routerDecision.RootCauseDeviceIds);

        var mvDecision = AlarmCorrelationPolicy.Evaluate(channelSuppress, mvAlarm, topology, states, emptySent, now);
        Assert.Equal(NotificationDecisionKind.SuppressedByDownstreamCorrelation, mvDecision.Decision);
        Assert.Contains("ups-1", mvDecision.RootCauseDeviceIds);

        var unsuppressed = AlarmCorrelationPolicy.Evaluate(channelNoSuppress, routerAlarm, topology, states, emptySent, now);
        Assert.Equal(NotificationDecisionKind.Send, unsuppressed.Decision);
    }

    [Fact]
    public void AlarmCorrelationPolicy_AntiFlappingCooldown_AndSeverityRanking()
    {
        var t0 = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        var channel = new NotificationChannelConfig(
            "ch-flap", "OnCall", NotificationChannelKind.WebhookGeneric,
            "https://example.com/hook", null,
            AlarmSeverity.Critical, SuppressDownstream: false, CooldownSeconds: 30, Enabled: true, t0);

        // Verify explicit severity rank (Unknown must NOT exceed Critical).
        var warnAlarm = Alarm.Raise("w1", "dev-1", "WARN", AlarmSeverity.Warning, "Warn", t0);
        var unkAlarm = Alarm.Raise("u1", "dev-1", "UNK", AlarmSeverity.Unknown, "Unknown", t0);
        var critAlarm = Alarm.Raise("c1", "dev-1", "FLAP", AlarmSeverity.Critical, "Critical", t0);
        var sentMap = new Dictionary<string, DateTimeOffset>();

        Assert.Equal(NotificationDecisionKind.SuppressedBySeverity,
            AlarmCorrelationPolicy.Evaluate(channel, warnAlarm, null, null, sentMap, t0).Decision);
        Assert.Equal(NotificationDecisionKind.SuppressedBySeverity,
            AlarmCorrelationPolicy.Evaluate(channel, unkAlarm, null, null, sentMap, t0).Decision);

        var sendCount = 0;
        var key = AlarmCorrelationPolicy.BuildCooldownKey(channel.Id, critAlarm.DeviceId, critAlarm.Code);
        for (var i = 0; i < 5; i++)
        {
            var now = t0.AddSeconds(i * 2);
            var decision = AlarmCorrelationPolicy.Evaluate(channel, critAlarm, null, null, sentMap, now);
            if (decision.Decision == NotificationDecisionKind.Send)
            {
                sendCount++;
                sentMap[key] = now;
            }
        }

        Assert.Equal(1, sendCount);

        // After 31 seconds cooldown expires -> Send again.
        var afterCooldown = AlarmCorrelationPolicy.Evaluate(channel, critAlarm, null, null, sentMap, t0.AddSeconds(31));
        Assert.Equal(NotificationDecisionKind.Send, afterCooldown.Decision);
    }

    [Fact]
    public void NotificationPayloadFormatter_ProducesValidJsonForAllWebhookKinds_AndRfc5424Syslog()
    {
        var now = new DateTimeOffset(2026, 12, 22, 12, 30, 0, TimeSpan.Zero);
        var msg = new NotificationMessage("AlarmRaised", "router-1", "a1", "CONNECTION_LOST", AlarmSeverity.Critical, "Lost TCP link", now);

        using var genericDoc = JsonDocument.Parse(NotificationPayloadFormatter.FormatHttpPayload(NotificationChannelKind.WebhookGeneric, msg));
        Assert.Equal("CONNECTION_LOST", genericDoc.RootElement.GetProperty("alarmCode").GetString());

        using var slackDoc = JsonDocument.Parse(NotificationPayloadFormatter.FormatHttpPayload(NotificationChannelKind.Slack, msg));
        Assert.True(slackDoc.RootElement.TryGetProperty("blocks", out _));
        Assert.Contains("CONNECTION_LOST", slackDoc.RootElement.GetProperty("text").GetString());

        using var teamsDoc = JsonDocument.Parse(NotificationPayloadFormatter.FormatHttpPayload(NotificationChannelKind.Teams, msg));
        Assert.Equal("MessageCard", teamsDoc.RootElement.GetProperty("@type").GetString());

        using var discordDoc = JsonDocument.Parse(NotificationPayloadFormatter.FormatHttpPayload(NotificationChannelKind.Discord, msg));
        Assert.True(discordDoc.RootElement.TryGetProperty("embeds", out _));

        var syslog = NotificationPayloadFormatter.FormatSyslogRfc5424(msg);
        // local0 (16) * 8 + Critical (2) = 130
        Assert.StartsWith("<130>1 ", syslog);
        Assert.Contains("BroadcastMonitor", syslog);
        Assert.Contains("CONNECTION_LOST", syslog);
        Assert.Contains("deviceId=\"router-1\"", syslog);
    }

    [Fact]
    public void NotificationSecretMasker_MasksWebhookTokensAndQuerySecrets()
    {
        var slack = NotificationSecretMasker.MaskTarget(NotificationChannelKind.Slack, "https://hooks.slack.com/services/T111/B222/SUPERSECRET");
        Assert.DoesNotContain("SUPERSECRET", slack);
        Assert.Contains("***", slack);

        var discord = NotificationSecretMasker.MaskTarget(NotificationChannelKind.Discord, "https://discord.com/api/webhooks/999/MYTOKEN");
        Assert.DoesNotContain("MYTOKEN", discord);
        Assert.Contains("***", discord);

        var generic = NotificationSecretMasker.MaskTarget(NotificationChannelKind.WebhookGeneric, "https://hooks.example.com/notify?token=abc123");
        Assert.DoesNotContain("abc123", generic);
        Assert.Contains("[REDACTED]", generic);

        var syslog = NotificationSecretMasker.MaskTarget(NotificationChannelKind.SyslogUdp, "syslog.internal.local");
        Assert.Equal("syslog.internal.local", syslog);
    }

    [Fact]
    public async Task NotificationDispatcherService_SuppressesDownstream_ThrottlesFlapping_AndSendsTest()
    {
        var connStr = $"Data Source=notif_disp_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connStr);
        await keepAlive.OpenAsync();

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(connStr));
        services.AddScoped<INotificationChannelRepository, SqliteNotificationChannelRepository>();
        services.AddScoped<ITopologyRepository, SqliteTopologyRepository>();
        using var provider = services.BuildServiceProvider();

        var clock = new TestTimeProvider(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();

            var repo = scope.ServiceProvider.GetRequiredService<INotificationChannelRepository>();
            await repo.UpsertAsync(new NotificationChannelConfig(
                "ch1", "Ops", NotificationChannelKind.Slack, "https://hooks.slack.com/services/T1/B2/SEC",
                null, AlarmSeverity.Warning, SuppressDownstream: true, CooldownSeconds: 30, Enabled: true, clock.GetUtcNow()));

            var topoRepo = scope.ServiceProvider.GetRequiredService<ITopologyRepository>();
            await topoRepo.SaveAsync(new TopologyLayout(
                [new("ups-1", 0, 0), new("rtr-1", 100, 0)],
                [new("e1", "ups-1", "rtr-1", SignalType: SignalType.Power)],
                clock.GetUtcNow(), "default", "Default"));
        }

        using var eventBus = new InMemoryEventBus();
        var registry = new InMemoryDeviceRegistry();
        var stateStore = new InMemoryMonitoringStateStore();
        var fakeSender = new RecordingNotificationSender();

        var dispatcher = new NotificationDispatcherService(
            eventBus,
            provider.GetRequiredService<IServiceScopeFactory>(),
            registry,
            stateStore,
            fakeSender,
            clock,
            NullLogger<NotificationDispatcherService>.Instance);

        await dispatcher.StartAsync(CancellationToken.None);

        var t0 = clock.GetUtcNow();
        await eventBus.PublishAsync(new AlarmRaisedEvent("ups-1", Alarm.Raise("a1", "ups-1", "UPS_DOWN", AlarmSeverity.Critical, "Power lost", t0), t0));
        await WaitUntilAsync(() => fakeSender.Sent.Count == 1, TimeSpan.FromSeconds(3));

        // Downstream alarm on rtr-1 should be suppressed by correlation.
        await eventBus.PublishAsync(new AlarmRaisedEvent("rtr-1", Alarm.Raise("a2", "rtr-1", "LOS", AlarmSeverity.Critical, "Router down", t0), t0));
        // Duplicate alarm on ups-1 within 30s cooldown should be suppressed.
        await eventBus.PublishAsync(new AlarmRaisedEvent("ups-1", Alarm.Raise("a3", "ups-1", "UPS_DOWN", AlarmSeverity.Critical, "Power still lost", t0.AddSeconds(5)), t0.AddSeconds(5)));

        await Task.Delay(150);
        Assert.Single(fakeSender.Sent);

        // Send test bypasses alarm correlation.
        var testResult = await dispatcher.SendTestAsync("ch1");
        Assert.True(testResult.Succeeded);
        Assert.Equal(2, fakeSender.Sent.Count);
        Assert.True(fakeSender.Sent[1].Message.IsTest);

        await dispatcher.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task NotificationsApi_EnforcesAdminRbac_MasksSecrets_PreservesSecretOnUpdate_AndAudits()
    {
        var fakeSender = new RecordingNotificationSender();
        await using var baseFactory = new AuthEnabledApiFactory();
        await baseFactory.InitializeAsync();
        await using var factory = baseFactory.WithWebHostBuilder(b =>
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<INotificationSender>();
                s.AddSingleton<INotificationSender>(fakeSender);
            }));
        using var client = factory.CreateClient();

        var viewerToken = await LoginAsync(client, "viewer", "viewer-pass");
        var opToken = await LoginAsync(client, "op", "op-pass");
        var adminToken = await LoginAsync(client, "admin", "admin-pass");

        // Viewer and Operator are forbidden.
        SetBearer(client, viewerToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/notifications/channels")).StatusCode);
        SetBearer(client, opToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/notifications/channels",
            new UpsertNotificationChannelRequest("c", "N", NotificationChannelKind.Slack, "https://hooks.slack.com/services/T/B/S"), JsonOptions)).StatusCode);

        // Admin creates channel -> secret is masked in response and GET.
        const string secretUrl = "https://hooks.slack.com/services/T111/B222/SECRET_TOKEN";
        SetBearer(client, adminToken);
        var createResp = await client.PostAsJsonAsync("/api/notifications/channels",
            new UpsertNotificationChannelRequest(null, "MCR Alerts", NotificationChannelKind.Slack, secretUrl, CooldownSeconds: 30), JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<NotificationChannelDto>(JsonOptions);
        Assert.NotNull(created);
        Assert.DoesNotContain("SECRET_TOKEN", created!.MaskedTarget);

        var list = await client.GetFromJsonAsync<List<NotificationChannelDto>>("/api/notifications/channels", JsonOptions);
        Assert.Single(list!);
        Assert.DoesNotContain("SECRET_TOKEN", list![0].MaskedTarget);

        // PUT with masked placeholder preserves the real stored secret.
        var updateResp = await client.PutAsJsonAsync($"/api/notifications/channels/{created.Id}",
            new UpsertNotificationChannelRequest(created.Id, "MCR Alerts v2", NotificationChannelKind.Slack, created.MaskedTarget, CooldownSeconds: 60), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);

        // Send Test -> sender receives the REAL unmasked secret URL.
        var testResp = await client.PostAsync($"/api/notifications/channels/{created.Id}/test", null);
        Assert.Equal(HttpStatusCode.OK, testResp.StatusCode);
        var testResult = await testResp.Content.ReadFromJsonAsync<NotificationDeliveryResult>(JsonOptions);
        Assert.True(testResult!.Succeeded);
        Assert.Contains(fakeSender.Sent, s => s.Channel.TargetUrlOrHost == secretUrl && s.Message.IsTest);

        // Verify AuditLog entry.
        var audits = await client.GetFromJsonAsync<List<AuditLogEntry>>("/api/audit?limit=50", JsonOptions);
        Assert.Contains(audits!, a => a.Action == "NOTIFICATION_CHANNEL_TEST" && a.TargetId == created.Id);

        // Delete -> 204.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/notifications/channels/{created.Id}")).StatusCode);
    }

    private sealed class RecordingNotificationSender : INotificationSender
    {
        public List<(NotificationChannelConfig Channel, NotificationMessage Message)> Sent { get; } = [];

        public Task<NotificationDeliveryResult> SendAsync(
            NotificationChannelConfig channel,
            NotificationMessage message,
            CancellationToken cancellationToken = default)
        {
            lock (Sent)
            {
                Sent.Add((channel, message));
            }

            return Task.FromResult(new NotificationDeliveryResult(channel.Id, true, "Fake delivered", DateTimeOffset.UtcNow));
        }
    }

    private sealed class TestTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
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

    private static async Task<string> LoginAsync(HttpClient client, string username, string password)
    {
        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password), JsonOptions);
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        return body!.Token;
    }

    private static void SetBearer(HttpClient client, string token) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
}
