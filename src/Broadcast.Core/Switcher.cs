namespace Broadcast.Core;

public enum SwitcherBus
{
    Program = 0,
    Preview = 1
}

public enum SwitcherTransitionType
{
    Cut = 0,
    Auto = 1
}

public sealed record SwitcherSource(
    int Index,
    string Label);

public sealed record SwitcherState(
    string DeviceId,
    int ProgramSourceIndex,
    int PreviewSourceIndex,
    IReadOnlyList<SwitcherSource> Sources,
    SwitcherTransitionType LastTransition = SwitcherTransitionType.Cut,
    DateTimeOffset? UpdatedAt = null);
