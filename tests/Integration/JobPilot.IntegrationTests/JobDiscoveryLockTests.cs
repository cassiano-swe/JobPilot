using JobPilot.Infrastructure.Jobs;
using JobPilot.Infrastructure.Persistence.Repositories;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class JobDiscoveryLockTests
{
    [Fact]
    public async Task QueuedSameKeyHandoff_NewLeaseRemainsLocallyBusy()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        var discoveryLock = new PostgresJobDiscoveryLock(source);
        var owner = Guid.NewGuid();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var first = await discoveryLock.TryAcquireAsync(owner, "greenhouse", "first", timeout.Token);
        await using var blocker = await discoveryLock.TryAcquireAsync(owner, "greenhouse", "blocker", timeout.Token);
        var queued = discoveryLock.TryAcquireAsync(owner, "greenhouse", "target", timeout.Token);
        var priority = discoveryLock.TryAcquireScheduledAsync(owner, "greenhouse", "target", timeout.Token);
        await first!.DisposeAsync();
        await using var previous = await priority.WaitAsync(timeout.Token);
        Assert.NotNull(previous);
        Assert.False(queued.IsCompleted);
        await previous!.DisposeAsync();
        await using var current = await queued.WaitAsync(timeout.Token);
        Assert.NotNull(current);
        Assert.Null(await discoveryLock.TryAcquireAsync(owner, "greenhouse", "target", timeout.Token));
    }

    [Fact]
    public async Task FullManualQueue_ScheduledWaiterProgresses_WhenSameKeyManualWaiterCancels()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        var discoveryLock = new PostgresJobDiscoveryLock(source);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var manualCancellation = new CancellationTokenSource();
        using var otherCancellation = new CancellationTokenSource();
        var owner = Guid.NewGuid();
        await using var first = await discoveryLock.TryAcquireAsync(owner, "greenhouse", "held-1", timeout.Token);
        await using var second = await discoveryLock.TryAcquireAsync(owner, "greenhouse", "held-2", timeout.Token);
        var waiting = discoveryLock.TryAcquireAsync(owner, "greenhouse", "same", manualCancellation.Token);
        var others = Enumerable.Range(0, 31).Select(i =>
            discoveryLock.TryAcquireAsync(owner, "greenhouse", $"queued-{i}", otherCancellation.Token)).ToArray();
        await Assert.ThrowsAsync<JobPilot.Application.UseCases.Jobs.JobDiscoveryCapacityException>(() =>
            discoveryLock.TryAcquireAsync(owner, "greenhouse", "overflow", timeout.Token));
        var scheduled = discoveryLock.TryAcquireScheduledAsync(owner, "greenhouse", "same", timeout.Token);
        Assert.False(scheduled.IsCompleted);
        manualCancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        await first!.DisposeAsync();
        await using var recovered = await scheduled.WaitAsync(timeout.Token);
        Assert.NotNull(recovered);
        Assert.Null(await discoveryLock.TryAcquireAsync(owner, "greenhouse", "same", timeout.Token));
        Assert.All(others, pending => Assert.False(pending.IsCompleted));
        otherCancellation.Cancel();
        foreach (var pending in others) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await recovered!.DisposeAsync();
        await second!.DisposeAsync();
        await using var afterFirst = await discoveryLock.TryAcquireAsync(owner, "greenhouse", "after-1", timeout.Token);
        await using var afterSecond = await discoveryLock.TryAcquireAsync(owner, "greenhouse", "after-2", timeout.Token);
        Assert.NotNull(afterFirst);
        Assert.NotNull(afterSecond);
    }

    [Fact]
    public async Task Admission_WhenSaturated_WaitsForCapacityAndRecovers()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        var discoveryLock = new PostgresJobDiscoveryLock(source);
        var owner = Guid.NewGuid();
        await using var first = await discoveryLock.TryAcquireAsync(owner, "greenhouse", "first", default);
        await using var second = await discoveryLock.TryAcquireAsync(owner, "greenhouse", "second", default);
        Assert.NotNull(first);
        Assert.NotNull(second);

        var waiting = discoveryLock.TryAcquireAsync(owner, "greenhouse", "third", default);
        Assert.False(waiting.IsCompleted);
        using var cancellation = new CancellationTokenSource();
        var cancelled = discoveryLock.TryAcquireAsync(owner, "greenhouse", "fourth", cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        await first.DisposeAsync();
        await using var third = await waiting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(third);
    }

    [Fact]
    public async Task AdvisoryLock_IsNonBlockingScopedAndReusableWithPoolSizeOne()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        var builder = new NpgsqlConnectionStringBuilder(database.GetConnectionString()) { MaxPoolSize = 1 };
        await using var firstSource = NpgsqlDataSource.Create(builder.ConnectionString);
        await using var secondSource = NpgsqlDataSource.Create(database.GetConnectionString());
        var firstLock = new PostgresJobDiscoveryLock(firstSource);
        var secondLock = new PostgresJobDiscoveryLock(secondSource);
        var owner = Guid.NewGuid();

        await using (var held = Assert.IsAssignableFrom<IAsyncDisposable>(
            await firstLock.TryAcquireAsync(owner, "greenhouse", "board", default)))
        {
            Assert.Null(await secondLock.TryAcquireAsync(owner, "greenhouse", "board", default));
            await using var independent = await secondLock.TryAcquireAsync(owner, "greenhouse", "other", default);
            Assert.NotNull(independent);
        }

        await using var reacquired = await firstLock.TryAcquireAsync(owner, "greenhouse", "board", default);
        Assert.NotNull(reacquired);
    }

    [Fact]
    public async Task SessionTermination_CancelsLeaseAndDoesNotLeaveAReusableLockedSession()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        var lockConnection = new NpgsqlConnectionStringBuilder(database.GetConnectionString()) { ApplicationName = "cp06-lock-loss" };
        await using var lockSource = NpgsqlDataSource.Create(lockConnection.ConnectionString);
        await using var observer = NpgsqlDataSource.Create(database.GetConnectionString());
        var discoveryLock = new PostgresJobDiscoveryLock(lockSource);
        var owner = Guid.NewGuid();
        await using var lease = await discoveryLock.TryAcquireAsync(owner, "greenhouse", "board", default);
        Assert.NotNull(lease);

        await using (var terminate = observer.CreateCommand("SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE application_name = 'cp06-lock-loss'"))
        {
            Assert.True((bool)(await terminate.ExecuteScalarAsync())!);
        }

        var lost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = lease.ConnectionLost.Register(lost.SetResult);
        await lost.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await lease.DisposeAsync();
        await using var reacquired = await discoveryLock.TryAcquireAsync(owner, "greenhouse", "board", default);
        Assert.NotNull(reacquired);
    }

    [Fact]
    public async Task ScheduledOwnerQuery_ReturnsOnlyActiveUsersInStablePages()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        var active = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() }.Order().ToArray();
        foreach (var id in active)
            await InsertUserAsync(source, id, true);
        await InsertUserAsync(source, Guid.NewGuid(), false);
        var repository = new JobDiscoveryOwnerRepository(source);

        var first = await repository.ListActiveAsync(null, 2, default);
        var second = await repository.ListActiveAsync(first[^1], 2, default);

        Assert.Equal(active, first.Concat(second));
    }

    private static async Task InsertUserAsync(NpgsqlDataSource source, Guid id, bool active)
    {
        await using var command = source.CreateCommand("INSERT INTO users (id, name, email, password_hash, active) VALUES (@id, 'User', @email, 'hash', @active)");
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("email", $"{id:N}@example.test");
        command.Parameters.AddWithValue("active", active);
        await command.ExecuteNonQueryAsync();
    }
}
