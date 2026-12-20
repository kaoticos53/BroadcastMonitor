using Broadcast.Core;

namespace Broadcast.Protocols.Snmp;

public enum SnmpDataType
{
    String,
    Integer,
    Double,
    Boolean,
    TimeTicks,
    Enum
}

public enum SnmpAlarmCondition
{
    Equals,
    NotEquals,
    GreaterThan,
    LessThan,
    GreaterThanOrEqual,
    LessThanOrEqual
}

public sealed record SnmpParameterDefinition(
    string Id,
    string Name,
    string Oid,
    SnmpDataType DataType,
    double Scale = 1.0,
    double Offset = 0.0,
    string? Unit = null,
    IReadOnlyDictionary<string, string>? ValueMap = null);

public sealed record SnmpAlarmDefinition(
    string Id,
    string Code,
    string Oid,
    SnmpAlarmCondition Condition,
    string Threshold,
    AlarmSeverity Severity,
    string Message);

public sealed record SnmpProfile(
    string ProfileId,
    string Name,
    string Vendor,
    string DeviceType,
    string SnmpVersion,
    int DefaultPort,
    int PollIntervalMs,
    IReadOnlyList<SnmpParameterDefinition> Parameters,
    IReadOnlyList<SnmpAlarmDefinition> Alarms);
