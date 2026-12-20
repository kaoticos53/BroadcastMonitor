using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Contracts;
using Broadcast.Contracts.Events;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Infrastructure.History;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Persistence;
using Broadcast.Tests.Fakes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Broadcast.Tests;

public sealed class TelemetryAndAlarmHistoryTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task TelemetryRecorderService_BatchesNumericSamplesAndAlarmTransitions_WithoutBlockingEventBus()
    {
        await using var db = await SharedSqliteDatabase.CreateAsync();
        using var eventBus = new InMemoryEventBus(subscriberChannelCapacity: 256);

        var options = Options.Create(new TelemetryRecorderOptions
        {
            MaxBatchSize = 20,
            FlushInterval = TimeSpan.FromMilliseconds(50),
            BufferCapacity = 512
        });

        var recorderLogger = new CapturingLogger<TelemetryRecorderService>();
        using var recorder = new TelemetryRecorderService(
            eventBus,
            db.ServiceProvider.GetRequiredService<IServiceScopeFactory>(),
            options,
            recorderLogger);

        using var cts = new CancellationTokenSource();
        await recorder.StartAsync(cts.Token);

        var t0 = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

        // Numeric valid values (double, int, decimal, numeric string)
        await eventBus.PublishAsync(new ParameterChangedEvent("dev-1", new Parameter("dev-1", "cpu_temp", "CPU Temp", 65.5d, t0, "°C"), t0));
        await eventBus.PublishAsync(new ParameterChangedEvent("dev-1", new Parameter("dev-1", "fan_rpm", "Fan RPM", 2400, t0.AddSeconds(1), "RPM"), t0.AddSeconds(1)));
        await eventBus.PublishAsync(new ParameterChangedEvent("dev-1", new Parameter("dev-1", "psu_v", "PSU Voltage", 12.15m, t0.AddSeconds(2), "V"), t0.AddSeconds(2)));
        await eventBus.PublishAsync(new ParameterChangedEvent("dev-1", new Parameter("dev-1", "load_str", "Load Str", "42.75", t0.AddSeconds(3), "%"), t0.AddSeconds(3)));

        // Non-numeric / non-finite / invalid values (must be skipped)
        await eventBus.PublishAsync(new ParameterChangedEvent("dev-1", new Parameter("dev-1", "sdi_ref", "SDI Ref", "1080i50 Locked", t0.AddSeconds(4)), t0.AddSeconds(4)));
        await eventBus.PublishAsync(new ParameterChangedEvent("dev-1", new Parameter("dev-1", "online", "Online", true, t0.AddSeconds(5)), t0.AddSeconds(5)));
        await eventBus.PublishAsync(new ParameterChangedEvent("dev-1", new Parameter("dev-1", "nan_val", "NaN", double.NaN, t0.AddSeconds(6)), t0.AddSeconds(6)));
        await eventBus.PublishAsync(new ParameterChangedEvent("dev-1", new Parameter("dev-1", "inf_val", "Inf", double.PositiveInfinity, t0.AddSeconds(7)), t0.AddSeconds(7)));
        await eventBus.PublishAsync(new ParameterChangedEvent("dev-1", new Parameter("dev-1", "bad_val", "Invalid", 99.9, t0.AddSeconds(8), IsValid: false), t0.AddSeconds(8)));

        // Alarm transitions: Raised -> Acked -> Cleared
        var raised = Alarm.Raise("alm-1", "dev-1", "TEMP_HIGH", AlarmSeverity.Warning, "Temp high", t0.AddSeconds(10));
        var acked = raised.Acknowledge("operator", t0.AddSeconds(20));
        var cleared = acked.Clear(t0.AddSeconds(30));

        await eventBus.PublishAsync(new AlarmRaisedEvent("dev-1", raised, t0.AddSeconds(10)));
        await eventBus.PublishAsync(new AlarmAcknowledgedEvent("dev-1", acked, t0.AddSeconds(20)));
        await eventBus.PublishAsync(new AlarmClearedEvent("dev-1", cleared, t0.AddSeconds(30)));

        var lastCount = -1;
        var lastAlarmCount = -1;
        var samples = await WaitForAsync(async () =>
        {
            Assert.Empty(recorderLogger.Errors);
            await using var scope = db.ServiceProvider.CreateAsyncScope();
            var repo = scope.ServiceProvider.GetRequiredService<ITelemetryHistoryRepository>();
            var items = await repo.QueryAsync("dev-1");
            lastCount = items.Count;
            var alarmRepo = scope.ServiceProvider.GetRequiredService<IAlarmHistoryRepository>();
            lastAlarmCount = (await alarmRepo.QueryAsync("dev-1", limit: 20)).Count;
            return items.Count >= 4 ? items : null;
        }, message: () => $"samples={lastCount}, alarms={lastAlarmCount}, errors={recorderLogger.Errors.Count}");

        var alarmEntries = await WaitForAsync(async () =>
        {
            Assert.Empty(recorderLogger.Errors);
            await using var scope = db.ServiceProvider.CreateAsyncScope();
            var repo = scope.ServiceProvider.GetRequiredService<IAlarmHistoryRepository>();
            var items = await repo.QueryAsync("dev-1", limit: 20);
            lastAlarmCount = items.Count;
            return items.Count >= 3 ? items : null;
        }, message: () => $"alarms={lastAlarmCount}, errors={recorderLogger.Errors.Count}");

        await recorder.StopAsync(CancellationToken.None);

        Assert.Equal(4, samples.Count);
        Assert.Equal(["cpu_temp", "fan_rpm", "psu_v", "load_str"], samples.Select(s => s.ParameterId).ToArray());
        Assert.Equal([65.5d, 2400d, 12.15d, 42.75d], samples.Select(s => s.NumericValue).ToArray());

        Assert.Equal(3, alarmEntries.Count);
        Assert.Contains(alarmEntries, e => e.AlarmId == "alm-1" && e.State == AlarmState.Active && e.RaisedAt == t0.AddSeconds(10) && e.AckedAt is null && e.ClearedAt is null);
        Assert.Contains(alarmEntries, e => e.AlarmId == "alm-1" && e.State == AlarmState.Acked && e.RaisedAt == t0.AddSeconds(10) && e.AckedAt == t0.AddSeconds(20) && e.ClearedAt is null);
        Assert.Contains(alarmEntries, e => e.AlarmId == "alm-1" && e.State == AlarmState.Cleared && e.RaisedAt == t0.AddSeconds(10) && e.AckedAt == t0.AddSeconds(20) && e.ClearedAt == t0.AddSeconds(30));
    }

    [Fact]
    public async Task TelemetryHistoryRepository_QueryFiltersByDeviceParameterAndTimeRange()
    {
        await using var db = await SharedSqliteDatabase.CreateAsync();
        var t0 = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

        await using (var scope = db.ServiceProvider.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<ITelemetryHistoryRepository>();
            await repo.AddRangeAsync(
            [
                new TelemetrySample("dev-a", "cpu_temp", 50, t0),
                new TelemetrySample("dev-a", "cpu_temp", 60, t0.AddMinutes(5)),
                new TelemetrySample("dev-a", "cpu_temp", 70, t0.AddMinutes(10)),
                new TelemetrySample("dev-a", "psu_v", 12.0, t0.AddMinutes(5)),
                new TelemetrySample("dev-b", "cpu_temp", 80, t0.AddMinutes(5))
            ]);
        }

        await using (var scope = db.ServiceProvider.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<ITelemetryHistoryRepository>();
            var filtered = await repo.QueryAsync(
                deviceId: "dev-a",
                parameterId: "cpu_temp",
                from: t0.AddMinutes(1),
                to: t0.AddMinutes(10));

            Assert.Equal(2, filtered.Count);
            Assert.Equal([60d, 70d], filtered.Select(s => s.NumericValue).ToArray());
            Assert.True(filtered[0].Timestamp < filtered[1].Timestamp);
        }
    }

    [Fact]
    public async Task AlarmHistoryRepository_QueryFiltersByDeviceAndRespectsLimit()
    {
        await using var db = await SharedSqliteDatabase.CreateAsync();
        var t0 = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

        await using (var scope = db.ServiceProvider.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IAlarmHistoryRepository>();
            await repo.AddRangeAsync(
            [
                new AlarmHistoryEntry(0, "a1", "dev-a", AlarmSeverity.Warning, AlarmState.Active, "m1", t0.AddMinutes(1)),
                new AlarmHistoryEntry(0, "a2", "dev-a", AlarmSeverity.Critical, AlarmState.Active, "m2", t0.AddMinutes(2)),
                new AlarmHistoryEntry(0, "a3", "dev-a", AlarmSeverity.Critical, AlarmState.Cleared, "m3", t0.AddMinutes(2), t0.AddMinutes(3), t0.AddMinutes(4)),
                new AlarmHistoryEntry(0, "b1", "dev-b", AlarmSeverity.Warning, AlarmState.Active, "mb", t0.AddMinutes(5))
            ]);
        }

        await using (var scope = db.ServiceProvider.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IAlarmHistoryRepository>();
            var results = await repo.QueryAsync(deviceId: "dev-a", limit: 2);

            Assert.Equal(2, results.Count);
            Assert.Equal("a3", results[0].AlarmId);
            Assert.Equal("a2", results[1].AlarmId);
        }
    }

    [Fact]
    public async Task RetentionCleanupService_DeletesRecordsOlderThanConfiguredDays()
    {
        await using var db = await SharedSqliteDatabase.CreateAsync();
        var now = new DateTimeOffset(2026, 12, 20, 15, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(now);

        await using (var scope = db.ServiceProvider.CreateAsyncScope())
        {
            var telemetryRepo = scope.ServiceProvider.GetRequiredService<ITelemetryHistoryRepository>();
            await telemetryRepo.AddRangeAsync(
            [
                new TelemetrySample("dev-1", "cpu_temp", 10, now.AddDays(-45)),
                new TelemetrySample("dev-1", "cpu_temp", 20, now.AddDays(-31)),
                new TelemetrySample("dev-1", "cpu_temp", 30, now.AddDays(-10)),
                new TelemetrySample("dev-1", "cpu_temp", 40, now.AddHours(-1))
            ]);

            var alarmRepo = scope.ServiceProvider.GetRequiredService<IAlarmHistoryRepository>();
            await alarmRepo.AddRangeAsync(
            [
                new AlarmHistoryEntry(0, "old-45", "dev-1", AlarmSeverity.Warning, AlarmState.Cleared, "45d", now.AddDays(-45), null, now.AddDays(-45)),
                new AlarmHistoryEntry(0, "old-31", "dev-1", AlarmSeverity.Critical, AlarmState.Cleared, "31d", now.AddDays(-31), null, now.AddDays(-31)),
                new AlarmHistoryEntry(0, "keep-10", "dev-1", AlarmSeverity.Warning, AlarmState.Active, "10d", now.AddDays(-10)),
                new AlarmHistoryEntry(0, "keep-1h", "dev-1", AlarmSeverity.Critical, AlarmState.Active, "1h", now.AddHours(-1))
            ]);
        }

        using var cleanup = new RetentionCleanupService(
            db.ServiceProvider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new RetentionOptions { Days = 30, CleanupInterval = TimeSpan.FromHours(1) }),
            timeProvider,
            NullLogger<RetentionCleanupService>.Instance);

        var result = await cleanup.RunCleanupOnceAsync(CancellationToken.None);

        Assert.Equal(2, result.DeletedTelemetrySamples);
        Assert.Equal(2, result.DeletedAlarmHistoryEntries);

        await using (var scope = db.ServiceProvider.CreateAsyncScope())
        {
            var telemetryRepo = scope.ServiceProvider.GetRequiredService<ITelemetryHistoryRepository>();
            var remainingTelemetry = await telemetryRepo.QueryAsync("dev-1");
            Assert.Equal([30d, 40d], remainingTelemetry.Select(s => s.NumericValue).ToArray());

            var alarmRepo = scope.ServiceProvider.GetRequiredService<IAlarmHistoryRepository>();
            var remainingAlarms = await alarmRepo.QueryAsync("dev-1", limit: 20);
            Assert.Equal(["keep-1h", "keep-10"], remainingAlarms.Select(a => a.AlarmId).ToArray());
        }
    }

    [Fact]
    public async Task HistoryEndpoints_ReturnRecordedTelemetryAndAlarmHistory_AndValidateParams()
    {
        await using var factory = new HistoryApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var eventBus = factory.Services.GetRequiredService<IEventBus>();
        var now = DateTimeOffset.UtcNow;

        await eventBus.PublishAsync(new ParameterChangedEvent(
            "srv-hist-1",
            new Parameter("srv-hist-1", "cpu_temp", "CPU Temp", 61.2, now.AddMinutes(-10), "°C"),
            now.AddMinutes(-10)));
        await eventBus.PublishAsync(new ParameterChangedEvent(
            "srv-hist-1",
            new Parameter("srv-hist-1", "cpu_temp", "CPU Temp", 68.9, now.AddMinutes(-2), "°C"),
            now.AddMinutes(-2)));
        await eventBus.PublishAsync(new ParameterChangedEvent(
            "srv-hist-1",
            new Parameter("srv-hist-1", "psu_v", "PSU V", 12.1, now.AddMinutes(-2), "V"),
            now.AddMinutes(-2)));

        var alarm = Alarm.Raise("alm-hist-1", "srv-hist-1", "TEMP_HIGH", AlarmSeverity.Warning, "CPU hot", now.AddMinutes(-5));
        await eventBus.PublishAsync(new AlarmRaisedEvent("srv-hist-1", alarm, now.AddMinutes(-5)));

        // Wait for alarm to be persisted to Alarms table so ACK succeeds.
        await WaitForAsync(async () =>
        {
            var alarms = await client.GetFromJsonAsync<List<Alarm>>("/api/alarms?deviceId=srv-hist-1", JsonOptions);
            return alarms is { Count: >= 1 } ? alarms : null;
        });

        var ackResponse = await client.PostAsJsonAsync(
            "/api/alarms/alm-hist-1/ack",
            new AcknowledgeAlarmRequest("operator-hist"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, ackResponse.StatusCode);

        var acked = await ackResponse.Content.ReadFromJsonAsync<Alarm>(JsonOptions);
        Assert.NotNull(acked);

        var cleared = acked!.Clear(now.AddMinutes(-1));
        await eventBus.PublishAsync(new AlarmClearedEvent("srv-hist-1", cleared, cleared.ClearedAt!.Value));

        var fromParam = Uri.EscapeDataString(now.AddMinutes(-15).ToString("O"));
        var toParam = Uri.EscapeDataString(now.AddMinutes(1).ToString("O"));
        var historyUrl = $"/api/devices/srv-hist-1/history?parameterId=cpu_temp&from={fromParam}&to={toParam}";

        var samples = await WaitForAsync(async () =>
        {
            var items = await client.GetFromJsonAsync<List<TelemetrySample>>(historyUrl, JsonOptions);
            return items is { Count: >= 2 } ? items : null;
        });

        Assert.Equal([61.2d, 68.9d], samples.Select(s => s.NumericValue).ToArray());

        var badRange = await client.GetAsync(
            $"/api/devices/srv-hist-1/history?from={Uri.EscapeDataString(now.ToString("O"))}&to={Uri.EscapeDataString(now.AddMinutes(-5).ToString("O"))}");
        Assert.Equal(HttpStatusCode.BadRequest, badRange.StatusCode);

        var alarmHistory = await WaitForAsync(async () =>
        {
            var items = await client.GetFromJsonAsync<List<AlarmHistoryEntry>>("/api/alarms/history?deviceId=srv-hist-1&limit=100", JsonOptions);
            return items is { Count: >= 3 } ? items : null;
        });

        Assert.Contains(alarmHistory, e => e.AlarmId == "alm-hist-1" && e.State == AlarmState.Active);
        Assert.Contains(alarmHistory, e => e.AlarmId == "alm-hist-1" && e.State == AlarmState.Acked && e.AckedAt is not null);
        Assert.Contains(alarmHistory, e => e.AlarmId == "alm-hist-1" && e.State == AlarmState.Cleared && e.ClearedAt is not null);

        var badLimit = await client.GetAsync("/api/alarms/history?limit=0");
        Assert.Equal(HttpStatusCode.BadRequest, badLimit.StatusCode);
    }

    private static async Task<T> WaitForAsync<T>(Func<Task<T?>> probe, int timeoutSeconds = 5, Func<string>? message = null) where T : class
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var result = await probe();
            if (result is not null)
            {
                return result;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException(message is null
            ? "Timed out waiting for expected historical records."
            : $"Timed out waiting for expected historical records ({message()}).");
    }

    private sealed class SharedSqliteDatabase : IAsyncDisposable
    {
        private readonly SqliteConnection _keepAlive;
        public ServiceProvider ServiceProvider { get; }

        private SharedSqliteDatabase(SqliteConnection keepAlive, ServiceProvider serviceProvider)
        {
            _keepAlive = keepAlive;
            ServiceProvider = serviceProvider;
        }

        public static async Task<SharedSqliteDatabase> CreateAsync()
        {
            var connString = $"Data Source=broadcast_hist_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
            var keepAlive = new SqliteConnection(connString);
            await keepAlive.OpenAsync();

            var services = new ServiceCollection();
            services.AddDbContext<AppDbContext>(options => options.UseSqlite(connString));
            services.AddScoped<ITelemetryHistoryRepository, SqliteTelemetryHistoryRepository>();
            services.AddScoped<IAlarmHistoryRepository, SqliteAlarmHistoryRepository>();

            var provider = services.BuildServiceProvider();
            await using (var scope = provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await db.Database.EnsureCreatedAsync();
            }

            return new SharedSqliteDatabase(keepAlive, provider);
        }

        public async ValueTask DisposeAsync()
        {
            await ServiceProvider.DisposeAsync();
            await _keepAlive.DisposeAsync();
        }
    }

    private sealed class CapturingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Errors { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) =>
            logLevel >= Microsoft.Extensions.Logging.LogLevel.Error;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                Errors.Enqueue($"{formatter(state, exception)} | {exception}");
            }
        }
    }

    private sealed class HistoryApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
    {
        private readonly string _connectionString = $"Data Source=broadcast_hist_api_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        private SqliteConnection? _keepAliveConnection;

        public Task InitializeAsync()
        {
            _keepAliveConnection = new SqliteConnection(_connectionString);
            return _keepAliveConnection.OpenAsync();
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Simulation:Enabled", "false");
            builder.UseSetting("TelemetryRecorder:FlushInterval", "00:00:00.050");

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<AppDbContext>();
                services.AddDbContext<AppDbContext>(options =>
                    options.UseSqlite(_connectionString));
            });
        }

        async Task IAsyncLifetime.DisposeAsync()
        {
            await DisposeAsync();
            if (_keepAliveConnection is not null)
            {
                await _keepAliveConnection.DisposeAsync();
            }
        }
    }
}
