using Broadcast.Contracts;
using Broadcast.Transports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Broadcast.Infrastructure.Snmp;

public static class SnmpTrapServiceCollectionExtensions
{
    public static IServiceCollection AddSnmpTrapReception(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(SnmpTrapOptions.SectionName);
        var options = new SnmpTrapOptions
        {
            Enabled = bool.TryParse(section["Enabled"], out var enabled) && enabled,
            Port = int.TryParse(section["Port"], out var port) ? port : 162,
            BindAddress = string.IsNullOrWhiteSpace(section["BindAddress"]) ? "0.0.0.0" : section["BindAddress"]!,
            AllowedCommunities = section.GetSection("AllowedCommunities").GetChildren()
                .Select(c => c.Value)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v!)
                .ToArray()
        };
        if (options.AllowedCommunities.Length == 0)
        {
            options.AllowedCommunities = null;
        }
        services.AddSingleton(options);

        if (options.Enabled)
        {
            services.AddSingleton<ISnmpTrapReceiver>(sp =>
                new SnmpTrapTransport(
                    new SnmpTrapTransportOptions(
                        Port: options.Port,
                        BindAddress: options.BindAddress,
                        AllowedCommunities: options.AllowedCommunities),
                    sp.GetService<TimeProvider>()));
            services.AddHostedService<SnmpTrapDispatcherService>();
        }

        return services;
    }
}
