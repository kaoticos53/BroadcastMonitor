using System.Text.Json;
using Broadcast.Core;
using Broadcast.Protocols.EmberPlus;
using Broadcast.Protocols.HyperDeck;
using Broadcast.Protocols.Prtp;
using Broadcast.Protocols.Swp08;
using Broadcast.Protocols.TslUmd;
using Broadcast.Protocols.Videohub;

namespace Broadcast.Infrastructure.Runtime;

public static class SimulatedEndpointAllocator
{
    public const string LoopbackPrefix = "127.0.10.";
    public const int DefaultNmosSimulatedPort = 8010;
    public const int DefaultSnmpSimulatedPort = 16100;

    public static bool SupportsProtocolSimulation(string driverType) =>
        MapDriverTypeToDaemonProtocol(driverType) is not null;

    public static string? MapDriverTypeToDaemonProtocol(string? driverType)
    {
        if (string.IsNullOrWhiteSpace(driverType))
        {
            return null;
        }

        return driverType.Trim().ToLowerInvariant() switch
        {
            "videohub" => "Videohub",
            "swp08" => "Swp08",
            "tslumd" => "TslUmd",
            "hyperdeck" => "HyperDeck",
            "nmos" => "Nmos",
            "emberplus" => "EmberPlus",
            "prtp" => "Prtp",
            "snmpg" or "snmpreal" or "snmpg2" or "snmpgeneric" => "Snmp",
            _ => null
        };
    }

    public static int GetDefaultSimulatedPort(string driverType) =>
        driverType.Trim().ToLowerInvariant() switch
        {
            "videohub" => VideohubConstants.DefaultPort,
            "hyperdeck" => HyperDeckConstants.DefaultPort,
            "tslumd" => TslUmdConstants.DefaultPort,
            "swp08" => Swp08Constants.DefaultPort,
            "nmos" => DefaultNmosSimulatedPort,
            "emberplus" => S101Constants.DefaultPort,
            "prtp" => PrtpCodec.DefaultPort,
            "snmpgeneric" => DefaultSnmpSimulatedPort,
            _ => 0
        };

    public static (string Host, int Port) ResolveEndpoint(
        DeviceConfiguration target,
        IReadOnlyList<DeviceConfiguration> existingConfigs)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(existingConfigs);

        var port = target.SimulatedPort is > 0
            ? target.SimulatedPort.Value
            : GetDefaultSimulatedPort(target.DriverType);

        if (!string.IsNullOrWhiteSpace(target.SimulatedHost))
        {
            return (target.SimulatedHost.Trim(), port);
        }

        var usedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var existing in existingConfigs)
        {
            if (string.Equals(existing.Id, target.Id, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(existing.SimulatedHost))
            {
                usedHosts.Add(existing.SimulatedHost.Trim());
            }
        }

        for (var octet = 1; octet <= 254; octet++)
        {
            var candidate = $"{LoopbackPrefix}{octet}";
            if (!usedHosts.Contains(candidate))
            {
                return (candidate, port);
            }
        }

        throw new InvalidOperationException("No free loopback addresses remain in 127.0.10.1-254.");
    }

    public static string? BuildSimulatorOptionsJson(DeviceConfiguration config, DeviceBlueprint? blueprint)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (!string.IsNullOrWhiteSpace(config.SimulatorSettingsJson))
        {
            return config.SimulatorSettingsJson.Trim();
        }

        if (!string.IsNullOrWhiteSpace(blueprint?.SimulatorDefaults?.DefaultSimulatorSettingsJson))
        {
            return blueprint.SimulatorDefaults.DefaultSimulatorSettingsJson.Trim();
        }

        var protocol = MapDriverTypeToDaemonProtocol(config.DriverType);
        switch (protocol)
        {
            case "Videohub":
            {
                var options = new Dictionary<string, object?>();
                if (blueprint?.Ports is { Count: > 0 } ports)
                {
                    var inputs = ports.Count(p => p.Direction == RouterPortDirection.Input && IsVideoMedia(p.MediaType));
                    var monOutputs = ports.Count(p => p.Direction == RouterPortDirection.Output && IsMonitoringPort(p));
                    var outputs = ports.Count(p => p.Direction == RouterPortDirection.Output && IsVideoMedia(p.MediaType) && !IsMonitoringPort(p));
                    var serials = ports.Count(p => p.Direction == RouterPortDirection.Output && p.MediaType == PortMediaType.Rs422);

                    options["modelName"] = string.IsNullOrWhiteSpace(blueprint.Name) ? config.Name : blueprint.Name;
                    options["videoInputs"] = Math.Max(1, inputs);
                    options["videoOutputs"] = Math.Max(1, outputs);
                    options["monitoringOutputs"] = monOutputs;
                    options["serialPorts"] = serials;
                }
                else
                {
                    options["modelName"] = config.Name;
                    options["videoInputs"] = 12;
                    options["videoOutputs"] = 12;
                }

                return JsonSerializer.Serialize(options);
            }

            case "Swp08":
            case "TslUmd":
            case "Nmos":
                return string.IsNullOrWhiteSpace(config.SettingsJson) ? null : config.SettingsJson.Trim();

            case "HyperDeck":
                return JsonSerializer.Serialize(new Dictionary<string, object?>
                {
                    ["modelName"] = blueprint?.Name ?? config.Name
                });

            case "Snmp":
            {
                var snmpOptions = new Dictionary<string, object?>
                {
                    ["profilePath"] = string.IsNullOrWhiteSpace(config.ProfilePath)
                        ? "generic-mib2.json"
                        : config.ProfilePath.Trim(),
                    ["community"] = ExtractStringSetting(config.SettingsJson, "community") ?? "public"
                };
                return JsonSerializer.Serialize(snmpOptions);
            }

            default:
                return string.IsNullOrWhiteSpace(config.SettingsJson) ? null : config.SettingsJson.Trim();
        }
    }

    private static string? ExtractStringSetting(string? settingsJson, string key)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(settingsJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase) &&
                        prop.Value.ValueKind == JsonValueKind.String)
                    {
                        var val = prop.Value.GetString();
                        return string.IsNullOrWhiteSpace(val) ? null : val.Trim();
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Ignore malformed JSON.
        }

        return null;
    }

    private static bool IsVideoMedia(PortMediaType media) =>
        media is PortMediaType.Sdi3G or PortMediaType.Sdi6G or PortMediaType.Sdi12G or PortMediaType.OpticalSdi or PortMediaType.FiberSt2110;

    private static bool IsMonitoringPort(PortBlueprint port) =>
        port.Label.StartsWith("MON ", StringComparison.OrdinalIgnoreCase) ||
        (port.ProtocolName?.Contains("Monitoring", StringComparison.OrdinalIgnoreCase) ?? false);
}
