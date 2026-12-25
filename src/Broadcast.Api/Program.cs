using System.Text.Json.Serialization;
using Broadcast.Api.Endpoints;
using Broadcast.Api.Hubs;
using Broadcast.Api.Security;
using Broadcast.Api.Services;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Broadcast.Infrastructure.Automation;
using Broadcast.Infrastructure.Catalog;
using Broadcast.Infrastructure.History;
using Broadcast.Infrastructure.Lab;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Notifications;
using Broadcast.Infrastructure.Persistence;
using Broadcast.Infrastructure.Profiles;
using Broadcast.Infrastructure.Routing;
using Broadcast.Infrastructure.Runtime;
using Broadcast.Infrastructure.Scheduling;
using Broadcast.Infrastructure.Simulators;
using Broadcast.Infrastructure.Snmp;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddSignalR()
    .AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendDev", policy =>
    {
        policy.WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var connectionString = builder.Configuration.GetConnectionString("BroadcastDb")
    ?? "Data Source=broadcast_monitor.db";

EnsureSqliteDirectoryExists(connectionString);

var configuredProfilesDir = builder.Configuration["Broadcast:ProfilesDirectory"];
var baseProfilesDir = Path.Combine(AppContext.BaseDirectory, "profiles");
var contentRootProfilesDir = Path.Combine(builder.Environment.ContentRootPath, "profiles");
var profilesDirectory = !string.IsNullOrWhiteSpace(configuredProfilesDir)
    ? configuredProfilesDir
    : Directory.Exists(baseProfilesDir)
        ? baseProfilesDir
        : contentRootProfilesDir;

var configuredCatalogDir = builder.Configuration["Broadcast:CatalogDirectory"];
var baseCatalogDir = Path.Combine(AppContext.BaseDirectory, "catalog");
var contentRootCatalogDir = Path.Combine(builder.Environment.ContentRootPath, "catalog");
var catalogDirectory = !string.IsNullOrWhiteSpace(configuredCatalogDir)
    ? configuredCatalogDir
    : Directory.Exists(baseCatalogDir)
        ? baseCatalogDir
        : contentRootCatalogDir;

var configuredLabDir = builder.Configuration["Broadcast:LabScenariosDirectory"];
var baseLabDir = Path.Combine(AppContext.BaseDirectory, "simulators", "lab");
var contentRootLabDir = Path.Combine(builder.Environment.ContentRootPath, "simulators", "lab");
var labScenariosDirectory = !string.IsNullOrWhiteSpace(configuredLabDir)
    ? configuredLabDir
    : Directory.Exists(baseLabDir)
        ? baseLabDir
        : contentRootLabDir;

var labOptions = new StudioLabOptions();
builder.Configuration.GetSection(StudioLabOptions.SectionName).Bind(labOptions);
if (string.IsNullOrWhiteSpace(labOptions.ScenariosDirectory))
{
    labOptions.ScenariosDirectory = labScenariosDirectory;
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(labOptions);
builder.Services.AddSingleton<IEventBus, InMemoryEventBus>();
builder.Services.AddSingleton<PollingScheduler>();
builder.Services.AddSingleton<IPollingScheduler>(sp => sp.GetRequiredService<PollingScheduler>());
builder.Services.AddSingleton<IDeviceRegistry, InMemoryDeviceRegistry>();
builder.Services.AddSingleton<IMonitoringStateStore, InMemoryMonitoringStateStore>();
var mibsDirectory = Path.Combine(
    Path.GetDirectoryName(profilesDirectory) ?? builder.Environment.ContentRootPath,
    "mibs");
builder.Services.AddSingleton<SnmpProfileLoader>();
builder.Services.AddSingleton(new MibLibraryOptions(mibsDirectory));
builder.Services.AddSingleton<MibLibraryStore>();
builder.Services.AddSingleton(new DeviceCatalogOptions(catalogDirectory));
builder.Services.AddSingleton<IDeviceCatalogProvider, JsonDeviceCatalogLoader>();
builder.Services.AddSingleton(new DriverFactoryOptions(profilesDirectory));
builder.Services.AddSingleton<IDriverFactory, DriverFactory>();
builder.Services.AddSnmpTrapReception(builder.Configuration);

builder.Services.Configure<RetentionOptions>(
    builder.Configuration.GetSection(RetentionOptions.SectionName));
builder.Services.Configure<TelemetryRecorderOptions>(
    builder.Configuration.GetSection(TelemetryRecorderOptions.SectionName));
builder.Services.Configure<AuthOptions>(
    builder.Configuration.GetSection(AuthOptions.SectionName));

builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddAuthentication(BroadcastAuthDefaults.Scheme)
    .AddScheme<AuthenticationSchemeOptions, BroadcastAuthHandler>(BroadcastAuthDefaults.Scheme, null);
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(BroadcastPolicies.Viewer, policy =>
        policy.RequireAuthenticatedUser().RequireRole(nameof(UserRole.Viewer), nameof(UserRole.Operator), nameof(UserRole.Admin)))
    .AddPolicy(BroadcastPolicies.Operator, policy =>
        policy.RequireAuthenticatedUser().RequireRole(nameof(UserRole.Operator), nameof(UserRole.Admin)))
    .AddPolicy(BroadcastPolicies.Admin, policy =>
        policy.RequireAuthenticatedUser().RequireRole(nameof(UserRole.Admin)));

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(connectionString));

builder.Services.AddScoped<IDeviceRepository, SqliteDeviceRepository>();
builder.Services.AddScoped<IAlarmRepository, SqliteAlarmRepository>();
builder.Services.AddScoped<IDeviceConfigurationRepository, SqliteDeviceConfigurationRepository>();
builder.Services.AddScoped<ITelemetryHistoryRepository, SqliteTelemetryHistoryRepository>();
builder.Services.AddScoped<IAlarmHistoryRepository, SqliteAlarmHistoryRepository>();
builder.Services.AddScoped<ITopologyRepository, SqliteTopologyRepository>();
builder.Services.AddScoped<ISalvoRepository, SqliteSalvoRepository>();
builder.Services.AddScoped<IAuditLogRepository, SqliteAuditLogRepository>();
builder.Services.AddScoped<IAutomationRuleRepository, SqliteAutomationRuleRepository>();
builder.Services.AddScoped<ITieLineRoutingService, TieLineRoutingService>();
builder.Services.AddScoped<IRouterSnapshotRepository, SqliteRouterSnapshotRepository>();
builder.Services.AddScoped<IRouterSnapshotService, RouterSnapshotService>();
builder.Services.AddScoped<INotificationChannelRepository, SqliteNotificationChannelRepository>();
builder.Services.AddScoped<IPortLabelRepository, SqlitePortLabelRepository>();
builder.Services.AddScoped<IPlantPresetRepository, SqlitePlantPresetRepository>();
builder.Services.AddScoped<ICustomPanelRepository, SqliteCustomPanelRepository>();
builder.Services.AddScoped<IStudioLabService, StudioLabService>();

builder.Services.AddSingleton<INotificationSender, DefaultNotificationSender>();
builder.Services.AddSingleton<NotificationDispatcherService>();
builder.Services.AddSingleton<INotificationDispatcher>(sp => sp.GetRequiredService<NotificationDispatcherService>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<NotificationDispatcherService>());

builder.Services.AddSingleton<AutomationEngineService>();
builder.Services.AddSingleton<IAutomationEngine>(sp => sp.GetRequiredService<AutomationEngineService>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<AutomationEngineService>());

var simulatorDaemonOptions = new SimulatorDaemonOptions();
builder.Configuration.GetSection(SimulatorDaemonOptions.SectionName).Bind(simulatorDaemonOptions);
builder.Services.AddSingleton(simulatorDaemonOptions);
builder.Services.AddSingleton<ISimulatorDaemonClient, HttpSimulatorDaemonClient>();

builder.Services.AddSingleton<DeviceManagerService>();
builder.Services.AddSingleton<IDeviceManager>(sp => sp.GetRequiredService<DeviceManagerService>());
builder.Services.AddHostedService<EventBusBridgeService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DeviceManagerService>());
builder.Services.AddHostedService<SwitcherTallyBridgeService>();
builder.Services.AddHostedService<TelemetryRecorderService>();
builder.Services.AddHostedService<RetentionCleanupService>();

