using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Core;
using Broadcast.Drivers.Snmp;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Profiles;
using Broadcast.Infrastructure.Runtime;
using Broadcast.Infrastructure.Scheduling;

namespace Broadcast.Tests;

public sealed class MultiProtocolDeviceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task DriverFactory_CreatesAuxiliarySnmpDriver_WhenNonSnmpDeviceHasProfilePath()
    {
        var profilesDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "profiles"));
        if (!Directory.Exists(profilesDir))
        {
            profilesDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "profiles"));
        }

        using var eventBus = new InMemoryEventBus();
        await using var scheduler = new PollingScheduler();
        var factory = new DriverFactory(
            eventBus,
            scheduler,
            new SnmpProfileLoader(),
            new DriverFactoryOptions(profilesDir));

        var cfg = new DeviceConfiguration(
            Id: "mtx-multi-1",
            Name: "Matrix With SNMP",
            DriverType: "Videohub",
            Host: "127.0.0.1",
            Port: 9990,
            Enabled: true,
            ProfilePath: "ups-rfc1628.json",
            SettingsJson: """{"snmpPort":1161,"snmpCommunity":"broadcast","portProtocols":{"0":["Videohub","SNMPv2c"]}}""");

        var primary = factory.Create(cfg);
        Assert.Equal("Videohub", primary.Device.Protocol);

        var aux = factory.CreateAuxiliarySnmpDriver(cfg);
        Assert.NotNull(aux);
        Assert.IsType<SnmpGenericDriver>(aux);
        Assert.Equal("mtx-multi-1", aux!.Device.Id);
        Assert.Equal("SNMP", aux.Device.Protocol);
        Assert.Equal("127.0.0.1:1161", aux.Device.Endpoint);
    }

    [Fact]
    public async Task DeviceManager_RunsPrimaryAndAuxiliarySnmpUnderSingleDeviceId()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var resp = await client.PostAsJsonAsync(
            "/api/config/devices",
            new DeviceConfigurationRequest(
                Id: "router-with-snmp",
                Name: "Router + SNMP",
                DriverType: "Videohub",
                Host: "127.0.0.1",
                Port: 19990,
                Enabled: true,
                ProfilePath: "generic-mib2.json",
                SettingsJson: """{"snmpPort":11161,"snmpCommunity":"public"}"""),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);

        var devices = await client.GetFromJsonAsync<List<DeviceSummaryDto>>("/api/devices", JsonOptions);
        Assert.NotNull(devices);
        var created = Assert.Single(devices!, d => d.Id == "router-with-snmp");
        Assert.Equal("Videohub", created.Protocol);
        Assert.Contains("RouterControl", created.Capabilities);
    }
}
