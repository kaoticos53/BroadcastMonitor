using Broadcast.Core;

namespace Broadcast.Infrastructure.Persistence;

public sealed class TelemetrySampleEntity
{
    public long Id { get; set; }
    public string DeviceId { get; set; } = string.Empty;
    public string ParameterId { get; set; } = string.Empty;
    public double NumericValue { get; set; }
    public DateTimeOffset Timestamp { get; set; }

    public static TelemetrySampleEntity FromDomain(TelemetrySample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);

        return new TelemetrySampleEntity
        {
            DeviceId = sample.DeviceId,
            ParameterId = sample.ParameterId,
            NumericValue = sample.NumericValue,
            Timestamp = sample.Timestamp
        };
    }

    public TelemetrySample ToDomain() => new(
        DeviceId: DeviceId,
        ParameterId: ParameterId,
        NumericValue: NumericValue,
        Timestamp: Timestamp);
}
