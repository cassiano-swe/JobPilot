using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using JobPilot.Domain.Entities;
using JobPilot.Infrastructure.Jobs;
using JobPilot.Infrastructure.Persistence.Repositories;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class JobDiscoveryAdmissionTests
{
    [Fact]
    public async Task ScheduledThirdOwner_WaitsForManualCapacity_AndBusinessPoolRemainsAvailable()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        var businessConnection = new NpgsqlConnectionStringBuilder(database.GetConnectionString()) { MaxPoolSize = 1 };
        await using var business = NpgsqlDataSource.Create(businessConnection.ConnectionString);
        await DatabaseMigrations.ApplyAllAsync(business);
        var ids = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).Order().ToArray();
        var users = new UserRepository(business);
        foreach (var id in ids)
            await users.CreateAsync(User.Reconstitute(id, "User", $"{id:N}@example.test", "hash", true), default);
        await using var lockSource = NpgsqlDataSource.Create(database.GetConnectionString());
        var discoveryLock = new PostgresJobDiscoveryLock(lockSource);
        var provider = new BlockingProvider();
        var repository = new JobRepository(business);
        var handler = new RunJobSourceDiscoveryHandler(provider, repository, discoveryLock);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        var first = handler.HandleAsync(ids[0], "board", timeout.Token);
        var second = handler.HandleAsync(ids[1], "board", timeout.Token);
        await provider.Started.Task.WaitAsync(timeout.Token);
        var telemetry = new TestTelemetry();
        var scheduledHandler = new RunScheduledJobDiscoveryHandler(provider, new JobDiscoveryOwnerRepository(business), handler, telemetry);
        var scheduled = scheduledHandler.HandleAsync(timeout.Token);
        await telemetry.BusyObserved.Task.WaitAsync(timeout.Token);
        Assert.False(scheduled.IsCompleted);
        Assert.Empty(await repository.ListAsync(ids[2], 10, 0, timeout.Token));

        provider.Release.SetResult();
        var manualResults = await Task.WhenAll(first, second).WaitAsync(timeout.Token);
        var scheduledResult = await scheduled.WaitAsync(timeout.Token);
        Assert.All(manualResults, result => Assert.Equal(JobSourceDiscoveryStatus.Processed, result.Status));
        Assert.Equal(2, scheduledResult.Busy);
        Assert.Equal(1, scheduledResult.Processed);
        Assert.Equal(3, provider.Calls);
    }

    private sealed class TestTelemetry : IJobDiscoveryTelemetry
    {
        private int busy;
        public TaskCompletionSource BusyObserved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IDisposable? BeginSource(Guid owner, string board, string trigger) => null;
        public void Record(Guid owner, string board, string trigger, JobSourceDiscoveryResult result, TimeSpan elapsed)
        {
            if (result.Status == JobSourceDiscoveryStatus.Busy && Interlocked.Increment(ref busy) == 2)
                BusyObserved.TrySetResult();
        }
    }

    private sealed class BlockingProvider : IJobProvider
    {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<string> Boards => ["board"];

        public async Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref calls) == 2) Started.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return [];
        }
    }
}
