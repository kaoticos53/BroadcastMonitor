namespace Broadcast.Infrastructure.Lab;

public sealed class StudioLabOptions
{
    public const string SectionName = "StudioLab";

    /// <summary>
    /// Explicitly enable or disable /api/lab/* endpoints. When null, enabled only in Development.
    /// </summary>
    public bool? Enabled { get; set; }

    public string ScenariosDirectory { get; set; } = string.Empty;

    public string SimulatorControlBaseUrl { get; set; } = "http://127.0.0.1:8099";
}
