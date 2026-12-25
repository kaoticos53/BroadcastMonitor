namespace Broadcast.Core;

public enum IntercomLedState
{
    Off = 0,
    GreenFixed = 1,
    RedFixed = 2,
    GreenBlink = 3,
    RedBlink = 4
}

public sealed record IntercomKeyState(
    int Index,
    string Label,
    bool Pressed = false,
    IntercomLedState LedState = IntercomLedState.Off);

public sealed record IntercomPanelState(
    string DeviceId,
    string PanelName,
    string PanelModel,
    int KeyCount,
    IReadOnlyList<IntercomKeyState> Keys,
    bool AudioStreamActive = false,
    double? RxAudioLevelDbfs = null,
    DateTimeOffset? UpdatedAt = null);
