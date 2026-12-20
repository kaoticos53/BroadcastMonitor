namespace Broadcast.Simulators.Profiles;

public sealed record FaultInjectionOptions
{
    public int ResponseDelayMs { get; init; }
    public int JitterMs { get; init; }
    public int FragmentWriteSize { get; init; }
    public int FragmentDelayMs { get; init; }
    public int NakEveryNCommands { get; init; }
    public double NakProbability { get; init; }
}
