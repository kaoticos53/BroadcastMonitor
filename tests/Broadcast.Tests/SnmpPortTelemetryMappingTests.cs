using Broadcast.Core;
using Broadcast.Protocols.Snmp;

namespace Broadcast.Tests;

public sealed class SnmpPortTelemetryMappingTests
{
    private static string FindProfilesDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "profiles");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate profiles directory.");
    }

    [Fact]
    public void Map_SwitchIfMibProfile_MapsWalkSuffixWithOffsetAndCategory()
    {
        var json = File.ReadAllText(Path.Combine(FindProfilesDirectory(), "switch-ifmib.json"));
        var profile = SnmpProfileParser.Parse(json);

        var statusMetric = profile.EffectiveMetrics.Single(m => m.Id == "if_oper_status");
        var inErrMetric = profile.EffectiveMetrics.Single(m => m.Id == "if_in_errors");
        Assert.Equal(-1, statusMetric.PortIndexOffset);
        Assert.Equal("Network", statusMetric.Category);

        var values = new Dictionary<string, object?>
        {
            [$"{statusMetric.Oid}.1"] = 1,
            [$"{statusMetric.Oid}.4"] = 2,
            [$"{inErrMetric.Oid}.1"] = 0
        };

        var mapped = SnmpProfileMapper.Map(profile, "sw-1", values, DateTimeOffset.UtcNow);

        var p1 = mapped.Parameters.Single(p => p.Id == "if_oper_status.1");
        Assert.Equal(0, p1.PortIndex);
        Assert.Equal("Network", p1.Category);
        Assert.Equal("up", p1.Value);

        var p4 = mapped.Parameters.Single(p => p.Id == "if_oper_status.4");
        Assert.Equal(3, p4.PortIndex);
        Assert.Equal("Network", p4.Category);
        Assert.Equal("down", p4.Value);

        Assert.Contains(mapped.ActiveAlarms, a => a.Code == "PORT_LINK_DOWN");
    }

    [Fact]
    public void Map_LabSdiSfpProbeProfile_MapsOpticalSignalAndSyncMetrics()
    {
        var json = File.ReadAllText(Path.Combine(FindProfilesDirectory(), "lab-sdi-sfp-probe.json"));
        var profile = SnmpProfileParser.Parse(json);

        var optMetric = profile.EffectiveMetrics.Single(m => m.Id == "optical_rx_power");
        var crcMetric = profile.EffectiveMetrics.Single(m => m.Id == "sdi_crc_errors");
        var bitrateMetric = profile.EffectiveMetrics.Single(m => m.Id == "sdi_bitrate_mbps");
        var genlockMetric = profile.EffectiveMetrics.Single(m => m.Id == "genlock_status");

        var values = new Dictionary<string, object?>
        {
            [$"{optMetric.Oid}.1"] = -42,
            [$"{optMetric.Oid}.2"] = -185,
            [$"{crcMetric.Oid}.1"] = 3,
            [$"{bitrateMetric.Oid}.1"] = 2970,
            [genlockMetric.Oid] = 1
        };

        var mapped = SnmpProfileMapper.Map(profile, "probe-1", values, DateTimeOffset.UtcNow);

        var opt0 = mapped.Parameters.Single(p => p.Id == "optical_rx_power.1");
        Assert.Equal(0, opt0.PortIndex);
        Assert.Equal("Optical", opt0.Category);
        Assert.Equal(-4.2, opt0.Value);
        Assert.Equal("dBm", opt0.Unit);

        var crc0 = mapped.Parameters.Single(p => p.Id == "sdi_crc_errors.1");
        Assert.Equal(0, crc0.PortIndex);
        Assert.Equal("Signal", crc0.Category);

        var genlock = mapped.Parameters.Single(p => p.Id == "genlock_status");
        Assert.Null(genlock.PortIndex);
        Assert.Equal("Sync", genlock.Category);
        Assert.Equal("Locked", genlock.Value);

        Assert.Contains(mapped.ActiveAlarms, a => a.Code == "SFP_RX_LOW");
        Assert.Contains(mapped.ActiveAlarms, a => a.Code == "SDI_CRC_ERR");
    }

    [Fact]
    public void Map_GetWithExplicitPortIndexAndInvalidWalkSuffix_HandlesEdgeCasesSafely()
    {
        var profile = new SnmpProfile(
            ProfileId: "test-probe",
            Name: "Test Probe",
            Vendor: "Test",
            DeviceType: "SignalProbe",
            PollIntervalSeconds: 5,
            Metrics:
            [
                new SnmpMetricDefinition(
                    Id: "tx_power",
                    Name: "TX Power",
                    Oid: "9.9.9.1.0",
                    Mode: SnmpQueryMode.Get,
                    DataType: SnmpDataType.Double,
                    Scale: 0.1,
                    Unit: "dBm",
                    PortIndex: 2,
                    PortDirection: RouterPortDirection.Output,
                    Category: "Optical"),
                new SnmpMetricDefinition(
                    Id: "bad_walk",
                    Name: "Bad Walk",
                    Oid: "9.9.9.2",
                    Mode: SnmpQueryMode.Walk,
                    DataType: SnmpDataType.Integer,
                    PortIndexOffset: -5,
                    Category: "Signal")
            ]);

        var values = new Dictionary<string, object?>
        {
            ["9.9.9.1.0"] = -25,
            ["9.9.9.2.2"] = 10,
            ["9.9.9.2.abc"] = 20
        };

        var mapped = SnmpProfileMapper.Map(profile, "dev-1", values, DateTimeOffset.UtcNow);

        var tx = mapped.Parameters.Single(p => p.Id == "tx_power");
        Assert.Equal(2, tx.PortIndex);
        Assert.Equal(RouterPortDirection.Output, tx.PortDirection);
        Assert.Equal("Optical", tx.Category);
        Assert.Equal(-2.5, tx.Value);

        Assert.Null(mapped.Parameters.Single(p => p.Id == "bad_walk.2").PortIndex);
        Assert.Null(mapped.Parameters.Single(p => p.Id == "bad_walk.abc").PortIndex);
    }
}
