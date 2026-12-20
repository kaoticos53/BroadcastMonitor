namespace Broadcast.Infrastructure.History;

public sealed class TelemetryRecorderOptions
{
    public const string SectionName = "TelemetryRecorder";

    public int MaxBatchSize { get; set; } = 50;
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromSeconds(1);
    public int BufferCapacity { get; set; } = 4096;
}
