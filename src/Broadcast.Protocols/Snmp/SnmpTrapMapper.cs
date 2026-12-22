using System.Globalization;
using Broadcast.Contracts;
using Broadcast.Core;

namespace Broadcast.Protocols.Snmp;

public sealed record SnmpTrapMappingResult(
    bool Matched,
    Alarm? RaisedAlarm,
    string? ClearedAlarmId,
    IReadOnlyList<Parameter> Parameters);

public static class SnmpTrapMapper
{
    public static SnmpTrapMappingResult Map(
        SnmpProfile profile,
        string deviceId,
        string trapOid,
        IReadOnlyList<SnmpVariable> variables,
        DateTimeOffset timestamp)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(trapOid);
        ArgumentNullException.ThrowIfNull(variables);

        var normalizedTrapOid = NormalizeOid(trapOid);
        SnmpTrapDefinition? matchedDef = null;
        var isClear = false;

        foreach (var def in profile.EffectiveTraps)
        {
            if (string.Equals(NormalizeOid(def.TrapOid), normalizedTrapOid, StringComparison.Ordinal))
            {
                matchedDef = def;
                isClear = false;
                break;
            }

            if (!string.IsNullOrWhiteSpace(def.ClearTrapOid) &&
                string.Equals(NormalizeOid(def.ClearTrapOid), normalizedTrapOid, StringComparison.Ordinal))
            {
                matchedDef = def;
                isClear = true;
                break;
            }
        }

        if (matchedDef is null)
        {
            return new SnmpTrapMappingResult(false, null, null, Array.Empty<Parameter>());
        }

        var resolvedValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var parameters = new List<Parameter>();

        if (matchedDef.VarbindMappings is not null)
        {
            foreach (var mapping in matchedDef.VarbindMappings)
            {
                var matchedVar = FindMatchingVariable(variables, mapping.Oid);
                if (matchedVar is null)
                {
                    continue;
                }

                var textValue = Convert.ToString(matchedVar.Value, CultureInfo.InvariantCulture) ?? string.Empty;
                resolvedValues[mapping.Name] = textValue;

                if (!string.IsNullOrWhiteSpace(mapping.ParameterId))
                {
                    parameters.Add(new Parameter(
                        DeviceId: deviceId,
                        Id: mapping.ParameterId,
                        Name: mapping.Name,
                        Value: matchedVar.Value,
                        Timestamp: timestamp,
                        Unit: mapping.Unit,
                        IsValid: matchedVar.Value is not null));
                }
            }
        }

        var alarmId = BuildAlarmId(deviceId, matchedDef, resolvedValues);
        if (isClear)
        {
            return new SnmpTrapMappingResult(true, null, alarmId, parameters);
        }

        var message = RenderTemplate(matchedDef.MessageTemplate, resolvedValues);
        var alarm = Alarm.Raise(
            id: alarmId,
            deviceId: deviceId,
            code: matchedDef.AlarmCode,
            severity: matchedDef.Severity,
            message: message,
            raisedAt: timestamp);

        return new SnmpTrapMappingResult(true, alarm, null, parameters);
    }

    private static string BuildAlarmId(
        string deviceId,
        SnmpTrapDefinition def,
        IReadOnlyDictionary<string, string> resolvedValues)
    {
        if (!string.IsNullOrWhiteSpace(def.InstanceVarbind) &&
            resolvedValues.TryGetValue(def.InstanceVarbind, out var instance) &&
            !string.IsNullOrWhiteSpace(instance))
        {
            return $"{deviceId}:trap:{def.AlarmCode}:{instance}";
        }

        return $"{deviceId}:trap:{def.AlarmCode}";
    }

    private static string RenderTemplate(string template, IReadOnlyDictionary<string, string> values)
    {
        var result = template;
        foreach (var (name, value) in values)
        {
            result = result.Replace("{" + name + "}", value, StringComparison.OrdinalIgnoreCase);
        }

        return result;
    }

    private static SnmpVariable? FindMatchingVariable(IReadOnlyList<SnmpVariable> variables, string mappingOid)
    {
        var target = NormalizeOid(mappingOid);
        var prefix = target + ".";

        foreach (var variable in variables)
        {
            var actual = NormalizeOid(variable.Oid);
            if (string.Equals(actual, target, StringComparison.Ordinal) ||
                actual.StartsWith(prefix, StringComparison.Ordinal))
            {
                return variable;
            }
        }

        return null;
    }

    private static string NormalizeOid(string oid) => oid.Trim().TrimStart('.');
}
