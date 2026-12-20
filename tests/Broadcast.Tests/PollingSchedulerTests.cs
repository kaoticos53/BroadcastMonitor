using Broadcast.Infrastructure.Scheduling;

namespace Broadcast.Tests;

public sealed class PollingSchedulerTests
{
    [Fact]
    public async Task PollingScheduler_ExecutesPeriodically_ContinuesAfterError_AndStopsOnStopJob()
    {
        var errors = new List<(string JobId, Exception Exception)>();
        var tickCount = 0;
        var enoughTicks = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var scheduler = new PollingScheduler(
            onError: (jobId, ex) =>
            {
                lock (errors)
                {
                    errors.Add((jobId, ex));
                }
            });

        scheduler.StartJob(
            jobId: "poll-dev-1",
            interval: TimeSpan.FromMilliseconds(25),
            callback: _ =>
            {
                var current = Interlocked.Increment(ref tickCount);
                if (current == 2)
                {
                    throw new InvalidOperationException("Transient polling failure.");
                }

                if (current >= 4)
                {
                    enoughTicks.TrySetResult();
                }

                return Task.CompletedTask;
            },
            runImmediately: true);

        Assert.Contains("poll-dev-1", scheduler.ActiveJobs);

        await enoughTicks.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await scheduler.StopJobAsync("poll-dev-1");

        var countAfterStop = Volatile.Read(ref tickCount);
        await Task.Delay(TimeSpan.FromMilliseconds(100));

        Assert.True(countAfterStop >= 4);
        Assert.Equal(countAfterStop, Volatile.Read(ref tickCount));
        Assert.DoesNotContain("poll-dev-1", scheduler.ActiveJobs);

        lock (errors)
        {
            Assert.Single(errors);
            Assert.Equal("poll-dev-1", errors[0].JobId);
            Assert.IsType<InvalidOperationException>(errors[0].Exception);
        }
    }

    [Fact]
    public async Task PollingScheduler_RejectsDuplicateActiveJobId()
    {
        await using var scheduler = new PollingScheduler();

        scheduler.StartJob("dup-job", TimeSpan.FromSeconds(10), _ => Task.CompletedTask);

        Assert.Throws<InvalidOperationException>(() =>
            scheduler.StartJob("dup-job", TimeSpan.FromSeconds(10), _ => Task.CompletedTask));

        await scheduler.StopJobAsync("dup-job");
    }
}
