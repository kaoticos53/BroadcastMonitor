using Broadcast.Core;

namespace Broadcast.Contracts;

public interface IDeviceDriver : IAsyncDisposable
{
    Device Device { get; }
    ConnectionState ConnectionState { get; }

    Task StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    Task<CommandResult> ExecuteCommandAsync(Command command, CancellationToken cancellationToken = default);
}
