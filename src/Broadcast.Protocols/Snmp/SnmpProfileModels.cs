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

public enum SnmpQueryMode
{
    Get,
    Walk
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

public sealed record SnmpAlarmRule(
    SnmpAlarmCondition Condition,
    string Threshold,
    AlarmSeverity Severity,
    string Message,
    string? Code = null);

public sealed record SnmpMetricDefinition(
    string Id,
    string Name,
    string Oid,
    SnmpQueryMode Mode = SnmpQueryMode.Get,
    SnmpDataType DataType = SnmpDataType.String,
    double Scale = 1.0,
    double Offset = 0.0,
    string? Unit = null,
    IReadOnlyDictionary<string, string>? EnumMap = null,
    SnmpAlarmRule? AlarmRule = null,
    int? PortIndex = null,
    RouterPortDirection? PortDirection = null,
    int? PortIndexOffset = null,
    string? Category = null);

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

public sealed record SnmpTrapVarbindMapping(
    string Oid,
    string Name,
    string? ParameterId = null,
    string? Unit = null);

public sealed record SnmpTrapDefinition(
    string TrapOid,
    string AlarmCode,
    AlarmSeverity Severity,
    string MessageTemplate,
    string? ClearTrapOid = null,
    string? InstanceVarbind = null,
    IReadOnlyList<SnmpTrapVarbindMapping>? VarbindMappings = null);

public sealed record SnmpProfile(
    string ProfileId,
    string Name,
    string? Vendor,
    string DeviceType,
    string? Version = null,
    string? SnmpVersion = null,
    int DefaultPort = 161,
    int? PollIntervalSeconds = null,
    int? PollIntervalMs = null,
    IReadOnlyList<SnmpMetricDefinition>? Metrics = null,
    IReadOnlyList<SnmpParameterDefinition>? Parameters = null,
    IReadOnlyList<SnmpAlarmDefinition>? Alarms = null,
    IReadOnlyList<SnmpTrapDefinition>? Traps = null)
{
    public string EffectiveVersion => Version ?? SnmpVersion ?? "v2c";

    public TimeSpan EffectivePollInterval =>
        PollIntervalSeconds is > 0
            ? TimeSpan.FromSeconds(PollIntervalSeconds.Value)
            : TimeSpan.FromMilliseconds(PollIntervalMs ?? 5000);

    public IReadOnlyList<SnmpMetricDefinition> EffectiveMetrics =>
        Metrics ?? Array.Empty<SnmpMetricDefinition>();

    public IReadOnlyList<SnmpParameterDefinition> EffectiveParameters =>
        Parameters ?? Array.Empty<SnmpParameterDefinition>();

    public IReadOnlyList<SnmpAlarmDefinition> EffectiveAlarms =>
        Alarms ?? Array.Empty<SnmpAlarmDefinition>();

    public IReadOnlyList<SnmpTrapDefinition> EffectiveTraps =>
        Traps ?? Array.Empty<SnmpTrapDefinition>();
}
