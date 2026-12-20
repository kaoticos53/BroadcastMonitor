namespace Broadcast.Core;

public sealed record TelemetrySample(
    string DeviceId,
    string ParameterId,
    double NumericValue,
    DateTimeOffset Timestamp);
