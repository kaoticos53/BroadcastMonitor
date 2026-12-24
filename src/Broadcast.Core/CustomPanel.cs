namespace Broadcast.Core;

public enum PanelLayoutMode
{
    Grid = 0,
    Canvas = 1
}

public enum PanelScope
{
    Device = 0,
    Global = 1
}

public enum CustomWidgetType
{
    KpiGauge = 0,
    TimeseriesChart = 1,
    DataTable = 2,
    AlarmLed = 3,
    ActionButton = 4,
    RouterMini = 5,
    GroupFrame = 6,
    SectionHeader = 7,
    ClockWidget = 8,
    NavLinkButton = 9,
    HealthHeartbeat = 10,
    SignalPathMini = 11,
    PowerSummary = 12,
    SwitchPortStrip = 13,
    DualAreaChart = 14
}

public sealed record CustomWidgetBinding(
    string? DeviceId = null,
    string? ParameterId = null,
    string? ParameterPrefix = null,
    string? ActionName = null,
    string? SalvoId = null,
    int? KeyIndex = null,
    IReadOnlyList<int>? OutputIndices = null,
    IReadOnlyList<int>? InputIndices = null,
    string? SecondaryDeviceId = null,
    string? SecondaryParameterId = null,
    string? PortPrefix = null,
    int? PortCount = null,
    IReadOnlyList<int>? CriticalPorts = null,
    int? PortIndex = null,
    string? PortDirection = null,
    string? NavTargetView = null,
    string? NavTargetPanelId = null,
    string? NavTargetDeviceId = null);

public enum TableCellSourceType
{
    StaticText = 0,
    DeviceParameter = 1,
    DeviceProperty = 2
}

public enum TableCellDisplayMode
{
    Value = 0,
    ConditionalText = 1,
    Led = 2
}

public enum TableConditionOperator
{
    Equals = 0,
    NotEquals = 1,
    GreaterThan = 2,
    GreaterOrEqual = 3,
    LessThan = 4,
    LessOrEqual = 5,
    Contains = 6
}

public enum TableLedTone
{
    Off = 0,
    Ok = 1,
    Warning = 2,
    Critical = 3
}

public sealed record CustomTableConditionRule(
    TableConditionOperator Operator = TableConditionOperator.Equals,
    string Value = "",
    string? Text = null,
    TableLedTone? LedTone = null,
    string? Color = null);

public sealed record CustomTableCellDefinition(
    TableCellSourceType SourceType = TableCellSourceType.StaticText,
    string? StaticText = null,
    string? DeviceId = null,
    string? ParameterId = null,
    string? PropertyKey = null,
    TableCellDisplayMode DisplayMode = TableCellDisplayMode.Value,
    string? Unit = null,
    TableLedTone? DefaultLedTone = null,
    string? DefaultText = null,
    IReadOnlyList<CustomTableConditionRule>? Rules = null);

public sealed record CustomTableRowDefinition(
    string Id,
    IReadOnlyList<CustomTableCellDefinition> Cells);

public sealed record CustomTableColumnDefinition(
    string Id,
    string Header,
    string? Width = null);

public sealed record CustomWidgetDefinition(
    string Id,
    CustomWidgetType Type,
    string Title,
    CustomWidgetBinding Binding,
    int ColSpan = 4,
    int RowSpan = 1,
    int X = 16,
    int Y = 16,
    int Width = 300,
    int Height = 190,
    double? MinValue = null,
    double? MaxValue = null,
    double? WarningThreshold = null,
    double? CriticalThreshold = null,
    string? Unit = null,
    string? Color = null,
    string? CommandArgumentsJson = null,
    IReadOnlyList<CustomTableColumnDefinition>? TableColumns = null,
    IReadOnlyList<CustomTableRowDefinition>? TableRows = null,
    string? TimezoneMode = null,
    bool? ShowSeconds = null,
    bool? ShowDate = null,
    string? TextSize = null,
    string? TextAlign = null,
    string? Subtitle = null);

public sealed record CustomPanelDefinition(
    string Id,
    string Name,
    PanelScope Scope = PanelScope.Device,
    PanelLayoutMode LayoutMode = PanelLayoutMode.Grid,
    string? DeviceId = null,
    string? BlueprintId = null,
    bool IsTemplate = false,
    int ViewOrder = 0,
    string? Description = null,
    IReadOnlyList<CustomWidgetDefinition>? Widgets = null,
    DateTimeOffset? UpdatedAt = null);
