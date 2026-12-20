namespace Broadcast.Infrastructure.History;

public sealed class RetentionOptions
{
    public const string SectionName = "Retention";

    public int Days { get; set; } = 30;
    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromHours(1);
}
