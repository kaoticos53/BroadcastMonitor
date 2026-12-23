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

        var parameters = new List<Parameter>(profile.EffectiveMetrics.Count + profile.EffectiveParameters.Count);
        var alarms = new List<Alarm>();

        MapMetrics(profile.EffectiveMetrics, deviceId, oidValues, timestamp, parameters, alarms);
        MapLegacyParametersAndAlarms(profile, deviceId, oidValues, timestamp, parameters, alarms);

        return new SnmpMappingResult(parameters, alarms);
    }

    private static void MapMetrics(
        IReadOnlyList<SnmpMetricDefinition> metrics,
        string deviceId,
        IReadOnlyDictionary<string, object?> oidValues,
        DateTimeOffset timestamp,
        List<Parameter> parameters,
        List<Alarm> alarms)
    {
        foreach (var metric in metrics)
        {
            if (metric.Mode == SnmpQueryMode.Walk)
            {
                MapWalkMetric(metric, deviceId, oidValues, timestamp, parameters, alarms);
            }
            else
            {
                MapGetMetric(metric, deviceId, oidValues, timestamp, parameters, alarms);
            }
        }
    }

    private static void MapGetMetric(
        SnmpMetricDefinition metric,
        string deviceId,
        IReadOnlyDictionary<string, object?> oidValues,
        DateTimeOffset timestamp,
        List<Parameter> parameters,
        List<Alarm> alarms)
    {
        if (!oidValues.TryGetValue(metric.Oid, out var rawValue) || rawValue is null)
        {
            parameters.Add(new Parameter(
                DeviceId: deviceId,
                Id: metric.Id,
                Name: metric.Name,
                Value: null,
                Timestamp: timestamp,
                Unit: metric.Unit,
                IsValid: false,
                PortIndex: metric.PortIndex,
                PortDirection: metric.PortDirection,
                Category: metric.Category));
            return;
        }

        var (mappedValue, isValid) = ConvertValue(metric.DataType, metric.Scale, metric.Offset, metric.EnumMap, rawValue);
        parameters.Add(new Parameter(
            DeviceId: deviceId,
            Id: metric.Id,
            Name: metric.Name,
            Value: mappedValue,
            Timestamp: timestamp,
            Unit: metric.Unit,
            IsValid: isValid,
            PortIndex: metric.PortIndex,
            PortDirection: metric.PortDirection,
            Category: metric.Category));

        if (isValid && metric.AlarmRule is not null && EvaluateMetricAlarm(metric, rawValue, mappedValue, metric.AlarmRule))
        {
            var code = string.IsNullOrWhiteSpace(metric.AlarmRule.Code)
                ? metric.Id.ToUpperInvariant()
                : metric.AlarmRule.Code;

            alarms.Add(Alarm.Raise(
                id: $"{deviceId}:{metric.Id}",
                deviceId: deviceId,
                code: code,
                severity: metric.AlarmRule.Severity,
                message: metric.AlarmRule.Message,
                raisedAt: timestamp));
        }
    }

    private static void MapWalkMetric(
        SnmpMetricDefinition metric,
        string deviceId,
        IReadOnlyDictionary<string, object?> oidValues,
        DateTimeOffset timestamp,
        List<Parameter> parameters,
        List<Alarm> alarms)
    {
        var normalizedRoot = metric.Oid.TrimStart('.');
        var prefix = normalizedRoot + ".";

        var matches = oidValues
            .Where(kvp =>
            {
                var key = kvp.Key.TrimStart('.');
                return string.Equals(key, normalizedRoot, StringComparison.Ordinal) ||
                       key.StartsWith(prefix, StringComparison.Ordinal);
            })
            .OrderBy(kvp => kvp.Key, StringComparer.Ordinal)
            .ToArray();

        if (matches.Length == 0)
        {
            parameters.Add(new Parameter(
                DeviceId: deviceId,
                Id: metric.Id,
                Name: metric.Name,
                Value: null,
                Timestamp: timestamp,
                Unit: metric.Unit,
                IsValid: false,
                PortIndex: metric.PortIndex,
                PortDirection: metric.PortDirection,
                Category: metric.Category));
            return;
        }

        foreach (var (oid, rawValue) in matches)
        {
            var normalizedOid = oid.TrimStart('.');
            var suffix = normalizedOid.Length > normalizedRoot.Length
                ? normalizedOid[(normalizedRoot.Length + 1)..]
                : string.Empty;

            var paramId = suffix.Length > 0 ? $"{metric.Id}.{suffix}" : metric.Id;
            var paramName = suffix.Length > 0 ? $"{metric.Name} [{suffix}]" : metric.Name;
            var resolvedPortIndex = ResolveWalkPortIndex(suffix, metric.PortIndex, metric.PortIndexOffset);

            if (rawValue is null)
            {
                parameters.Add(new Parameter(
                    deviceId,
                    paramId,
                    paramName,
                    null,
                    timestamp,
                    metric.Unit,
                    IsValid: false,
                    PortIndex: resolvedPortIndex,
                    PortDirection: metric.PortDirection,
                    Category: metric.Category));
                continue;
            }

            var (mappedValue, isValid) = ConvertValue(metric.DataType, metric.Scale, metric.Offset, metric.EnumMap, rawValue);
            parameters.Add(new Parameter(
                deviceId,
                paramId,
                paramName,
                mappedValue,
                timestamp,
                metric.Unit,
                isValid,
                PortIndex: resolvedPortIndex,
                PortDirection: metric.PortDirection,
                Category: metric.Category));

            if (isValid && metric.AlarmRule is not null && EvaluateMetricAlarm(metric, rawValue, mappedValue, metric.AlarmRule))
            {
                var code = string.IsNullOrWhiteSpace(metric.AlarmRule.Code)
                    ? metric.Id.ToUpperInvariant()
                    : metric.AlarmRule.Code;

                alarms.Add(Alarm.Raise(
                    id: $"{deviceId}:{paramId}",
                    deviceId: deviceId,
                    code: code,
                    severity: metric.AlarmRule.Severity,
                    message: metric.AlarmRule.Message,
                    raisedAt: timestamp));
            }
        }
    }

    private static int? ResolveWalkPortIndex(string suffix, int? explicitPortIndex, int? portIndexOffset)
    {
        if (explicitPortIndex.HasValue)
        {
            return explicitPortIndex.Value;
        }

        if (!portIndexOffset.HasValue || string.IsNullOrWhiteSpace(suffix))
        {
            return null;
        }

        var lastDot = suffix.LastIndexOf('.');
        var segment = lastDot >= 0 ? suffix[(lastDot + 1)..] : suffix;
        if (!int.TryParse(segment, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericIndex))
        {
            return null;
        }

        var adjusted = numericIndex + portIndexOffset.Value;
        return adjusted >= 0 ? adjusted : null;
    }

    private static void MapLegacyParametersAndAlarms(
        SnmpProfile profile,
        string deviceId,
        IReadOnlyDictionary<string, object?> oidValues,
        DateTimeOffset timestamp,
        List<Parameter> parameters,
        List<Alarm> alarms)
    {
        foreach (var def in profile.EffectiveParameters)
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

            var (mappedValue, isValid) = ConvertValue(def.DataType, def.Scale, def.Offset, def.ValueMap, rawValue);
            parameters.Add(new Parameter(
                DeviceId: deviceId,
                Id: def.Id,
                Name: def.Name,
                Value: mappedValue,
                Timestamp: timestamp,
                Unit: def.Unit,
                IsValid: isValid));
        }

        foreach (var def in profile.EffectiveAlarms)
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
    }

    private static (object? Value, bool IsValid) ConvertValue(
        SnmpDataType dataType,
        double scale,
        double offset,
        IReadOnlyDictionary<string, string>? enumMap,
        object rawValue)
    {
        if (dataType == SnmpDataType.Enum || (enumMap is not null && enumMap.Count > 0))
        {
            var key = Convert.ToString(rawValue, CultureInfo.InvariantCulture) ?? string.Empty;
            if (enumMap is not null && enumMap.TryGetValue(key, out var mappedLabel))
            {
                return (mappedLabel, true);
            }

            return (key, true);
        }

        switch (dataType)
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
                    var scaled = intNum * scale + offset;
                    if (scale == 1.0 && offset == 0.0)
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
                    return (dblNum * scale + offset, true);
                }
                return (null, false);

            default:
                return (rawValue, true);
        }
    }

    private static bool EvaluateMetricAlarm(
        SnmpMetricDefinition metric,
        object rawValue,
        object? mappedValue,
        SnmpAlarmRule rule)
    {
        if (metric.DataType == SnmpDataType.Enum || (metric.EnumMap is not null && metric.EnumMap.Count > 0))
        {
            var rawMatched = EvaluateCondition(rawValue, rule.Condition, rule.Threshold);
            if (rule.Condition == SnmpAlarmCondition.Equals)
            {
                var labelMatched = mappedValue is string label &&
                                   string.Equals(label, rule.Threshold, StringComparison.OrdinalIgnoreCase);
                return rawMatched || labelMatched;
            }

            if (rule.Condition == SnmpAlarmCondition.NotEquals)
            {
                var labelEqual = mappedValue is string label &&
                                 string.Equals(label, rule.Threshold, StringComparison.OrdinalIgnoreCase);
                return rawMatched && !labelEqual;
            }

            return rawMatched;
        }

        var valueForComparison = mappedValue ?? rawValue;
        return EvaluateCondition(valueForComparison, rule.Condition, rule.Threshold);
    }

    private static bool EvaluateCondition(object value, SnmpAlarmCondition condition, string threshold)
    {
        var rawText = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        double thresholdNum = 0;
        var hasNumbers = TryToDouble(value, out var actualNum) &&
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
