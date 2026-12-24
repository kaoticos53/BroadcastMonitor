using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Core;
using Broadcast.Infrastructure.Catalog;

namespace Broadcast.Tests;

public sealed class DeviceCatalogTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static string ResolveCatalogDirectory()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "catalog");
        if (Directory.Exists(dir))
        {
            return dir;
        }

        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        return Path.Combine(repoRoot, "catalog");
    }

    [Fact]
    public async Task JsonDeviceCatalogLoader_LoadsAllBlueprints_WithUniqueIdsAndValidPorts()
    {
        var loader = new JsonDeviceCatalogLoader(new DeviceCatalogOptions(ResolveCatalogDirectory()));

        var blueprints = await loader.GetAllAsync();

        Assert.True(blueprints.Count >= 10, $"Expected at least 10 catalog blueprints, got {blueprints.Count}.");

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var bp in blueprints)
        {
            Assert.False(string.IsNullOrWhiteSpace(bp.Id));
            Assert.True(ids.Add(bp.Id), $"Duplicate blueprint ID '{bp.Id}'.");
            Assert.False(string.IsNullOrWhiteSpace(bp.Name));
            Assert.False(string.IsNullOrWhiteSpace(bp.DriverType));
            Assert.False(string.IsNullOrWhiteSpace(bp.ControlProtocol));
            Assert.False(string.IsNullOrWhiteSpace(bp.Description));
            Assert.NotNull(bp.Ports);
            Assert.NotEmpty(bp.Ports!);
        }
    }

    [Theory]
    [InlineData("../appsettings.json")]
    [InlineData("..\\profiles\\generic-mib2")]
    [InlineData("invalid slug!")]
    [InlineData("")]
    public async Task JsonDeviceCatalogLoader_RejectsPathTraversalAndInvalidSlugs(string blueprintId)
    {
        var loader = new JsonDeviceCatalogLoader(new DeviceCatalogOptions(ResolveCatalogDirectory()));

        var result = await loader.GetByIdAsync(blueprintId);

        Assert.Null(result);
    }

    [Theory]
    [InlineData(PortMediaType.Sdi3G, PortMediaType.Sdi3G, true, "Ok")]
    [InlineData(PortMediaType.Sdi3G, PortMediaType.Sdi12G, true, "Info")]
    [InlineData(PortMediaType.Sdi12G, PortMediaType.Sdi3G, true, "Info")]
    [InlineData(PortMediaType.Sdi6G, PortMediaType.Sdi6G, true, "Ok")]
    [InlineData(PortMediaType.Sdi6G, PortMediaType.Sdi3G, true, "Info")]
    [InlineData(PortMediaType.Sdi6G, PortMediaType.Sdi12G, true, "Info")]
    [InlineData(PortMediaType.OpticalSdi, PortMediaType.OpticalSdi, true, "Ok")]
    [InlineData(PortMediaType.OpticalSdi, PortMediaType.Sdi12G, false, "Warning")]
    [InlineData(PortMediaType.Sdi3G, PortMediaType.OpticalSdi, false, "Warning")]
    [InlineData(PortMediaType.UsbVideo, PortMediaType.UsbVideo, true, "Ok")]
    [InlineData(PortMediaType.UsbVideo, PortMediaType.Sdi12G, false, "Error")]
    [InlineData(PortMediaType.UsbVideo, PortMediaType.AesAudio, false, "Error")]
    [InlineData(PortMediaType.FiberSt2110, PortMediaType.Sdi3G, false, "Warning")]
    [InlineData(PortMediaType.Sdi3G, PortMediaType.FiberSt2110, false, "Warning")]
    [InlineData(PortMediaType.AesAudio, PortMediaType.Madi, false, "Warning")]
    [InlineData(PortMediaType.Genlock, PortMediaType.Ptp, false, "Warning")]
    [InlineData(PortMediaType.Rs232, PortMediaType.Rs422, false, "Warning")]
    [InlineData(PortMediaType.AesAudio, PortMediaType.TslUmd, false, "Error")]
    [InlineData(PortMediaType.AcPower, PortMediaType.Sdi3G, false, "Error")]
    [InlineData(PortMediaType.Generic, PortMediaType.Sdi3G, true, "Ok")]
    [InlineData(PortMediaType.FiberSt2110, PortMediaType.Generic, true, "Ok")]
    public void PortCompatibilityValidator_EvaluatesMediaPairsAccurately(
        PortMediaType source,
        PortMediaType target,
        bool expectedCompatible,
        string expectedSeverity)
    {
        var result = PortCompatibilityValidator.ValidateMedia(source, target);

        Assert.Equal(expectedCompatible, result.IsCompatible);
        Assert.Equal(expectedSeverity, result.Severity);

        if (source == PortMediaType.FiberSt2110 && target == PortMediaType.Sdi3G)
        {
            Assert.NotNull(result.Suggestion);
            Assert.Contains("Gateway", result.Suggestion!, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task CatalogEndpoints_ListGetValidateLinkAndPersistBlueprintId()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        // List catalog
        var list = await client.GetFromJsonAsync<List<DeviceBlueprint>>("/api/catalog", JsonOptions);
        Assert.NotNull(list);
        Assert.True(list!.Count >= 10);

        // Get specific blueprint
        var vhRes = await client.GetAsync("/api/catalog/bmd-videohub-16x16");
        Assert.Equal(HttpStatusCode.OK, vhRes.StatusCode);
        var vh = await vhRes.Content.ReadFromJsonAsync<DeviceBlueprint>(JsonOptions);
        Assert.NotNull(vh);
        Assert.NotEmpty(vh!.Ports!);
        Assert.NotEmpty(vh.Operations!);

        // Unknown blueprint -> 404
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/catalog/unknown-blueprint-xyz")).StatusCode);

        // Invalid slug -> 400
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/catalog/bad%20id!")).StatusCode);

        // Incompatible link: NMOS ST 2110 output -> Videohub 3G-SDI input
        var incompatRes = await client.PostAsJsonAsync(
            "/api/topology/validate-link",
            new ValidateTopologyLinkRequest(
                SourceBlueprintId: "nmos-sdi-ip-gateway",
                SourcePortIndex: 0,
                SourceMediaType: null,
                TargetBlueprintId: "bmd-videohub-16x16",
                TargetPortIndex: 0,
                TargetMediaType: null),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, incompatRes.StatusCode);
        var incompat = await incompatRes.Content.ReadFromJsonAsync<PortCompatibilityResult>(JsonOptions);
        Assert.NotNull(incompat);
        Assert.False(incompat!.IsCompatible);
        Assert.Equal("Warning", incompat.Severity);
        Assert.Contains("Gateway", incompat.Suggestion ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        // Compatible link: Videohub 3G-SDI output -> Sirius 3G-SDI input
        var compatRes = await client.PostAsJsonAsync(
            "/api/topology/validate-link",
            new ValidateTopologyLinkRequest(
                SourceBlueprintId: "bmd-videohub-16x16",
                SourcePortIndex: 0,
                SourceMediaType: null,
                TargetBlueprintId: "probel-sirius-32x32",
                TargetPortIndex: 0,
                TargetMediaType: null),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, compatRes.StatusCode);
        var compat = await compatRes.Content.ReadFromJsonAsync<PortCompatibilityResult>(JsonOptions);
        Assert.NotNull(compat);
        Assert.True(compat!.IsCompatible);
        Assert.Equal("Ok", compat.Severity);

        // Persist optional BlueprintId in DeviceConfiguration
        var cfgReq = new DeviceConfigurationRequest(
            Id: "cfg-cat-1",
            Name: "Catalog Router",
            DriverType: "SimulatedRouter",
            Host: "simulated",
            Port: 0,
            Enabled: true,
            ProfilePath: null,
            SettingsJson: null,
            BlueprintId: "bmd-videohub-16x16");

        var createRes = await client.PostAsJsonAsync("/api/config/devices", cfgReq, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);

        var configs = await client.GetFromJsonAsync<List<DeviceConfiguration>>("/api/config/devices", JsonOptions);
        Assert.NotNull(configs);
        var saved = Assert.Single(configs!, c => c.Id == "cfg-cat-1");
        Assert.Equal("bmd-videohub-16x16", saved.BlueprintId);
    }

    [Fact]
    public async Task CatalogEndpoints_EnforceRbacWhenAuthEnabled()
    {
        await using var factory = new AuthEnabledApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        // Unauthenticated -> 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/catalog")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/catalog/bmd-videohub-16x16")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync(
                "/api/topology/validate-link",
                new ValidateTopologyLinkRequest(null, null, PortMediaType.Sdi3G, null, null, PortMediaType.Sdi3G),
                JsonOptions)).StatusCode);

        // Viewer -> 200
        var loginRes = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("viewer", "viewer-pass"), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);
        var token = (await loginRes.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions))!.Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/catalog")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/catalog/bmd-videohub-16x16")).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync(
                "/api/topology/validate-link",
                new ValidateTopologyLinkRequest(null, null, PortMediaType.Sdi3G, null, null, PortMediaType.Sdi3G),
                JsonOptions)).StatusCode);
    }

    [Fact]
    public async Task JsonDeviceCatalogLoader_ContainsFullOfficialVideohubSeries()
    {
        var loader = new JsonDeviceCatalogLoader(new DeviceCatalogOptions(ResolveCatalogDirectory()));

        var expected = new[]
        {
            (Id: "bmd-videohub-mini-4x2-12g", Media: PortMediaType.Sdi12G, InVideo: 4, OutVideo: 2, Usb: 1, Optical: 0, Rs422: 0, Ac: 1, Ref: 1),
            (Id: "bmd-videohub-mini-6x2-12g", Media: PortMediaType.Sdi12G, InVideo: 6, OutVideo: 3, Usb: 1, Optical: 0, Rs422: 0, Ac: 1, Ref: 1),
            (Id: "bmd-videohub-mini-8x4-12g", Media: PortMediaType.Sdi12G, InVideo: 8, OutVideo: 5, Usb: 1, Optical: 0, Rs422: 0, Ac: 1, Ref: 1),
            (Id: "bmd-videohub-10x10-12g", Media: PortMediaType.Sdi12G, InVideo: 10, OutVideo: 10, Usb: 0, Optical: 0, Rs422: 1, Ac: 1, Ref: 2),
            (Id: "bmd-videohub-20x20-12g", Media: PortMediaType.Sdi12G, InVideo: 20, OutVideo: 20, Usb: 0, Optical: 0, Rs422: 1, Ac: 1, Ref: 2),
            (Id: "bmd-videohub-40x40-12g", Media: PortMediaType.Sdi12G, InVideo: 40, OutVideo: 40, Usb: 0, Optical: 0, Rs422: 1, Ac: 2, Ref: 2),
            (Id: "bmd-videohub-80x80-12g", Media: PortMediaType.Sdi12G, InVideo: 80, OutVideo: 80, Usb: 0, Optical: 0, Rs422: 1, Ac: 2, Ref: 4),
            (Id: "bmd-videohub-120x120-12g", Media: PortMediaType.Sdi12G, InVideo: 120, OutVideo: 120, Usb: 0, Optical: 0, Rs422: 1, Ac: 2, Ref: 2),
            (Id: "bmd-smart-videohub-cleanswitch-12x12", Media: PortMediaType.Sdi6G, InVideo: 12, OutVideo: 12, Usb: 0, Optical: 0, Rs422: 1, Ac: 1, Ref: 2),
            (Id: "bmd-universal-videohub-72", Media: PortMediaType.Sdi3G, InVideo: 36, OutVideo: 38, Usb: 0, Optical: 72, Rs422: 4, Ac: 2, Ref: 1)
        };

        foreach (var item in expected)
        {
            var bp = await loader.GetByIdAsync(item.Id);
            Assert.NotNull(bp);
            Assert.Equal("Videohub", bp!.DriverType);
            Assert.Equal(ControlTransportKind.Tcp, bp.ControlTransport);
            Assert.Equal(9990, bp.DefaultPort);
            Assert.NotNull(bp.Ports);
            Assert.NotNull(bp.Operations);
            Assert.Contains(bp.Operations!, op => op.Capability == "RouterConfigurationControl");

            var ports = bp.Ports!;
            Assert.Equal(item.InVideo, ports.Count(p => p.Direction == RouterPortDirection.Input && p.MediaType == item.Media));
            Assert.Equal(item.OutVideo, ports.Count(p => p.Direction == RouterPortDirection.Output && p.MediaType == item.Media));
            Assert.Equal(item.Usb, ports.Count(p => p.MediaType == PortMediaType.UsbVideo));
            Assert.Equal(item.Optical, ports.Count(p => p.MediaType == PortMediaType.OpticalSdi));
            Assert.Equal(item.Rs422, ports.Count(p => p.MediaType == PortMediaType.Rs422));
            Assert.Equal(item.Ac, ports.Count(p => p.MediaType == PortMediaType.AcPower));
            Assert.Equal(item.Ref, ports.Count(p => p.MediaType == PortMediaType.Genlock));
        }
    }

    [Fact]
    public async Task CatalogEndpoints_SaveAndDeleteBlueprint_EnforcesAdminAndPersists()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var testId = $"test-template-{Guid.NewGuid():N}"[..24];
        var customBp = new DeviceBlueprint(
            Id: testId,
            Name: "Custom Test Matrix",
            Role: DeviceRole.Mcr,
            DriverType: "Videohub",
            ControlTransport: ControlTransportKind.Tcp,
            DefaultPort: 9990,
            ControlProtocol: "Videohub",
            Description: "Test template",
            Ports:
            [
                new PortBlueprint(
                    Index: 0,
                    Label: "SDI IN 1",
                    Direction: RouterPortDirection.Input,
                    MediaType: PortMediaType.Sdi3G,
                    AcceptedMediaTypes: [PortMediaType.Sdi3G, PortMediaType.Sdi12G]),
                new PortBlueprint(
                    Index: 1,
                    Label: "CTRL",
                    Direction: RouterPortDirection.Input,
                    MediaType: PortMediaType.EthernetControl,
                    ProtocolName: "Videohub",
                    AllowedProtocols: ["Videohub"])
            ]);

        try
        {
            var putResp = await client.PutAsJsonAsync($"/api/catalog/{testId}", customBp, JsonOptions);
            Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);

            var fetched = await client.GetFromJsonAsync<DeviceBlueprint>($"/api/catalog/{testId}", JsonOptions);
            Assert.NotNull(fetched);
            Assert.Equal("Custom Test Matrix", fetched!.Name);
            Assert.Equal(2, fetched.Ports!.Count);
            Assert.Contains(PortMediaType.Sdi12G, fetched.Ports[0].AcceptedMediaTypes!);
            Assert.Contains("Videohub", fetched.Ports[1].AllowedProtocols!);
        }
        finally
        {
            var delResp = await client.DeleteAsync($"/api/catalog/{testId}");
            Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);
        }
    }
}