var simulationEnabled = builder.Environment.IsDevelopment()
    && builder.Configuration.GetValue("Simulation:Enabled", false);

if (simulationEnabled)
{
    builder.Services.AddHostedService<DevelopmentSimulationHostedService>();
}

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    dbContext.Database.EnsureCreated();
    // Ensure tables exist when upgrading an existing SQLite file created before newer tables were added.
    dbContext.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS "DeviceConfigurations" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_DeviceConfigurations" PRIMARY KEY,
            "Name" TEXT NOT NULL,
            "DriverType" TEXT NOT NULL,
            "Host" TEXT NOT NULL,
            "Port" INTEGER NOT NULL,
            "Enabled" INTEGER NOT NULL,
            "ProfilePath" TEXT NULL,
            "SettingsJson" TEXT NULL,
            "BlueprintId" TEXT NULL,
            "Mode" INTEGER NOT NULL DEFAULT 0,
            "SimulatedHost" TEXT NULL,
            "SimulatedPort" INTEGER NULL,
            "SimulatorSettingsJson" TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_DeviceConfigurations_Enabled" ON "DeviceConfigurations" ("Enabled");

        CREATE TABLE IF NOT EXISTS "TelemetrySamples" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_TelemetrySamples" PRIMARY KEY AUTOINCREMENT,
            "DeviceId" TEXT NOT NULL,
            "ParameterId" TEXT NOT NULL,
            "NumericValue" REAL NOT NULL,
            "Timestamp" INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_TelemetrySamples_DeviceId_ParameterId_Timestamp" ON "TelemetrySamples" ("DeviceId", "ParameterId", "Timestamp");
        CREATE INDEX IF NOT EXISTS "IX_TelemetrySamples_Timestamp" ON "TelemetrySamples" ("Timestamp");

        CREATE TABLE IF NOT EXISTS "AlarmHistory" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_AlarmHistory" PRIMARY KEY AUTOINCREMENT,
            "AlarmId" TEXT NOT NULL,
            "DeviceId" TEXT NOT NULL,
            "Severity" INTEGER NOT NULL,
            "State" INTEGER NOT NULL,
            "Message" TEXT NOT NULL,
            "RaisedAt" INTEGER NOT NULL,
            "AckedAt" INTEGER NULL,
            "ClearedAt" INTEGER NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_AlarmHistory_DeviceId_RaisedAt" ON "AlarmHistory" ("DeviceId", "RaisedAt");
        CREATE INDEX IF NOT EXISTS "IX_AlarmHistory_RaisedAt" ON "AlarmHistory" ("RaisedAt");
        CREATE INDEX IF NOT EXISTS "IX_AlarmHistory_AlarmId" ON "AlarmHistory" ("AlarmId");

        CREATE TABLE IF NOT EXISTS "TopologyLayouts" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_TopologyLayouts" PRIMARY KEY,
            "LayoutJson" TEXT NOT NULL,
            "UpdatedAt" INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS "Salvos" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_Salvos" PRIMARY KEY,
            "Name" TEXT NOT NULL,
            "Description" TEXT NULL,
            "EntriesJson" TEXT NOT NULL,
            "UpdatedAt" INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS "AuditLogs" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_AuditLogs" PRIMARY KEY AUTOINCREMENT,
            "Timestamp" INTEGER NOT NULL,
            "Actor" TEXT NOT NULL,
            "Role" TEXT NOT NULL,
            "Action" TEXT NOT NULL,
            "TargetId" TEXT NOT NULL,
            "Details" TEXT NULL,
            "Succeeded" INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_AuditLogs_Timestamp" ON "AuditLogs" ("Timestamp");
        CREATE INDEX IF NOT EXISTS "IX_AuditLogs_Action" ON "AuditLogs" ("Action");

        CREATE TABLE IF NOT EXISTS "AutomationRules" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_AutomationRules" PRIMARY KEY,
            "Name" TEXT NOT NULL,
            "Enabled" INTEGER NOT NULL,
            "SourceDeviceId" TEXT NOT NULL,
            "TriggerKind" INTEGER NOT NULL,
            "AlarmCode" TEXT NULL,
            "ParameterId" TEXT NULL,
            "ComparisonOperator" INTEGER NULL,
            "ThresholdValue" REAL NULL,
            "PortIndex" INTEGER NULL,
            "HoldOffSeconds" INTEGER NOT NULL,
            "CooldownSeconds" INTEGER NOT NULL,
            "ActionsJson" TEXT NOT NULL,
            "UpdatedAt" INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_AutomationRules_SourceDeviceId" ON "AutomationRules" ("SourceDeviceId");

        CREATE TABLE IF NOT EXISTS "AutomationExecutions" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_AutomationExecutions" PRIMARY KEY AUTOINCREMENT,
            "RuleId" TEXT NOT NULL,
            "RuleName" TEXT NOT NULL,
            "SourceDeviceId" TEXT NOT NULL,
            "TriggerSummary" TEXT NOT NULL,
            "DryRun" INTEGER NOT NULL,
            "AllSucceeded" INTEGER NOT NULL,
            "ActionResultsJson" TEXT NOT NULL,
            "ExecutedAt" INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_AutomationExecutions_RuleId" ON "AutomationExecutions" ("RuleId");
        CREATE INDEX IF NOT EXISTS "IX_AutomationExecutions_ExecutedAt" ON "AutomationExecutions" ("ExecutedAt");

        CREATE TABLE IF NOT EXISTS "RouterSnapshots" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_RouterSnapshots" PRIMARY KEY,
            "DeviceId" TEXT NOT NULL,
            "Name" TEXT NOT NULL,
            "Description" TEXT NULL,
            "PortsJson" TEXT NOT NULL,
            "CrosspointsJson" TEXT NOT NULL,
            "ConfigurationJson" TEXT NULL,
            "CapturedAt" INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_RouterSnapshots_DeviceId" ON "RouterSnapshots" ("DeviceId");

        CREATE TABLE IF NOT EXISTS "NotificationChannels" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_NotificationChannels" PRIMARY KEY,
            "Name" TEXT NOT NULL,
            "Kind" INTEGER NOT NULL,
            "TargetUrlOrHost" TEXT NOT NULL,
            "Port" INTEGER NULL,
            "MinSeverity" INTEGER NOT NULL,
            "SuppressDownstream" INTEGER NOT NULL,
            "CooldownSeconds" INTEGER NOT NULL,
            "Enabled" INTEGER NOT NULL,
            "UpdatedAt" INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS "PortLabels" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_PortLabels" PRIMARY KEY,
            "DeviceId" TEXT NOT NULL,
            "Direction" INTEGER NOT NULL,
            "Level" TEXT NOT NULL,
            "PortIndex" INTEGER NOT NULL,
            "FixedLabel" TEXT NULL,
            "Mode" INTEGER NOT NULL,
            "UpdatedAt" INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_PortLabels_DeviceId" ON "PortLabels" ("DeviceId");

        CREATE TABLE IF NOT EXISTS "PlantPresets" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_PlantPresets" PRIMARY KEY,
            "Name" TEXT NOT NULL,
            "Description" TEXT NULL,
            "BundleJson" TEXT NOT NULL,
            "UpdatedAt" INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS "CustomPanels" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_CustomPanels" PRIMARY KEY,
            "Name" TEXT NOT NULL,
            "Scope" INTEGER NOT NULL,
            "LayoutMode" INTEGER NOT NULL,
            "DeviceId" TEXT NULL,
            "BlueprintId" TEXT NULL,
            "IsTemplate" INTEGER NOT NULL,
            "ViewOrder" INTEGER NOT NULL,
            "Description" TEXT NULL,
            "WidgetsJson" TEXT NOT NULL,
            "UpdatedAt" INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_CustomPanels_DeviceId" ON "CustomPanels" ("DeviceId");
        """);

    EnsureBlueprintIdColumnExists(dbContext);
    EnsureDeviceConfigModeColumnsExists(dbContext);

    if (!simulationEnabled)
    {
        var topologyRepository = scope.ServiceProvider.GetRequiredService<ITopologyRepository>();
        await CleanupRetiredDemoDevicesAsync(dbContext, topologyRepository, CancellationToken.None);
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.UseCors("FrontendDev");
app.UseAuthentication();
app.UseAuthorization();
app.UseWebSockets();
app.MapAuthEndpoints();
app.MapSystemEndpoints();
app.MapDeviceEndpoints();
app.MapRoutingEndpoints();
app.MapSalvoEndpoints();
app.MapTelemetryAndAlarmEndpoints();
app.MapTopologyEndpoints();
app.MapTopologySignalsEndpoints();
app.MapConfigEndpoints();
app.MapCatalogEndpoints();
app.MapStudioLabEndpoints();
app.MapAutomationEndpoints();
app.MapTieLineRoutingEndpoints();
app.MapRouterSnapshotEndpoints();
app.MapMediaRecorderEndpoints();
app.MapNotificationEndpoints();
app.MapSimulatorBenchEndpoints();
app.MapWorkspaceEndpoints();
app.MapIntercomEndpoints();
app.MapCustomPanelEndpoints();
app.MapHub<MonitoringHub>("/hubs/monitoring").RequireAuthorization(BroadcastPolicies.Viewer);

if (!app.Environment.IsDevelopment())
{
    app.Map("/api/{**slug}", () => Results.NotFound(new { error = "API endpoint not found." }));
    app.MapFallbackToFile("index.html");
}

app.Run();

static async Task CleanupRetiredDemoDevicesAsync(
    AppDbContext dbContext,
    ITopologyRepository topologyRepository,
    CancellationToken cancellationToken)
{
    string[] retiredDemoIds = ["sim-router-1", "sim-server-1", "sim-source-1"];

    var managedIds = await dbContext.DeviceConfigurations
        .AsNoTracking()
        .Where(c => retiredDemoIds.Contains(c.Id))
        .Select(c => c.Id)
        .ToHashSetAsync(StringComparer.Ordinal, cancellationToken);

    var idsToRemove = retiredDemoIds
        .Where(id => !managedIds.Contains(id))
        .ToArray();

    if (idsToRemove.Length == 0)
    {
        return;
    }

    var removeSet = idsToRemove.ToHashSet(StringComparer.Ordinal);

    await dbContext.Devices
        .Where(d => idsToRemove.Contains(d.Id))
        .ExecuteDeleteAsync(cancellationToken);

    await dbContext.Alarms
        .Where(a => idsToRemove.Contains(a.DeviceId))
        .ExecuteDeleteAsync(cancellationToken);

    await dbContext.PortLabels
        .Where(p => idsToRemove.Contains(p.DeviceId))
        .ExecuteDeleteAsync(cancellationToken);

    var summaries = await topologyRepository.ListAsync(cancellationToken);
    foreach (var summary in summaries)
    {
        var layout = await topologyRepository.GetByIdAsync(summary.Id, cancellationToken);
        if (layout is null)
        {
            continue;
        }

        var filteredNodes = layout.Nodes
            .Where(n => !(n.Kind == TopologyNodeKind.Device && removeSet.Contains(n.DeviceId)))
            .ToArray();

        var filteredEdges = layout.Edges
            .Where(e => !removeSet.Contains(e.SourceDeviceId) && !removeSet.Contains(e.TargetDeviceId))
            .ToArray();

        if (filteredNodes.Length != layout.Nodes.Count || filteredEdges.Length != layout.Edges.Count)
        {
            await topologyRepository.SaveAsync(
                layout.Id,
                layout with { Nodes = filteredNodes, Edges = filteredEdges },
                cancellationToken);
        }
    }
}

static void EnsureDeviceConfigModeColumnsExists(AppDbContext dbContext)
{
    var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var connection = dbContext.Database.GetDbConnection();
    var shouldClose = connection.State != System.Data.ConnectionState.Open;
    if (shouldClose)
    {
        connection.Open();
    }

    try
    {
        using var checkCmd = connection.CreateCommand();
        checkCmd.CommandText = """PRAGMA table_info("DeviceConfigurations");""";
        using var reader = checkCmd.ExecuteReader();
        while (reader.Read())
        {
            existingColumns.Add(reader.GetString(1));
        }
    }
    finally
    {
        if (shouldClose)
        {
            connection.Close();
        }
    }

    if (!existingColumns.Contains("Mode"))
    {
        dbContext.Database.ExecuteSqlRaw("""ALTER TABLE "DeviceConfigurations" ADD COLUMN "Mode" INTEGER NOT NULL DEFAULT 0;""");
    }

    if (!existingColumns.Contains("SimulatedHost"))
    {
        dbContext.Database.ExecuteSqlRaw("""ALTER TABLE "DeviceConfigurations" ADD COLUMN "SimulatedHost" TEXT NULL;""");
    }

    if (!existingColumns.Contains("SimulatedPort"))
    {
        dbContext.Database.ExecuteSqlRaw("""ALTER TABLE "DeviceConfigurations" ADD COLUMN "SimulatedPort" INTEGER NULL;""");
    }

    if (!existingColumns.Contains("SimulatorSettingsJson"))
    {
        dbContext.Database.ExecuteSqlRaw("""ALTER TABLE "DeviceConfigurations" ADD COLUMN "SimulatorSettingsJson" TEXT NULL;""");
    }
}

static void EnsureBlueprintIdColumnExists(AppDbContext dbContext)
{
    var connection = dbContext.Database.GetDbConnection();
    var shouldClose = connection.State != System.Data.ConnectionState.Open;
    if (shouldClose)
    {
        connection.Open();
    }

    try
    {
        using var checkCmd = connection.CreateCommand();
        checkCmd.CommandText = """PRAGMA table_info("DeviceConfigurations");""";
        using var reader = checkCmd.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), "BlueprintId", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }
    }
    finally
    {
        if (shouldClose)
        {
            connection.Close();
        }
    }

    dbContext.Database.ExecuteSqlRaw("""ALTER TABLE "DeviceConfigurations" ADD COLUMN "BlueprintId" TEXT NULL;""");
}

static void EnsureSqliteDirectoryExists(string connectionString)
{
    var sqliteBuilder = new SqliteConnectionStringBuilder(connectionString);
    if (sqliteBuilder.Mode == SqliteOpenMode.Memory ||
        string.IsNullOrWhiteSpace(sqliteBuilder.DataSource) ||
        string.Equals(sqliteBuilder.DataSource, ":memory:", StringComparison.OrdinalIgnoreCase))
    {
        return;
    }

    var fullPath = Path.GetFullPath(sqliteBuilder.DataSource);
    var directory = Path.GetDirectoryName(fullPath);
    if (!string.IsNullOrWhiteSpace(directory))
    {
        Directory.CreateDirectory(directory);
    }
}

public partial class Program;
