using Broadcast.Core;
using Broadcast.Protocols.Snmp;

namespace Broadcast.Tests;

public sealed class SnmpProfileTests
{
    private static string LoadGenericMib2Json()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "profiles", "generic-mib2.json");
        return File.ReadAllText(path);
    }

    [Fact]
    public void Parser_LoadsGenericMib2Profile_AndRoundTripsViaCodec()
    {
        var json = LoadGenericMib2Json();
        var parser = new SnmpProfileParser();

        var profile = SnmpProfileParser.Parse(json);
        Assert.Equal("generic-mib2", profile.ProfileId);
        Assert.Equal(161, profile.DefaultPort);
        Assert.Equal(5, profile.EffectiveParameters.Count);
        Assert.Single(profile.EffectiveAlarms);

        var encoded = parser.Encode(profile);
        ReadOnlyMemory<byte> buffer = encoded;

        Assert.True(parser.TryDecode(ref buffer, out var roundTripped));
        Assert.NotNull(roundTripped);
        Assert.True(buffer.IsEmpty);
        Assert.Equal(profile.ProfileId, roundTripped!.ProfileId);
        Assert.Equal(profile.EffectiveParameters.Count, roundTripped.EffectiveParameters.Count);
        Assert.Equal(profile.EffectiveAlarms.Count, roundTripped.EffectiveAlarms.Count);
    }

    [Theory]
    [InlineData("", "Name", "Vendor", "Type", 161, "1.2.3.4")]
    [InlineData("p1", "Name", "Vendor", "Type", 0, "1.2.3.4")]
    [InlineData("p1", "Name", "Vendor", "Type", 70000, "1.2.3.4")]
    [InlineData("p1", "Name", "Vendor", "Type", 161, "not-an-oid")]
    public void Parser_RejectsInvalidProfiles(
        string profileId,
        string name,
        string vendor,
        string deviceType,
        int defaultPort,
        string oid)
    {
        var json = $$"""
        {
          "profileId": "{{profileId}}",
          "name": "{{name}}",
          "vendor": "{{vendor}}",
          "deviceType": "{{deviceType}}",
          "snmpVersion": "v2c",
          "defaultPort": {{defaultPort}},
          "pollIntervalMs": 5000,
          "parameters": [
            { "id": "p", "name": "Param", "oid": "{{oid}}", "dataType": "integer" }
          ],
          "alarms": []
        }
        """;

        Assert.Throws<FormatException>(() => SnmpProfileParser.Parse(json));
    }

    [Fact]
    public void Mapper_MapsScaledParametersEnumMissingValues_AndAlarms()
    {
        var profile = SnmpProfileParser.Parse(LoadGenericMib2Json());
        var timestamp = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

        var paramById = profile.EffectiveParameters.ToDictionary(p => p.Id, StringComparer.Ordinal);

        // First sample: normal interface count (>0), uptime in centiseconds, operStatus = 1 ("up"), sysName missing.
        var normalValues = new Dictionary<string, object?>
        {
            [paramById["sysDescr"].Oid] = "Broadcast Switch",
            [paramById["sysUpTime"].Oid] = 12345u,
            [paramById["ifNumber"].Oid] = 4,
            [paramById["ifOperStatus1"].Oid] = 1
        };

        var normalResult = SnmpProfileMapper.Map(profile, "dev-snmp-1", normalValues, timestamp);
        var mappedNormal = normalResult.Parameters.ToDictionary(p => p.Id, StringComparer.Ordinal);

        Assert.Equal("Broadcast Switch", mappedNormal["sysDescr"].Value);
        Assert.True(mappedNormal["sysDescr"].IsValid);
        Assert.Equal(123.45, (double)mappedNormal["sysUpTime"].Value!, precision: 2);
        Assert.Equal("s", mappedNormal["sysUpTime"].Unit);
        Assert.Equal(4L, mappedNormal["ifNumber"].Value);
        Assert.Equal("up", mappedNormal["ifOperStatus1"].Value);
        Assert.False(mappedNormal["sysName"].IsValid);
        Assert.Null(mappedNormal["sysName"].Value);
        Assert.Empty(normalResult.ActiveAlarms);

        // Second sample: ifNumber == 0 triggers the declarative alarm.
        var alarmValues = new Dictionary<string, object?>
        {
            [paramById["ifNumber"].Oid] = 0
        };

        var alarmResult = SnmpProfileMapper.Map(profile, "dev-snmp-1", alarmValues, timestamp);
        var alarm = Assert.Single(alarmResult.ActiveAlarms);
        Assert.Equal("NO_INTERFACES", alarm.Code);
        Assert.Equal(AlarmSeverity.Warning, alarm.Severity);
        Assert.Equal(AlarmState.Active, alarm.State);
    }

    [Fact]
    public void AllBuiltInProfiles_ParseRoundTripAndEvaluateStandardRfcAlarms()
    {
        var profilesDir = Path.Combine(AppContext.BaseDirectory, "profiles");
        var files = Directory.GetFiles(profilesDir, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Assert.True(files.Length >= 5);

        var parser = new SnmpProfileParser();
        var loadedById = new Dictionary<string, SnmpProfile>(StringComparer.Ordinal);

        foreach (var file in files)
        {
            var json = File.ReadAllText(file);
            var profile = SnmpProfileParser.Parse(json);
            var encoded = parser.Encode(profile);
            ReadOnlyMemory<byte> buffer = encoded;

            Assert.True(parser.TryDecode(ref buffer, out var roundTripped));
            Assert.NotNull(roundTripped);
            Assert.Equal(profile.ProfileId, roundTripped!.ProfileId);

            loadedById[profile.ProfileId] = profile;
        }

        Assert.Contains("ups-rfc1628", loadedById.Keys);
        Assert.Contains("switch-ifmib", loadedById.Keys);
        Assert.Contains("host-resources-rfc2790", loadedById.Keys);

        // Evaluate UPS RFC 1628 alarm rules using OIDs loaded from JSON (no literal OIDs in C#).
        var ups = loadedById["ups-rfc1628"];
        var upsMetrics = ups.EffectiveMetrics.ToDictionary(m => m.Id, StringComparer.Ordinal);
        var values = new Dictionary<string, object?>
        {
            [upsMetrics["ups_battery_status"].Oid] = 2,
            [upsMetrics["ups_charge_remaining"].Oid] = 25,
            [upsMetrics["ups_battery_temp"].Oid] = 32,
            [upsMetrics["ups_output_source"].Oid] = 5,
            [upsMetrics["ups_alarms_present"].Oid] = 1
        };

        var mapped = SnmpProfileMapper.Map(ups, "ups-1", values, DateTimeOffset.UtcNow);
        var paramsById = mapped.Parameters.ToDictionary(p => p.Id, StringComparer.Ordinal);
        Assert.Equal("batteryNormal", paramsById["ups_battery_status"].Value);
        Assert.Equal("battery", paramsById["ups_output_source"].Value);

        var codes = mapped.ActiveAlarms.Select(a => a.Code).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("UPS_CHARGE_LOW", codes);
        Assert.Contains("UPS_ON_BATTERY", codes);
        Assert.Contains("UPS_ACTIVE_ALARM", codes);
        Assert.DoesNotContain("UPS_BATTERY_LOW", codes);
    }
}
