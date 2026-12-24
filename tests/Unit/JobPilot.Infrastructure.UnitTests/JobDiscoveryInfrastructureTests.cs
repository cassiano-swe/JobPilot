using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using JobPilot.Infrastructure.Jobs;
using Xunit;

namespace JobPilot.Infrastructure.UnitTests;

public sealed class JobDiscoveryInfrastructureTests
{
    [Fact]
    public void LockKey_IsStableCanonicalAndOwnerScoped()
    {
        var owner = Guid.Parse("7b7db4ac-21a4-4a22-969b-894455155a60");
        var key = JobDiscoveryLockKey.Create(owner, "greenhouse", "example");

        Assert.Equal(key, JobDiscoveryLockKey.Create(owner, "GREENHOUSE", "EXAMPLE"));
        Assert.NotEqual(key, JobDiscoveryLockKey.Create(Guid.NewGuid(), "greenhouse", "example"));
        Assert.NotEqual(key, JobDiscoveryLockKey.Create(owner, "greenhouse", "other"));
    }

    [Fact]
    public async Task ResilientProvider_RetriesTransientFailureAtMostThreeTotalAttempts()
    {
        var raw = new ScriptedProvider(
            new JobProviderException(isTransient: true),
            new JobProviderException(isTransient: true),
            Array.Empty<ProviderJob>());
        var delay = new ImmediateDelay();
        var provider = new ResilientJobProvider(raw, new ExternalRequestGate(), delay, TimeProvider.System);

        Assert.Empty(await provider.FetchAsync("board", default));

        Assert.Equal(3, raw.Calls);
        Assert.Equal(2, delay.Calls);
    }

    [Fact]
    public async Task ResilientProvider_RetriesTimeoutAfterLongProviderAttempt()
    {
        var clock = new AdvancingClock();
        var raw = new SlowFailureProvider(clock);
        var provider = new ResilientJobProvider(raw, new ExternalRequestGate(), new ImmediateDelay(), clock);

        Assert.Empty(await provider.FetchAsync("board", default));
        Assert.Equal(2, raw.Calls);
    }

    [Fact]
    public async Task ResilientProvider_ThreeTransientFailures_StopsAfterThirdAttempt()
    {
        var raw = new ScriptedProvider(new JobProviderException(true), new JobProviderException(true), new JobProviderException(true));
        var delay = new ImmediateDelay();
        var provider = new ResilientJobProvider(raw, new ExternalRequestGate(), delay, TimeProvider.System);
        await Assert.ThrowsAsync<JobProviderException>(() => provider.FetchAsync("board", default));
        Assert.Equal(3, raw.Calls);
        Assert.Equal(2, delay.Calls);
    }

    [Fact]
    public async Task RetryDelay_RespectsLimitBudgetAndCancellation()
    {
        var delay = new JobRetryDelay();
        Assert.True(await delay.WaitAsync(1, TimeSpan.Zero, TimeSpan.FromSeconds(10), default));
        Assert.False(await delay.WaitAsync(1, TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(10), default));
        Assert.False(await delay.WaitAsync(1, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(4), default));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            delay.WaitAsync(1, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10), cancellation.Token));
    }

    [Fact]
    public async Task ResilientProvider_CancellationDuringBackoff_DoesNotRetry()
    {
        var raw = new ScriptedProvider(new JobProviderException(true, TimeSpan.FromSeconds(5)), Array.Empty<ProviderJob>());
        var delay = new SignallingDelay();
        var provider = new ResilientJobProvider(raw, new ExternalRequestGate(), delay, TimeProvider.System);
        using var cancellation = new CancellationTokenSource();
        var work = provider.FetchAsync("board", cancellation.Token);
        await delay.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work);
        Assert.Equal(1, raw.Calls);
    }

    [Fact]
    public async Task ResilientProvider_DoesNotRetryNonTransientOrExcessiveRetryAfter()
    {
        foreach (var exception in new[]
        {
            new JobProviderException(),
            new JobProviderException(isTransient: true, TimeSpan.FromSeconds(6))
        })
        {
            var raw = new ScriptedProvider(exception, Array.Empty<ProviderJob>());
            var provider = new ResilientJobProvider(raw, new ExternalRequestGate(), new JobRetryDelay(), TimeProvider.System);

            await Assert.ThrowsAsync<JobProviderException>(() => provider.FetchAsync("board", default));
            Assert.Equal(1, raw.Calls);
        }
    }

    [Fact]
    public async Task ExternalRequestGate_AllowsAtMostTwoConcurrentCalls()
    {
        using var gate = new ExternalRequestGate();
        var active = 0;
        var maximum = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;

        async Task<int> Operation(CancellationToken token)
        {
            var current = Interlocked.Increment(ref active);
            maximum = Math.Max(maximum, current);
            if (Interlocked.Increment(ref count) == 2) started.SetResult();
            await release.Task.WaitAsync(token);
            Interlocked.Decrement(ref active);
            return 1;
        }

        var calls = Enumerable.Range(0, 4).Select(_ => gate.RunAsync(Operation, default)).ToArray();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, Volatile.Read(ref active));
        release.SetResult();
        await Task.WhenAll(calls);
        Assert.Equal(2, maximum);
    }

    private sealed class ImmediateDelay : IJobRetryDelay
    {
        public int Calls { get; private set; }

        public Task<bool> WaitAsync(int retryNumber, TimeSpan? retryAfter, TimeSpan remainingBudget, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(true);
        }
    }

    private sealed class SignallingDelay : IJobRetryDelay
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<bool> WaitAsync(int retryNumber, TimeSpan? retryAfter, TimeSpan remainingBudget, CancellationToken cancellationToken)
        {
            var pending = new JobRetryDelay().WaitAsync(retryNumber, retryAfter, remainingBudget, cancellationToken);
            Started.TrySetResult();
            return pending;
        }
    }

    private sealed class AdvancingClock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public void Advance(TimeSpan duration) => ticks += duration.Ticks;
    }

    private sealed class SlowFailureProvider(AdvancingClock clock) : IJobProvider
    {
        public int Calls { get; private set; }
        public IReadOnlyList<string> Boards => ["board"];

        public Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken)
        {
            Calls++;
            clock.Advance(TimeSpan.FromSeconds(20));
            return Calls == 1
                ? Task.FromException<IReadOnlyList<ProviderJob>>(new JobProviderException(isTransient: true))
                : Task.FromResult<IReadOnlyList<ProviderJob>>([]);
        }
    }

    private sealed class ScriptedProvider(params object[] outcomes) : IJobProvider
    {
        private readonly Queue<object> outcomes = new(outcomes);
        public int Calls { get; private set; }
        public IReadOnlyList<string> Boards => ["board"];

        public Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken)
        {
            Calls++;
            var outcome = outcomes.Dequeue();
            return outcome is Exception exception
                ? Task.FromException<IReadOnlyList<ProviderJob>>(exception)
                : Task.FromResult<IReadOnlyList<ProviderJob>>((IReadOnlyList<ProviderJob>)outcome);
        }
    }
}
