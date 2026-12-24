using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Broadcast.Api.Models;
using Broadcast.Core;
using Broadcast.Protocols.Snmp;

namespace Broadcast.Tests;

public sealed class MibParserAndApiTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private const string SampleVendorMib = """
        BROADCAST-SAMPLE-MIB DEFINITIONS ::= BEGIN
        -- Vendor root under enterprises.99999
        vendorRoot OBJECT IDENTIFIER ::= { enterprises 99999 }
        systemGroup OBJECT IDENTIFIER ::= { vendorRoot 1 }

        chassisTemp OBJECT-TYPE
            SYNTAX Integer32
            UNITS "C"
            MAX-ACCESS read-only
            STATUS current
            DESCRIPTION "Chassis temperature in Celsius."
            ::= { systemGroup 1 }

        psuStatus OBJECT-TYPE
            SYNTAX INTEGER { ok(1), warning(2), failed(3) }
            MAX-ACCESS read-only
            STATUS current
            DESCRIPTION "Power supply health."
            ::= { systemGroup 2 }

        sfpTable OBJECT-TYPE
            SYNTAX SEQUENCE OF SfpEntry
            MAX-ACCESS not-accessible
            STATUS current
            DESCRIPTION "SFP optical ports."
            ::= { vendorRoot 2 }

        sfpEntry OBJECT-TYPE
            SYNTAX SfpEntry
            MAX-ACCESS not-accessible
            STATUS current
            INDEX { sfpIndex }
            ::= { sfpTable 1 }

        sfpRxPower OBJECT-TYPE
            SYNTAX Integer32
            UNITS "dBm"
            MAX-ACCESS read-only
            STATUS current
            DESCRIPTION "Optical RX power."
            ::= { sfpEntry 2 }

        psuFailureTrap NOTIFICATION-TYPE
            OBJECTS { psuStatus }
            STATUS current
            DESCRIPTION "PSU failed trap."
            ::= { vendorRoot 10 }
        END
        """;

    [Fact]
    public void MibParser_ResolvesScalarsEnumsTableColumnsAndNotifications()
    {
        var result = MibParser.Parse(SampleVendorMib);

        Assert.Contains("BROADCAST-SAMPLE-MIB", result.Modules);
        Assert.Empty(result.Warnings);

        var temp = Assert.Single(result.Nodes, n => n.Name == "chassisTemp");
        Assert.Equal("1.3.6.1.4.1.99999.1.1.0", temp.Oid);
        Assert.Equal(MibObjectKind.Scalar, temp.Kind);
        Assert.Equal(SnmpQueryMode.Get, temp.SuggestedQueryMode);
        Assert.Equal(SnmpDataType.Integer, temp.SuggestedDataType);
        Assert.Equal("C", temp.Unit);

        var psu = Assert.Single(result.Nodes, n => n.Name == "psuStatus");
        Assert.Equal("1.3.6.1.4.1.99999.1.2.0", psu.Oid);
        Assert.Equal(SnmpDataType.Enum, psu.SuggestedDataType);
        Assert.NotNull(psu.EnumMap);
        Assert.Equal("failed", psu.EnumMap!["3"]);

        var sfpRx = Assert.Single(result.Nodes, n => n.Name == "sfpRxPower");
        Assert.Equal("1.3.6.1.4.1.99999.2.1.2", sfpRx.Oid);
        Assert.Equal(MibObjectKind.Column, sfpRx.Kind);
        Assert.Equal(SnmpQueryMode.Walk, sfpRx.SuggestedQueryMode);

        var trap = Assert.Single(result.Nodes, n => n.Name == "psuFailureTrap");
        Assert.Equal("1.3.6.1.4.1.99999.10", trap.Oid);
        Assert.Equal(MibObjectKind.Notification, trap.Kind);
    }

    [Fact]
    public async Task MibParseAndSaveProfileEndpoints_ParseMibAndPersistProfile()
    {
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var parseResp = await client.PostAsJsonAsync(
            "/api/config/mibs/parse",
            new ParseMibsRequest([new MibFilePayload("sample.mib", SampleVendorMib)]),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, parseResp.StatusCode);

        var parsed = await parseResp.Content.ReadFromJsonAsync<MibParseResult>(JsonOptions);
        Assert.NotNull(parsed);
        Assert.Contains(parsed!.Nodes, n => n.Name == "psuStatus");

        var profileId = $"mib-test-{Guid.NewGuid():N}"[..20];
        var profile = new SnmpProfile(
            ProfileId: profileId,
            Name: "Test Vendor MIB Profile",
            DeviceType: "OpticalGateway",
            Vendor: "BroadcastSample",
            Version: "v2c",
            DefaultPort: 161,
            PollIntervalSeconds: 10,
            Metrics:
            [
                new SnmpMetricDefinition(
                    Id: "psu_status",
                    Name: "PSU Status",
                    Oid: "1.3.6.1.4.1.99999.1.2.0",
                    Mode: SnmpQueryMode.Get,
                    DataType: SnmpDataType.Enum,
                    EnumMap: new Dictionary<string, string> { ["1"] = "ok", ["3"] = "failed" },
                    AlarmRule: new SnmpAlarmRule(SnmpAlarmCondition.Equals, "3", AlarmSeverity.Critical, "PSU failed"))
            ]);

        try
        {
            var saveResp = await client.PutAsJsonAsync($"/api/config/profiles/{profileId}", profile, JsonOptions);
            Assert.Equal(HttpStatusCode.OK, saveResp.StatusCode);

            var profiles = await client.GetFromJsonAsync<List<SnmpProfileSummaryDto>>("/api/config/profiles", JsonOptions);
            Assert.NotNull(profiles);
            Assert.Contains(profiles!, p => p.ProfileId == profileId);
        }
        finally
        {
            var delResp = await client.DeleteAsync($"/api/config/profiles/{profileId}");
            Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);
        }
    }

    [Fact]
    public async Task MibParser_SupportsTextualConventionsMissingImportsAndPersistentBaseLibrary()
    {
        const string baseMib = """
            VENDOR-BASE-MIB DEFINITIONS ::= BEGIN
            vendorRoot MODULE-IDENTITY
                LAST-UPDATED "202612240000Z"
                ORGANIZATION "Vendor"
                CONTACT-INFO "support"
                DESCRIPTION "Root"
                ::= { enterprises 88888 }

            PortHealth ::= TEXTUAL-CONVENTION
                STATUS current
                DESCRIPTION "Port health enum"
                SYNTAX INTEGER { healthy(1), degraded(2), fault(3) }
            END
            """;

        const string childMib = """
            VENDOR-CARD-MIB DEFINITIONS ::= BEGIN
            IMPORTS
                vendorRoot, PortHealth FROM VENDOR-BASE-MIB
                MISSING-BASE-MIB-SYM FROM MISSING-BASE-MIB;

            cardHealth OBJECT-TYPE
                SYNTAX PortHealth
                MAX-ACCESS read-only
                STATUS current
                DESCRIPTION "Card health."
                ::= { vendorRoot 5 }
            END
            """;

        // Parsing child alone reports missing base modules
        var solo = MibParser.Parse(childMib);
        Assert.Contains("VENDOR-BASE-MIB", solo.MissingModules!);
        Assert.Contains("MISSING-BASE-MIB", solo.MissingModules!);

        // Saving VENDOR-BASE-MIB in /mibs library resolves childMib automatically via API
        await using var factory = new BroadcastApiFactory();
        await factory.InitializeAsync();
        using var client = factory.CreateClient();

        var baseFileName = $"vendor-base-{Guid.NewGuid():N}.mib"[..28];
        var unrelatedFileName = $"unrelated-{Guid.NewGuid():N}.mib"[..28];
        const string unrelatedMib = """
            UNRELATED-OTHER-MIB DEFINITIONS ::= BEGIN
            otherRoot OBJECT IDENTIFIER ::= { enterprises 77777 }
            END
            """;

        try
        {
            var libSave = await client.PostAsJsonAsync(
                "/api/config/mibs/library",
                new ParseMibsRequest([
                    new MibFilePayload(baseFileName, baseMib),
                    new MibFilePayload(unrelatedFileName, unrelatedMib)
                ]),
                JsonOptions);
            Assert.Equal(HttpStatusCode.OK, libSave.StatusCode);

            var parseResp = await client.PostAsJsonAsync(
                "/api/config/mibs/parse",
                new ParseMibsRequest([new MibFilePayload("card.mib", childMib)]),
                JsonOptions);
            Assert.Equal(HttpStatusCode.OK, parseResp.StatusCode);

            var parsed = await parseResp.Content.ReadFromJsonAsync<MibParseResult>(JsonOptions);
            Assert.NotNull(parsed);
            Assert.DoesNotContain("VENDOR-BASE-MIB", parsed!.MissingModules!);
            Assert.Contains("MISSING-BASE-MIB", parsed.MissingModules!);
            // Unrelated MIB in /mibs must NOT be loaded or parsed
            Assert.DoesNotContain("UNRELATED-OTHER-MIB", parsed.Modules);

            var cardHealth = Assert.Single(parsed.Nodes, n => n.Name == "cardHealth");
            Assert.Equal("1.3.6.1.4.1.88888.5.0", cardHealth.Oid);
            Assert.Equal(SnmpDataType.Enum, cardHealth.SuggestedDataType);
            Assert.Equal("fault", cardHealth.EnumMap!["3"]);
        }
        finally
        {
            await client.DeleteAsync($"/api/config/mibs/library/{baseFileName}");
            await client.DeleteAsync($"/api/config/mibs/library/{unrelatedFileName}");
        }
    }
}
