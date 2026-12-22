using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Broadcast.Contracts;

namespace Broadcast.Protocols.Snmp;

public sealed partial class SnmpProfileParser : IProtocolCodec<SnmpProfile>
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public ReadOnlyMemory<byte> Encode(SnmpProfile message)
    {
        ArgumentNullException.ThrowIfNull(message);
        Validate(message);
        return Encoding.UTF8.GetBytes(Serialize(message));
    }

    public bool TryDecode(ref ReadOnlyMemory<byte> buffer, out SnmpProfile? message)
    {
        message = null;
        if (buffer.IsEmpty)
        {
            return false;
        }

        var json = Encoding.UTF8.GetString(buffer.Span);
        message = Parse(json);
        buffer = ReadOnlyMemory<byte>.Empty;
        return true;
    }

    public static SnmpProfile Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new FormatException("SNMP profile JSON cannot be empty.");
        }

        SnmpProfile? profile;
        try
        {
            profile = JsonSerializer.Deserialize<SnmpProfile>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Invalid SNMP profile JSON: {ex.Message}", ex);
        }

        if (profile is null)
        {
            throw new FormatException("SNMP profile JSON deserialized to null.");
        }

        Validate(profile);
        return profile;
    }

    public static string Serialize(SnmpProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Validate(profile);
        return JsonSerializer.Serialize(profile, SerializerOptions);
    }

    private static void Validate(SnmpProfile profile)
    {
        RequireNonEmpty(profile.ProfileId, nameof(profile.ProfileId));
        RequireNonEmpty(profile.Name, nameof(profile.Name));
        RequireNonEmpty(profile.DeviceType, nameof(profile.DeviceType));

        var version = profile.EffectiveVersion.Trim();
        if (!string.Equals(version, "v1", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(version, "v2c", StringComparison.OrdinalIgnoreCase))
        {
            throw new FormatException(
                $"SNMP profile '{profile.ProfileId}' has unsupported version '{version}'; expected 'v1' or 'v2c'.");
        }

        if (profile.DefaultPort is < 1 or > 65535)
        {
            throw new FormatException(
                $"SNMP profile '{profile.ProfileId}' has invalid defaultPort {profile.DefaultPort}; expected 1..65535.");
        }

        if (profile.PollIntervalSeconds is <= 0)
        {
            throw new FormatException(
                $"SNMP profile '{profile.ProfileId}' has invalid pollIntervalSeconds {profile.PollIntervalSeconds}; expected > 0.");
        }

        if (profile.PollIntervalMs is <= 0)
        {
            throw new FormatException(
                $"SNMP profile '{profile.ProfileId}' has invalid pollIntervalMs {profile.PollIntervalMs}; expected > 0.");
        }

        if (profile.PollIntervalSeconds is null && profile.PollIntervalMs is null)
        {
            throw new FormatException(
                $"SNMP profile '{profile.ProfileId}' must specify pollIntervalSeconds or pollIntervalMs.");
        }

        var metricIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var metric in profile.EffectiveMetrics)
        {
            RequireNonEmpty(metric.Id, "metric.id");
            RequireNonEmpty(metric.Name, "metric.name");
            ValidateOidSyntax(metric.Oid, $"metric '{metric.Id}'");

            if (!metricIds.Add(metric.Id))
            {
                throw new FormatException(
                    $"SNMP profile '{profile.ProfileId}' contains duplicate metric id '{metric.Id}'.");
            }

            if (metric.AlarmRule is not null)
            {
                RequireNonEmpty(metric.AlarmRule.Threshold, $"metric '{metric.Id}'.alarmRule.threshold");
                RequireNonEmpty(metric.AlarmRule.Message, $"metric '{metric.Id}'.alarmRule.message");
            }
        }

        var paramIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parameter in profile.EffectiveParameters)
        {
            RequireNonEmpty(parameter.Id, "parameter.id");
            RequireNonEmpty(parameter.Name, "parameter.name");
            ValidateOidSyntax(parameter.Oid, $"parameter '{parameter.Id}'");

            if (!paramIds.Add(parameter.Id))
            {
                throw new FormatException(
                    $"SNMP profile '{profile.ProfileId}' contains duplicate parameter id '{parameter.Id}'.");
            }
        }

        var alarmIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var alarm in profile.EffectiveAlarms)
        {
            RequireNonEmpty(alarm.Id, "alarm.id");
            RequireNonEmpty(alarm.Code, "alarm.code");
            RequireNonEmpty(alarm.Message, "alarm.message");
            RequireNonEmpty(alarm.Threshold, "alarm.threshold");
            ValidateOidSyntax(alarm.Oid, $"alarm '{alarm.Id}'");

            if (!alarmIds.Add(alarm.Id))
            {
                throw new FormatException(
                    $"SNMP profile '{profile.ProfileId}' contains duplicate alarm id '{alarm.Id}'.");
            }
        }

        foreach (var trap in profile.EffectiveTraps)
        {
            ValidateOidSyntax(trap.TrapOid, "trap.trapOid");
            RequireNonEmpty(trap.AlarmCode, "trap.alarmCode");
            RequireNonEmpty(trap.MessageTemplate, "trap.messageTemplate");

            if (!string.IsNullOrWhiteSpace(trap.ClearTrapOid))
            {
                ValidateOidSyntax(trap.ClearTrapOid, "trap.clearTrapOid");
            }

            if (trap.VarbindMappings is not null)
            {
                foreach (var mapping in trap.VarbindMappings)
                {
                    ValidateOidSyntax(mapping.Oid, $"trap '{trap.AlarmCode}'.varbindMapping.oid");
                    RequireNonEmpty(mapping.Name, $"trap '{trap.AlarmCode}'.varbindMapping.name");
                }
            }
        }
    }

    private static void RequireNonEmpty(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new FormatException($"SNMP profile field '{fieldName}' cannot be empty.");
        }
    }

    private static void ValidateOidSyntax(string? oid, string context)
    {
        if (string.IsNullOrWhiteSpace(oid) || !OidSyntaxRegex().IsMatch(oid))
        {
            throw new FormatException($"SNMP OID '{oid}' for {context} is not syntactically valid.");
        }
    }

    [GeneratedRegex(@"^\.?(\d+\.)+\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex OidSyntaxRegex();
}
