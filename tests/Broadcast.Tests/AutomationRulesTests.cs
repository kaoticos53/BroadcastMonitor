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
using Broadcast.Drivers.Simulation;
using Broadcast.Infrastructure.Automation;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Persistence;
using Broadcast.Infrastructure.Runtime;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Broadcast.Tests;

public sealed class AutomationRulesTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private sealed class FakeTallyDisplay(Device device) : IDeviceDriver, ITallyDisplay
    {
        public Device Device { get; } = device;
        public ConnectionState ConnectionState => ConnectionState.Connected;
        public List<UmdUpdate> SentUpdates { get; } = [];

        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<CommandResult> ExecuteCommandAsync(Command command, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CommandResult(command.Id, true, "ok", DateTimeOffset.UtcNow));
        public Task SendUmdAsync(UmdUpdate update, CancellationToken cancellationToken = default)
        {
            SentUpdates.Add(update);
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<UmdUpdate>> GetDisplaysAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UmdUpdate>>(SentUpdates.ToArray());
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static AutomationRule CreateSampleRule(
        string id = "rule-1",
        bool enabled = true,
        AutomationTriggerKind trigger = AutomationTriggerKind.SignalLos,
        int holdOffSeconds = 3,
        int cooldownSeconds = 30,
        AutomationComparisonOperator? op = null,
        double? threshold = null) =>
        new(
            Id: id,
            Name: "Failover Backup",
            Enabled: enabled,
            SourceDeviceId: "cam-1",
            TriggerKind: trigger,
            AlarmCode: trigger == AutomationTriggerKind.AlarmActive ? "TEMP_HIGH" : null,
            ParameterId: trigger == AutomationTriggerKind.ParameterThreshold ? "cpu_temp" : null,
            ComparisonOperator: op,
            ThresholdValue: threshold,
            PortIndex: trigger == AutomationTriggerKind.SignalLos ? 0 : null,
            HoldOffSeconds: holdOffSeconds,
            CooldownSeconds: cooldownSeconds,
            Actions:
            [
                new AutomationActionSpec(AutomationActionKind.ExecuteSalvo, SalvoId: "salvo-backup")
            ]);

    [Fact]
    public void Evaluator_RespectsHoldOffCancellationDeduplicationCooldownAndDisabled()
    {
        var t0 = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        var rule = CreateSampleRule(holdOffSeconds: 3, cooldownSeconds: 30);
        var state = AutomationRuleRuntimeState.Empty;

        // Disabled rule never fires.
        var disabledOutcome = AutomationRuleEvaluator.EvaluateCondition(
            rule with { Enabled = false }, true, t0, state);
        Assert.False(disabledOutcome.ShouldFire);
        Assert.Null(disabledOutcome.NextState.ConditionActiveSince);

        // t=0: condition starts -> wait hold-off.
        var o0 = AutomationRuleEvaluator.EvaluateCondition(rule, true, t0, state);
        Assert.False(o0.ShouldFire);
        Assert.Equal(t0, o0.NextState.ConditionActiveSince);

        // t=2s: cleared before hold-off -> resets ConditionActiveSince.
        var oClearedEarly = AutomationRuleEvaluator.EvaluateCondition(rule, false, t0.AddSeconds(2), o0.NextState);
        Assert.False(oClearedEarly.ShouldFire);
        Assert.Null(oClearedEarly.NextState.ConditionActiveSince);

        // t=5s: condition returns; t=7s still < 3s hold-off.
        var oReturn = AutomationRuleEvaluator.EvaluateCondition(rule, true, t0.AddSeconds(5), oClearedEarly.NextState);
        Assert.False(oReturn.ShouldFire);
        var oWait = AutomationRuleEvaluator.EvaluateCondition(rule, true, t0.AddSeconds(7), oReturn.NextState);
        Assert.False(oWait.ShouldFire);

        // t=8s: reaches 3s hold-off -> FIRES!
        var oFire = AutomationRuleEvaluator.EvaluateCondition(rule, true, t0.AddSeconds(8), oWait.NextState);
        Assert.True(oFire.ShouldFire);
        Assert.Equal(t0.AddSeconds(8), oFire.NextState.LastTriggeredAt);

        // t=15s: still active without clearing -> no duplicate firing.
        var oStillActive = AutomationRuleEvaluator.EvaluateCondition(rule, true, t0.AddSeconds(15), oFire.NextState);
        Assert.False(oStillActive.ShouldFire);

        // t=20s: clears, t=22s returns, t=26s (> hold-off) still inside 30s cooldown (last=8s).
        var oClear = AutomationRuleEvaluator.EvaluateCondition(rule, false, t0.AddSeconds(20), oStillActive.NextState);
        var oFlapStart = AutomationRuleEvaluator.EvaluateCondition(rule, true, t0.AddSeconds(22), oClear.NextState);
        var oFlapCooldown = AutomationRuleEvaluator.EvaluateCondition(rule, true, t0.AddSeconds(26), oFlapStart.NextState);
        Assert.False(oFlapCooldown.ShouldFire);

        // t=39s: past 30s cooldown (39 - 8 = 31 >= 30) and past 3s hold-off (39 - 22 = 17 >= 3) -> FIRES again!
        var oFireAgain = AutomationRuleEvaluator.EvaluateCondition(rule, true, t0.AddSeconds(39), oFlapCooldown.NextState);
        Assert.True(oFireAgain.ShouldFire);
    }

    [Theory]
    [InlineData(AutomationComparisonOperator.Gt, 75.0, 75.0, false)]
    [InlineData(AutomationComparisonOperator.Gt, 75.0, 75.1, true)]
    [InlineData(AutomationComparisonOperator.Gte, 75.0, 75.0, true)]
    [InlineData(AutomationComparisonOperator.Lt, 10.0, 9.9, true)]
    [InlineData(AutomationComparisonOperator.Lte, 10.0, 10.0, true)]
    [InlineData(AutomationComparisonOperator.Eq, 42.0, 42.0, true)]
    [InlineData(AutomationComparisonOperator.Eq, 42.0, 41.0, false)]
    public void Evaluator_MatchesThresholdOperators(
        AutomationComparisonOperator op,
        double threshold,
        double value,
        bool expected)
    {
        Assert.Equal(expected, AutomationRuleEvaluator.MatchesThreshold(op, threshold, value));
    }

    [Fact]
    public async Task SqliteAutomationRuleRepository_CrudAndExecutions_WorkInMemory()
    {
        var connStr = $"Data Source=auto_repo_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connStr);
        await keepAlive.OpenAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connStr).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        IAutomationRuleRepository repo = new SqliteAutomationRuleRepository(db);
        var rule = CreateSampleRule();

        var created = await repo.UpsertAsync(rule);
        Assert.Equal("rule-1", created.Id);
        Assert.Single(created.Actions);

        var updated = await repo.UpsertAsync(rule with { Name = "Failover v2", HoldOffSeconds = 5 });
        Assert.Equal("Failover v2", updated.Name);
        Assert.Equal(5, updated.HoldOffSeconds);

        Assert.Single(await repo.GetAllAsync());
        Assert.NotNull(await repo.GetByIdAsync("rule-1"));

        var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        await repo.AppendExecutionAsync(new AutomationExecutionRecord(
            0, "rule-1", "Failover v2", "cam-1", "SignalLos", false, true,
            [new AutomationActionResult(AutomationActionKind.ExecuteSalvo, true, "ok")], now));
        await repo.AppendExecutionAsync(new AutomationExecutionRecord(
            0, "rule-1", "Failover v2", "cam-1", "SignalLos (2)", false, false,
            [new AutomationActionResult(AutomationActionKind.SendTally, false, "offline")], now.AddSeconds(10)));

        var execs = await repo.QueryExecutionsAsync("rule-1", 10);
        Assert.Equal(2, execs.Count);
        Assert.Equal("SignalLos (2)", execs[0].TriggerSummary);

        Assert.True(await repo.DeleteAsync("rule-1"));
        Assert.False(await repo.DeleteAsync("rule-1"));
        Assert.Null(await repo.GetByIdAsync("rule-1"));
    }

    [Fact]
    public async Task AutomationEngineService_FiresSalvoAndTally_AfterHoldOffWithManualTimeProvider()
    {
        var connStr = $"Data Source=auto_engine_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keepAlive = new SqliteConnection(connStr);
        await keepAlive.OpenAsync();

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connStr));
        services.AddScoped<ISalvoRepository, SqliteSalvoRepository>();
        services.AddScoped<IAutomationRuleRepository, SqliteAutomationRuleRepository>();
        services.AddScoped<IAuditLogRepository, SqliteAuditLogRepository>();
        await using var sp = services.BuildServiceProvider();

        using var eventBus = new InMemoryEventBus();
        var registry = new InMemoryDeviceRegistry();
        var timeProvider = new ManualTimeProvider(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));

        await using var router = new SimulatedRouterDriver(
            new Device("rtr-1", "Router 1", "VideoRouter", "Simulated", "sim:0"), eventBus);
        await router.StartAsync();
        registry.Register(router);

        var tally = new FakeTallyDisplay(new Device("mv-1", "Multiviewer", "TallyDisplay", "TslUmd", "sim:1"));
        registry.Register(tally);

        await using (var scope = sp.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();

            var salvoRepo = scope.ServiceProvider.GetRequiredService<ISalvoRepository>();
            await salvoRepo.UpsertAsync(new RoutingSalvo(
                "salvo-backup",
                "Backup TX",
                [new SalvoEntry("rtr-1", 0, 3, "Video")]));

            var ruleRepo = scope.ServiceProvider.GetRequiredService<IAutomationRuleRepository>();
            await ruleRepo.UpsertAsync(new AutomationRule(
                Id: "rule-los",
                Name: "CAM 1 LOS Failover",
                Enabled: true,
                SourceDeviceId: "cam-1",
                TriggerKind: AutomationTriggerKind.SignalLos,
                AlarmCode: null,
                ParameterId: null,
                ComparisonOperator: null,
                ThresholdValue: null,
                PortIndex: 0,
                HoldOffSeconds: 3,
                CooldownSeconds: 30,
                Actions:
                [
                    new AutomationActionSpec(AutomationActionKind.ExecuteSalvo, SalvoId: "salvo-backup"),
                    new AutomationActionSpec(
                        AutomationActionKind.SendTally,
                        TargetDeviceId: "mv-1",
                        TallyIndex: 1,
                        TallyText: "BACKUP",
                        TallyState: TallyState.Amber)
                ]));
        }

        var triggeredTcs = new TaskCompletionSource<AutomationRuleTriggeredEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var subStream = eventBus.SubscribeAsync<AutomationRuleTriggeredEvent>(subCts.Token);
        var pump = Task.Run(async () =>
        {
            await foreach (var ev in subStream)
            {
                triggeredTcs.TrySetResult(ev);
                break;
            }
        }, subCts.Token);

        var engine = new AutomationEngineService(
            eventBus,
            registry,
            sp.GetRequiredService<IServiceScopeFactory>(),
            timeProvider,
            NullLogger<AutomationEngineService>.Instance);

        await engine.StartAsync(CancellationToken.None);
        try
        {
            // Raise SIGNAL_LOS at t=0.
            var essence = new SignalEssence(
                "cam-1", 0, "CAM 1", "1080p50", "3G-SDI",
                SignalPresence.LossOfSignal, 8, null, false, TallyState.Off, timeProvider.GetUtcNow());
            await eventBus.PublishAsync(new SignalEssenceChangedEvent("cam-1", essence, timeProvider.GetUtcNow()));
            await Task.Delay(80);

            // t=2s: still inside 3s hold-off -> nothing executed yet.
            timeProvider.Advance(TimeSpan.FromSeconds(2));
            await engine.EvaluatePendingAsync();
            Assert.Empty(tally.SentUpdates);
            Assert.NotEqual(3, (await router.GetCrosspointsAsync()).Single(c => c.DestinationIndex == 0).SourceIndex);

            // t=4s: past 3s hold-off -> executes salvo + sends Amber UMD + publishes event!
            timeProvider.Advance(TimeSpan.FromSeconds(2));
            await engine.EvaluatePendingAsync();

            var triggered = await triggeredTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.True(triggered.Execution.AllSucceeded);
            Assert.Equal(3, (await router.GetCrosspointsAsync()).Single(c => c.DestinationIndex == 0).SourceIndex);
            Assert.Single(tally.SentUpdates);
            Assert.Equal("BACKUP", tally.SentUpdates[0].Text);
            Assert.Equal(TallyState.Amber, tally.SentUpdates[0].LeftTally);

            await using var verifyScope = sp.CreateAsyncScope();
            var execs = await verifyScope.ServiceProvider.GetRequiredService<IAutomationRuleRepository>()
                .QueryExecutionsAsync("rule-los", 10);
            Assert.Single(execs);
            var audits = await verifyScope.ServiceProvider.GetRequiredService<IAuditLogRepository>()
                .QueryAsync(action: "AUTOMATION_RULE_TRIGGERED", limit: 10);
            Assert.Single(audits);
        }
        finally
        {
            await engine.StopAsync(CancellationToken.None);
            await subCts.CancelAsync();
            try { await pump; } catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task AutomationApiEndpoints_EnforceRbac_SupportDryRun_BroadcastSignalR_AndAudit()
    {
        await using var factory = new AuthEnabledApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var viewerToken = await LoginAsync(client, "viewer", "viewer-pass");
        var opToken = await LoginAsync(client, "op", "op-pass");
        var adminToken = await LoginAsync(client, "admin", "admin-pass");

        // Wait for simulated router.
        SetBearer(client, viewerToken);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var devs = await client.GetFromJsonAsync<List<DeviceSummaryDto>>("/api/devices", JsonOptions);
            if (devs is not null && devs.Any(d => d.Id == "sim-router-1" && d.ConnectionState == ConnectionState.Connected))
            {
                break;
            }
            await Task.Delay(25);
        }

        var ruleReq = new UpsertAutomationRuleRequest(
            Id: "api-rule-1",
            Name: "API Route Rule",
            Enabled: true,
            SourceDeviceId: "sim-server-1",
            TriggerKind: AutomationTriggerKind.AlarmActive,
            AlarmCode: "TEMP_HIGH",
            ParameterId: null,
            ComparisonOperator: null,
            ThresholdValue: null,
            PortIndex: null,
            HoldOffSeconds: 0,
            CooldownSeconds: 10,
            Actions:
            [
                new AutomationActionSpec(
                    AutomationActionKind.RouteCrosspoint,
                    TargetDeviceId: "sim-router-1",
                    DestinationIndex: 0,
                    SourceIndex: 4,
                    Level: "Video")
            ]);

        // Viewer can GET, forbidden on write/test.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/automation/rules")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/automation/executions")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/automation/rules", ruleReq, JsonOptions)).StatusCode);

        // Operator also forbidden on write.
        SetBearer(client, opToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/automation/rules", ruleReq, JsonOptions)).StatusCode);

        // SignalR listener for AutomationRuleTriggered.
        var eventTcs = new TaskCompletionSource<AutomationRuleTriggeredEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/monitoring"), opts =>
            {
                opts.Transports = HttpTransportType.LongPolling;
                opts.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                opts.AccessTokenProvider = () => Task.FromResult<string?>(viewerToken);
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .Build();
        hub.On<AutomationRuleTriggeredEvent>("AutomationRuleTriggered", ev =>
        {
            if (ev.Execution.RuleId == "api-rule-1" && !ev.Execution.DryRun)
            {
                eventTcs.TrySetResult(ev);
            }
        });
        await hub.StartAsync();

        // Admin creates, updates, dry-runs, runs, checks audit, deletes.
        SetBearer(client, adminToken);
        var createdResp = await client.PostAsJsonAsync("/api/automation/rules", ruleReq, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createdResp.StatusCode);

        var beforeXpts = await client.GetFromJsonAsync<List<Crosspoint>>("/api/devices/sim-router-1/crosspoints", JsonOptions);
        var beforeSrc = beforeXpts!.Single(c => c.DestinationIndex == 0).SourceIndex;

        var dryRunResp = await client.PostAsJsonAsync("/api/automation/rules/api-rule-1/test", new TestAutomationRuleRequest(DryRun: true), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, dryRunResp.StatusCode);
        var dryRunExec = await dryRunResp.Content.ReadFromJsonAsync<AutomationExecutionRecord>(JsonOptions);
        Assert.True(dryRunExec!.DryRun);
        Assert.True(dryRunExec.AllSucceeded);

        // Crosspoint untouched after dry-run.
        var afterDryXpts = await client.GetFromJsonAsync<List<Crosspoint>>("/api/devices/sim-router-1/crosspoints", JsonOptions);
        Assert.Equal(beforeSrc, afterDryXpts!.Single(c => c.DestinationIndex == 0).SourceIndex);

        // Real test run executes route and broadcasts SignalR.
        var liveRunResp = await client.PostAsJsonAsync("/api/automation/rules/api-rule-1/test", new TestAutomationRuleRequest(DryRun: false), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, liveRunResp.StatusCode);
        var signalREvent = await eventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(signalREvent.Execution.AllSucceeded);

        var afterLiveXpts = await client.GetFromJsonAsync<List<Crosspoint>>("/api/devices/sim-router-1/crosspoints", JsonOptions);
        Assert.Equal(4, afterLiveXpts!.Single(c => c.DestinationIndex == 0).SourceIndex);

        var delResp = await client.DeleteAsync("/api/automation/rules/api-rule-1");
        Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);

        var audits = await client.GetFromJsonAsync<List<AuditLogEntry>>("/api/audit?limit=50", JsonOptions);
        Assert.Contains(audits!, a => a.Action == "AUTOMATION_RULE_UPSERT" && a.TargetId == "api-rule-1");
        Assert.Contains(audits!, a => a.Action == "AUTOMATION_RULE_TEST" && a.TargetId == "api-rule-1");
        Assert.Contains(audits!, a => a.Action == "AUTOMATION_RULE_DELETE" && a.TargetId == "api-rule-1");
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
