using System.Text.Json.Serialization;
using Broadcast.Api.Endpoints;
using Broadcast.Api.Hubs;
using Broadcast.Api.Services;
using Broadcast.Contracts;
using Broadcast.Contracts.Persistence;
using Broadcast.Infrastructure.Messaging;
using Broadcast.Infrastructure.Persistence;
using Broadcast.Infrastructure.Profiles;
using Broadcast.Infrastructure.Runtime;
using Broadcast.Infrastructure.Scheduling;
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

var configuredProfilesDir = builder.Configuration["Broadcast:ProfilesDirectory"];
var baseProfilesDir = Path.Combine(AppContext.BaseDirectory, "profiles");
var contentRootProfilesDir = Path.Combine(builder.Environment.ContentRootPath, "profiles");
var profilesDirectory = !string.IsNullOrWhiteSpace(configuredProfilesDir)
    ? configuredProfilesDir
    : Directory.Exists(baseProfilesDir)
        ? baseProfilesDir
        : contentRootProfilesDir;

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IEventBus, InMemoryEventBus>();
builder.Services.AddSingleton<PollingScheduler>();
builder.Services.AddSingleton<IPollingScheduler>(sp => sp.GetRequiredService<PollingScheduler>());
builder.Services.AddSingleton<IDeviceRegistry, InMemoryDeviceRegistry>();
builder.Services.AddSingleton<IMonitoringStateStore, InMemoryMonitoringStateStore>();
builder.Services.AddSingleton<SnmpProfileLoader>();
builder.Services.AddSingleton(new DriverFactoryOptions(profilesDirectory));
builder.Services.AddSingleton<IDriverFactory, DriverFactory>();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(connectionString));

builder.Services.AddScoped<IDeviceRepository, SqliteDeviceRepository>();
builder.Services.AddScoped<IAlarmRepository, SqliteAlarmRepository>();
builder.Services.AddScoped<IDeviceConfigurationRepository, SqliteDeviceConfigurationRepository>();

builder.Services.AddSingleton<DeviceManagerService>();
builder.Services.AddSingleton<IDeviceManager>(sp => sp.GetRequiredService<DeviceManagerService>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<DeviceManagerService>());
builder.Services.AddHostedService<EventBusBridgeService>();

if (builder.Environment.IsDevelopment() && builder.Configuration.GetValue("Simulation:Enabled", true))
{
    builder.Services.AddHostedService<DevelopmentSimulationHostedService>();
}

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    dbContext.Database.EnsureCreated();
    // Ensure table exists when upgrading an existing SQLite file created before DeviceConfigurations was added.
    dbContext.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS "DeviceConfigurations" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_DeviceConfigurations" PRIMARY KEY,
            "Name" TEXT NOT NULL,
            "DriverType" TEXT NOT NULL,
            "Host" TEXT NOT NULL,
            "Port" INTEGER NOT NULL,
            "Enabled" INTEGER NOT NULL,
            "ProfilePath" TEXT NULL,
            "SettingsJson" TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_DeviceConfigurations_Enabled" ON "DeviceConfigurations" ("Enabled");
        """);
}

app.UseCors("FrontendDev");
app.MapMonitoringEndpoints();
app.MapConfigEndpoints();
app.MapHub<MonitoringHub>("/hubs/monitoring");

app.Run();

public partial class Program;
