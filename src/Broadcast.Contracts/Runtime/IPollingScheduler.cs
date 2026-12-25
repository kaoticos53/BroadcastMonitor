namespace Broadcast.Contracts;

public interface IPollingScheduler : IAsyncDisposable
{
    IReadOnlyCollection<string> ActiveJobs { get; }

    void StartJob(
        string jobId,
        TimeSpan interval,
        Func<CancellationToken, Task> callback,
        bool runImmediately = false,
        CancellationToken cancellationToken = default);

    Task StopJobAsync(string jobId);
    Task StopAllAsync();
}
