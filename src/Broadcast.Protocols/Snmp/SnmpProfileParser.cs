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
        RequireNonEmpty(profile.Vendor, nameof(profile.Vendor));
        RequireNonEmpty(profile.DeviceType, nameof(profile.DeviceType));
        RequireNonEmpty(profile.SnmpVersion, nameof(profile.SnmpVersion));

        if (profile.DefaultPort is < 1 or > 65535)
        {
            throw new FormatException($"SNMP profile '{profile.ProfileId}' has invalid defaultPort {profile.DefaultPort}; expected 1..65535.");
        }

        if (profile.PollIntervalMs <= 0)
        {
            throw new FormatException($"SNMP profile '{profile.ProfileId}' has invalid pollIntervalMs {profile.PollIntervalMs}; expected > 0.");
        }

        if (profile.Parameters is null)
        {
            throw new FormatException($"SNMP profile '{profile.ProfileId}' parameters list cannot be null.");
        }

        var paramIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parameter in profile.Parameters)
        {
            RequireNonEmpty(parameter.Id, "parameter.id");
            RequireNonEmpty(parameter.Name, "parameter.name");
            ValidateOidSyntax(parameter.Oid, $"parameter '{parameter.Id}'");

            if (!paramIds.Add(parameter.Id))
            {
                throw new FormatException($"SNMP profile '{profile.ProfileId}' contains duplicate parameter id '{parameter.Id}'.");
            }
        }

        if (profile.Alarms is null)
        {
            throw new FormatException($"SNMP profile '{profile.ProfileId}' alarms list cannot be null.");
        }

        var alarmIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var alarm in profile.Alarms)
        {
            RequireNonEmpty(alarm.Id, "alarm.id");
            RequireNonEmpty(alarm.Code, "alarm.code");
            RequireNonEmpty(alarm.Message, "alarm.message");
            RequireNonEmpty(alarm.Threshold, "alarm.threshold");
            ValidateOidSyntax(alarm.Oid, $"alarm '{alarm.Id}'");

            if (!alarmIds.Add(alarm.Id))
            {
                throw new FormatException($"SNMP profile '{profile.ProfileId}' contains duplicate alarm id '{alarm.Id}'.");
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
