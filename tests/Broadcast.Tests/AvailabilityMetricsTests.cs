using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Core;

namespace Broadcast.Tests;

public sealed class AvailabilityMetricsTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void AvailabilityCalculator_NoCriticalAlarms_Returns100Percent()
    {
        var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        var devices = new List<Device>
        {
            new("d1", "Router 1", "VideoRouter", "Videohub", "127.0.0.1:9990", ConnectionState.Connected)
        };
        var history = new List<AlarmHistoryEntry>
        {
            new(1, "w1", "d1", AlarmSeverity.Warning, AlarmState.Active, "Temp warm", now.AddHours(-2))
        };

        var report = AvailabilityCalculator.Calculate("24h", TimeSpan.FromHours(24), now, devices, history);
        Assert.Equal(100.0, report.OverallUptimePercent);
        var dev = Assert.Single(report.Devices);
        Assert.Equal(100.0, dev.UptimePercent);
        Assert.Equal(0.0, dev.DowntimeSeconds);
        Assert.Equal(0, dev.CriticalAlarmCount);
    }

    [Fact]
    public void AvailabilityCalculator_Single60MinCriticalAlarmIn24h_Returns95Point83Percent()
    {
        var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        var devices = new List<Device>
        {
            new("d1", "Router 1", "VideoRouter", "Videohub", "127.0.0.1:9990", ConnectionState.Connected)
        };
        var history = new List<AlarmHistoryEntry>
        {
            new(1, "c1", "d1", AlarmSeverity.Critical, AlarmState.Cleared, "Connection lost", now.AddHours(-3), ClearedAt: now.AddHours(-2))
        };

        var report = AvailabilityCalculator.Calculate("24h", TimeSpan.FromHours(24), now, devices, history);
        var dev = Assert.Single(report.Devices);
        Assert.Equal(3600.0, dev.DowntimeSeconds);
        Assert.Equal(1, dev.CriticalAlarmCount);
        Assert.InRange(dev.UptimePercent, 95.78, 95.88);
    }

    [Fact]
    public void AvailabilityCalculator_OverlappingCriticalAlarms_MergesWithoutDoubleCounting()
    {
        var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        var devices = new List<Device>
        {
            new("d1", "UPS 1", "Ups", "SnmpGeneric", "10.0.0.1:161", ConnectionState.Connected)
        };
        var history = new List<AlarmHistoryEntry>
        {
            // [10:00, 11:00] and [10:30, 11:30] => union is 90 minutes = 5400s (not 120m).
            new(1, "a1", "d1", AlarmSeverity.Critical, AlarmState.Cleared, "Alarm 1", now.AddHours(-2), ClearedAt: now.AddHours(-1)),
            new(2, "a2", "d1", AlarmSeverity.Critical, AlarmState.Cleared, "Alarm 2", now.AddMinutes(-90), ClearedAt: now.AddMinutes(-30))
        };

        var report = AvailabilityCalculator.Calculate("24h", TimeSpan.FromHours(24), now, devices, history);
        var dev = Assert.Single(report.Devices);
        Assert.Equal(5400.0, dev.DowntimeSeconds);
        Assert.Equal(2, dev.CriticalAlarmCount);
        Assert.Equal(93.75, dev.UptimePercent);
    }

    [Fact]
    public void AvailabilityCalculator_MultiRowHistoryForSameAlarmId_UsesClearedTimestamp()
    {
        var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        var devices = new List<Device>
        {
            new("d1", "Encoder 1", "Encoder", "SnmpGeneric", "10.0.0.2:161", ConnectionState.Connected)
        };
        var raised = now.AddHours(-4);
        var history = new List<AlarmHistoryEntry>
        {
            new(1, "same-alarm", "d1", AlarmSeverity.Critical, AlarmState.Active, "Down", raised, ClearedAt: null),
            new(2, "same-alarm", "d1", AlarmSeverity.Critical, AlarmState.Cleared, "Down", raised, ClearedAt: raised.AddMinutes(30))
        };

        var report = AvailabilityCalculator.Calculate("24h", TimeSpan.FromHours(24), now, devices, history);
        var dev = Assert.Single(report.Devices);
        Assert.Equal(1800.0, dev.DowntimeSeconds);
        Assert.Equal(1, dev.CriticalAlarmCount);
    }

    [Fact]
    public void AvailabilityCalculator_ClipsIntervalsOutsideWindow_AndSupports1hAnd7d()
    {
        var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        var devices = new List<Device>
        {
            new("d1", "SW 1", "NetworkSwitch", "SnmpGeneric", "10.0.0.3:161", ConnectionState.Connected)
        };
        var history = new List<AlarmHistoryEntry>
        {
            // Starts 2h ago, cleared 30m ago => inside 1h window only 30m (1800s).
            new(1, "old", "d1", AlarmSeverity.Critical, AlarmState.Cleared, "Link down", now.AddHours(-2), ClearedAt: now.AddMinutes(-30))
        };

        Assert.True(AvailabilityCalculator.TryParseWindow("1h", out var w1h, out var d1h));
        var r1h = AvailabilityCalculator.Calculate(w1h, d1h, now, devices, history);
        Assert.Equal(1800.0, r1h.Devices[0].DowntimeSeconds);
        Assert.Equal(50.0, r1h.Devices[0].UptimePercent);

        Assert.True(AvailabilityCalculator.TryParseWindow("7d", out var w7d, out var d7d));
        var r7d = AvailabilityCalculator.Calculate(w7d, d7d, now, devices, history);
        Assert.Equal(5400.0, r7d.Devices[0].DowntimeSeconds);
        Assert.False(AvailabilityCalculator.TryParseWindow("999d", out _, out _));
    }

    [Fact]
    public async Task AvailabilityApi_ReturnsMetricsForViewer_AndRejectsInvalidWindow()
    {
        await using var factory = new AuthEnabledApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("viewer", "viewer-pass"), JsonOptions);
        loginResp.EnsureSuccessStatusCode();
        var login = await loginResp.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);

        var okResp = await client.GetAsync("/api/metrics/availability?window=24h");
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
        var report = await okResp.Content.ReadFromJsonAsync<AvailabilityMetricsReport>(JsonOptions);
        Assert.NotNull(report);
        Assert.Equal("24h", report!.Window);
        Assert.InRange(report.OverallUptimePercent, 0.0, 100.0);

        var badResp = await client.GetAsync("/api/metrics/availability?window=999d");
        Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);
    }
}
