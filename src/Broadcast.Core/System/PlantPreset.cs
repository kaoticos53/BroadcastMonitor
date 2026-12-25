namespace Broadcast.Core;

public sealed record PlantConfigurationBundle(
    IReadOnlyList<DeviceConfiguration> Devices,
    IReadOnlyList<TopologyLayout> Topologies,
    IReadOnlyList<PortLabelConfig> PortLabels,
    IReadOnlyList<RoutingSalvo> Salvos,
    IReadOnlyList<AutomationRule> AutomationRules,
    int SchemaVersion = 1);

public sealed record PlantPreset(
    string Id,
    string Name,
    string? Description,
    PlantConfigurationBundle Bundle,
    DateTimeOffset UpdatedAt);

public sealed record PlantPresetSummary(
    string Id,
    string Name,
    string? Description,
    int DeviceCount,
    int TopologyCount,
    int SalvoCount,
    int RuleCount,
    DateTimeOffset UpdatedAt);

public sealed record PlantPresetApplyResult(
    string PresetId,
    string Name,
    int DevicesApplied,
    int TopologiesApplied,
    int PortLabelsApplied,
    int SalvosApplied,
    int RulesApplied,
    IReadOnlyList<string> Warnings,
    DateTimeOffset AppliedAt);
