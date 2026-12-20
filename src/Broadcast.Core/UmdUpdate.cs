namespace Broadcast.Core;

public sealed record UmdUpdate(
    int Index,
    string Text,
    TallyState LeftTally,
    TallyState RightTally,
    TallyState TextTally,
    int Screen = 0);
