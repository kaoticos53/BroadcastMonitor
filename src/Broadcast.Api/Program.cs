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

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IEventBus, InMemoryEventBus>();
builder.Services.AddSingleton<PollingScheduler>();
builder.Services.AddSingleton<IPollingScheduler>(sp => sp.GetRequiredService<PollingScheduler>());
builder.Services.AddSingleton<IDeviceRegistry, InMemoryDeviceRegistry>();
builder.Services.AddSingleton<IMonitoringStateStore, InMemoryMonitoringStateStore>();
builder.Services.AddSingleton<SnmpProfileLoader>();

builder.Services.AddDbContext<BroadcastDbContext>(options =>
    options.UseSqlite(connectionString));

builder.Services.AddScoped<IDeviceRepository, SqliteDeviceRepository>();
builder.Services.AddScoped<IAlarmRepository, SqliteAlarmRepository>();

builder.Services.AddHostedService<EventBusBridgeService>();

if (builder.Environment.IsDevelopment() && builder.Configuration.GetValue("Simulation:Enabled", true))
{
    builder.Services.AddHostedService<DevelopmentSimulationHostedService>();
}

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<BroadcastDbContext>();
    dbContext.Database.EnsureCreated();
}

app.UseCors("FrontendDev");
app.MapMonitoringEndpoints();
app.MapHub<MonitoringHub>("/hubs/monitoring");

app.Run();

public partial class Program;
