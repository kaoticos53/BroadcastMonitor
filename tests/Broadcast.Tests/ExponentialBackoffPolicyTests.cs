using Broadcast.Core;
using Broadcast.Transports;

namespace Broadcast.Tests;

public sealed class ExponentialBackoffPolicyTests
{
    [Fact]
    public void GetDelay_ScalesExponentially_AndCapsAtMaxDelay()
    {
        var policy = new ExponentialBackoffPolicy(new ExponentialBackoffOptions(
            InitialDelay: TimeSpan.FromMilliseconds(100),
            MaxDelay: TimeSpan.FromMilliseconds(500),
            Multiplier: 2.0,
            MaxAttempts: 5));

        Assert.Equal(TimeSpan.FromMilliseconds(100), policy.GetDelay(1));
        Assert.Equal(TimeSpan.FromMilliseconds(200), policy.GetDelay(2));
        Assert.Equal(TimeSpan.FromMilliseconds(400), policy.GetDelay(3));
        Assert.Equal(TimeSpan.FromMilliseconds(500), policy.GetDelay(4));
        Assert.Equal(TimeSpan.FromMilliseconds(500), policy.GetDelay(10));
    }

    [Fact]
    public async Task ExecuteWithRetryAsync_TransitionsConnectingToReconnectingToConnected()
    {
        var policy = new ExponentialBackoffPolicy(new ExponentialBackoffOptions(
            InitialDelay: TimeSpan.FromMilliseconds(10),
            MaxDelay: TimeSpan.FromMilliseconds(40),
            Multiplier: 2.0,
            MaxAttempts: 4));

        var states = new List<ConnectionState>();
        var attempts = 0;

        await policy.ExecuteWithRetryAsync(
            connectAction: _ =>
            {
                attempts++;
                if (attempts < 3)
                {
                    throw new IOException("Transient failure.");
                }

                return Task.CompletedTask;
            },
            onStateChanged: states.Add);

        Assert.Equal(3, attempts);
        Assert.Equal(
            [
                ConnectionState.Connecting,
                ConnectionState.Reconnecting,
                ConnectionState.Reconnecting,
                ConnectionState.Connected
            ],
            states);
    }

    [Fact]
    public async Task ExecuteWithRetryAsync_WhenMaxAttemptsExhausted_TransitionsToFaultedAndRethrows()
    {
        var policy = new ExponentialBackoffPolicy(new ExponentialBackoffOptions(
            InitialDelay: TimeSpan.FromMilliseconds(5),
            MaxDelay: TimeSpan.FromMilliseconds(20),
            Multiplier: 2.0,
            MaxAttempts: 2));

        var states = new List<ConnectionState>();
        var attempts = 0;

        await Assert.ThrowsAsync<IOException>(() =>
            policy.ExecuteWithRetryAsync(
                connectAction: _ =>
                {
                    attempts++;
                    throw new IOException("Always failing.");
                },
                onStateChanged: states.Add));

        Assert.Equal(2, attempts);
        Assert.Equal(
            [
                ConnectionState.Connecting,
                ConnectionState.Reconnecting,
                ConnectionState.Faulted
            ],
            states);
    }

    [Fact]
    public async Task ExecuteWithRetryAsync_RespectsCancellationToken()
    {
        var policy = new ExponentialBackoffPolicy(new ExponentialBackoffOptions(
            InitialDelay: TimeSpan.FromSeconds(10),
            MaxDelay: TimeSpan.FromSeconds(30),
            Multiplier: 2.0,
            MaxAttempts: 5));

        using var cts = new CancellationTokenSource();
        var attempts = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            policy.ExecuteWithRetryAsync(
                connectAction: _ =>
                {
                    attempts++;
                    cts.Cancel();
                    throw new IOException("Fail before cancel.");
                },
                cancellationToken: cts.Token));

        Assert.Equal(1, attempts);
    }
}
