namespace Broadcast.Infrastructure.Simulators;

public sealed class SimulatorDaemonOptions
{
    public const string SectionName = "SimulatorDaemon";

    public string BaseUrl { get; set; } = "http://127.0.0.1:8099";

    public int TimeoutSeconds { get; set; } = 3;
}
