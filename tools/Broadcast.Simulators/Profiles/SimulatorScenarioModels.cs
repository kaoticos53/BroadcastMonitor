namespace Broadcast.Simulators.Profiles;

public sealed record SimulatorScenarioEntry(
    string Id,
    string? ProfilePath = null,
    string? Preset = null,
    int? Port = null);

public sealed record SimulatorScenarioDocument(
    string Id,
    string Name,
    IReadOnlyList<SimulatorScenarioEntry> Devices);

public sealed record ResolvedScenarioDevice(
    string Id,
    SimulatorProfile Profile,
    int Port);

public sealed record SimulatorScenario(
    string Id,
    string Name,
    IReadOnlyList<ResolvedScenarioDevice> Devices);
