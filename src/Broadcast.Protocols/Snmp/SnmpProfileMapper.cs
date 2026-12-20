using System.Globalization;
using Broadcast.Core;

namespace Broadcast.Protocols.Snmp;

public sealed record SnmpMappingResult(
    IReadOnlyList<Parameter> Parameters,
    IReadOnlyList<Alarm> ActiveAlarms);

public static class SnmpProfileMapper
{
    public static SnmpMappingResult Map(
        SnmpProfile profile,
        string deviceId,
        IReadOnlyDictionary<string, object?> oidValues,
        DateTimeOffset timestamp)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentNullException.ThrowIfNull(oidValues);

        var parameters = new List<Parameter>(profile.Parameters.Count);
        foreach (var def in profile.Parameters)
        {
            if (!oidValues.TryGetValue(def.Oid, out var rawValue) || rawValue is null)
            {
                parameters.Add(new Parameter(
                    DeviceId: deviceId,
                    Id: def.Id,
                    Name: def.Name,
                    Value: null,
                    Timestamp: timestamp,
                    Unit: def.Unit,
                    IsValid: false));
                continue;
            }

            var (mappedValue, isValid) = ConvertValue(def, rawValue);
            parameters.Add(new Parameter(
                DeviceId: deviceId,
                Id: def.Id,
                Name: def.Name,
                Value: mappedValue,
                Timestamp: timestamp,
                Unit: def.Unit,
                IsValid: isValid));
        }

        var alarms = new List<Alarm>();
        foreach (var def in profile.Alarms)
        {
            if (!oidValues.TryGetValue(def.Oid, out var rawValue) || rawValue is null)
            {
                continue;
            }

            if (EvaluateCondition(rawValue, def.Condition, def.Threshold))
            {
                alarms.Add(Alarm.Raise(
                    id: $"{deviceId}:{def.Id}",
                    deviceId: deviceId,
                    code: def.Code,
                    severity: def.Severity,
                    message: def.Message,
                    raisedAt: timestamp));
            }
        }

        return new SnmpMappingResult(parameters, alarms);
    }

    private static (object? Value, bool IsValid) ConvertValue(SnmpParameterDefinition def, object rawValue)
    {
        if (def.DataType == SnmpDataType.Enum || (def.ValueMap is not null && def.ValueMap.Count > 0))
        {
            var key = Convert.ToString(rawValue, CultureInfo.InvariantCulture) ?? string.Empty;
            if (def.ValueMap is not null && def.ValueMap.TryGetValue(key, out var mappedLabel))
            {
                return (mappedLabel, true);
            }

            return (key, true);
        }

        switch (def.DataType)
        {
            case SnmpDataType.String:
                return (Convert.ToString(rawValue, CultureInfo.InvariantCulture), true);

            case SnmpDataType.Boolean:
                if (rawValue is bool b)
                {
                    return (b, true);
                }
                if (TryToDouble(rawValue, out var boolNum))
                {
                    return (boolNum != 0, true);
                }
                if (bool.TryParse(Convert.ToString(rawValue, CultureInfo.InvariantCulture), out var parsedBool))
                {
                    return (parsedBool, true);
                }
                return (null, false);

            case SnmpDataType.Integer:
                if (TryToDouble(rawValue, out var intNum))
                {
                    var scaled = intNum * def.Scale + def.Offset;
                    if (def.Scale == 1.0 && def.Offset == 0.0)
                    {
                        return (Convert.ToInt64(Math.Round(scaled), CultureInfo.InvariantCulture), true);
                    }
                    return (scaled, true);
                }
                return (null, false);

            case SnmpDataType.Double:
            case SnmpDataType.TimeTicks:
                if (TryToDouble(rawValue, out var dblNum))
                {
                    return (dblNum * def.Scale + def.Offset, true);
                }
                return (null, false);

            default:
                return (rawValue, true);
        }
    }

    private static bool EvaluateCondition(object rawValue, SnmpAlarmCondition condition, string threshold)
    {
        var rawText = Convert.ToString(rawValue, CultureInfo.InvariantCulture) ?? string.Empty;
        double thresholdNum = 0;
        var hasNumbers = TryToDouble(rawValue, out var actualNum) &&
                         double.TryParse(threshold, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out thresholdNum);

        return condition switch
        {
            SnmpAlarmCondition.Equals => hasNumbers
                ? actualNum.Equals(thresholdNum)
                : string.Equals(rawText, threshold, StringComparison.OrdinalIgnoreCase),
            SnmpAlarmCondition.NotEquals => hasNumbers
                ? !actualNum.Equals(thresholdNum)
                : !string.Equals(rawText, threshold, StringComparison.OrdinalIgnoreCase),
            SnmpAlarmCondition.GreaterThan => hasNumbers && actualNum > thresholdNum,
            SnmpAlarmCondition.LessThan => hasNumbers && actualNum < thresholdNum,
            SnmpAlarmCondition.GreaterThanOrEqual => hasNumbers && actualNum >= thresholdNum,
            SnmpAlarmCondition.LessThanOrEqual => hasNumbers && actualNum <= thresholdNum,
            _ => false
        };
    }

    private static bool TryToDouble(object value, out double number)
    {
        switch (value)
        {
            case double d:
                number = d;
                return true;
            case float f:
                number = f;
                return true;
            case decimal m:
                number = (double)m;
                return true;
            case int i:
                number = i;
                return true;
            case long l:
                number = l;
                return true;
            case uint ui:
                number = ui;
                return true;
            case ulong ul:
                number = ul;
                return true;
            case short s:
                number = s;
                return true;
            case ushort us:
                number = us;
                return true;
            case byte by:
                number = by;
                return true;
            case sbyte sb:
                number = sb;
                return true;
            case TimeSpan ts:
                number = ts.TotalSeconds;
                return true;
            default:
                return double.TryParse(
                    Convert.ToString(value, CultureInfo.InvariantCulture),
                    NumberStyles.Float | NumberStyles.AllowThousands,
                    CultureInfo.InvariantCulture,
                    out number);
        }
    }
}
