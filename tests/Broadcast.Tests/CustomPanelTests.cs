using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Core;

namespace Broadcast.Tests;

public sealed class CustomPanelTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task CustomPanelEndpoints_SaveInstantiateTemplateRemapDeviceAndDelete()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var template = new CustomPanelDefinition(
            Id: "tpl-ups-monitor",
            Name: "UPS Standard Template",
            Scope: PanelScope.Device,
            LayoutMode: PanelLayoutMode.Canvas,
            BlueprintId: "ups-mcr-rfc1628",
            IsTemplate: true,
            Widgets:
            [
                new CustomWidgetDefinition(
                    Id: "w-temp",
                    Type: CustomWidgetType.KpiGauge,
                    Title: "Battery Temp",
                    Binding: new CustomWidgetBinding(DeviceId: "tpl-dev", ParameterId: "ups_battery_temp"),
                    X: 32,
                    Y: 32,
                    Width: 260,
                    Height: 160,
                    WarningThreshold: 40,
                    CriticalThreshold: 50,
                    Unit: "°C")
            ]);

        var putResp = await client.PutAsJsonAsync("/api/panels/tpl-ups-monitor", template, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);

        var instResp = await client.PostAsync(
            "/api/panels/tpl-ups-monitor/instantiate?deviceId=ups-mcr-1&name=UPS%20MCR%201",
            content: null);
        Assert.Equal(HttpStatusCode.Created, instResp.StatusCode);

        var instance = await instResp.Content.ReadFromJsonAsync<CustomPanelDefinition>(JsonOptions);
        Assert.NotNull(instance);
        Assert.False(instance!.IsTemplate);
        Assert.Equal("ups-mcr-1", instance.DeviceId);
        Assert.Equal(PanelLayoutMode.Canvas, instance.LayoutMode);
        Assert.Single(instance.Widgets!);
        Assert.Equal("ups-mcr-1", instance.Widgets![0].Binding.DeviceId);

        var forDevice = await client.GetFromJsonAsync<List<CustomPanelDefinition>>(
            "/api/panels?deviceId=ups-mcr-1",
            JsonOptions);
        Assert.NotNull(forDevice);
        Assert.Single(forDevice!);

        var delResp = await client.DeleteAsync($"/api/panels/{instance.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);
    }

    [Fact]
    public async Task CustomPanelEndpoints_PersistInfraAndMcrWidgetTypes()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var panel = new CustomPanelDefinition(
            Id: "panel-mcr-pack",
            Name: "MCR Pack",
            Scope: PanelScope.Global,
            LayoutMode: PanelLayoutMode.Canvas,
            Widgets:
            [
                new CustomWidgetDefinition("w1", CustomWidgetType.GroupFrame, "Rack B1", new CustomWidgetBinding()),
                new CustomWidgetDefinition("w2", CustomWidgetType.SectionHeader, "Control", new CustomWidgetBinding(), TextSize: "lg", TextAlign: "center"),
                new CustomWidgetDefinition("w3", CustomWidgetType.ClockWidget, "UTC", new CustomWidgetBinding(), TimezoneMode: "Utc", ShowSeconds: true, ShowDate: true),
                new CustomWidgetDefinition("w4", CustomWidgetType.NavLinkButton, "Ir a Signal Flow", new CustomWidgetBinding(NavTargetView: "topology")),
                new CustomWidgetDefinition("w5", CustomWidgetType.HealthHeartbeat, "Latido", new CustomWidgetBinding(DeviceId: "dev-1")),
                new CustomWidgetDefinition("w6", CustomWidgetType.SignalPathMini, "Ruta PGM", new CustomWidgetBinding(DeviceId: "dev-1", PortIndex: 0, PortDirection: "Output")),
                new CustomWidgetDefinition("w7", CustomWidgetType.PowerSummary, "UPS", new CustomWidgetBinding(DeviceId: "ups-1")),
                new CustomWidgetDefinition("w8", CustomWidgetType.SwitchPortStrip, "Switch", new CustomWidgetBinding(DeviceId: "sw-1", PortPrefix: "ifOperStatus_", PortCount: 24, CriticalPorts: [1, 2])),
                new CustomWidgetDefinition("w9", CustomWidgetType.DualAreaChart, "Tráfico", new CustomWidgetBinding(DeviceId: "sw-1", ParameterId: "rx_mbps", SecondaryDeviceId: "sw-1", SecondaryParameterId: "tx_mbps"))
            ]);

        var putResp = await client.PutAsJsonAsync("/api/panels/panel-mcr-pack", panel, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);

        var loaded = await client.GetFromJsonAsync<CustomPanelDefinition>("/api/panels/panel-mcr-pack", JsonOptions);
        Assert.NotNull(loaded);
        Assert.Equal(9, loaded!.Widgets!.Count);
        Assert.Equal(CustomWidgetType.DualAreaChart, loaded.Widgets[8].Type);
        Assert.Equal("tx_mbps", loaded.Widgets[8].Binding.SecondaryParameterId);
    }
}
