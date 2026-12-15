using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.CandidateProfiles;
using JobPilot.Infrastructure.Persistence.Repositories;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class CandidateProfileTransactionTests
{
    [Theory]
    [InlineData("stale")]
    [InlineData("missing")]
    [InlineData("sql-error")]
    [InlineData("after-write")]
    public async Task Write_FailureOrMissing_RollsBackAndReleasesTransaction(string scenario)
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var observer = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(observer);
        await TestJwt.SeedAuthorAsync(observer);
        var appName = $"profile-test-{Guid.NewGuid():N}";
        var builder = new NpgsqlConnectionStringBuilder(database.GetConnectionString()) { ApplicationName = appName, Pooling = false };
        await using var source = NpgsqlDataSource.Create(builder.ConnectionString);
        var repository = new CandidateProfileRepository(source);
        var input = new CandidateProfileInput("Original", "Headline", null, null);
        var profile = (await repository.CreateAsync(TestJwt.UserId, input, default))!;
        if (scenario == "after-write")
        {
            await using var trigger = observer.CreateCommand("CREATE FUNCTION reject_profile_write() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'test rollback'; END $$; CREATE TRIGGER reject_profile_write AFTER UPDATE ON candidate_profiles FOR EACH ROW EXECUTE FUNCTION reject_profile_write();");
            await trigger.ExecuteNonQueryAsync();
        }

        if (scenario == "stale")
            await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => repository.UpdateAsync(TestJwt.UserId, profile.Id, 2, input, default));
        else if (scenario == "missing")
            Assert.Null(await repository.UpdateAsync(TestJwt.UserId, Guid.NewGuid(), 1, input, default));
        else
            await Assert.ThrowsAsync<PostgresException>(() => repository.UpdateAsync(TestJwt.UserId, profile.Id, 1, input with { FullName = scenario == "sql-error" ? new string('x', 201) : "Changed" }, default));

        using var sessionTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await WaitForSessionCountAsync(observer, appName, 0, sessionTimeout.Token);
        await using (var check = observer.CreateCommand("SELECT full_name, headline, version, deleted_at FROM candidate_profiles WHERE id = @id"))
        {
            check.Parameters.AddWithValue("id", profile.Id);
            await using var reader = await check.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal("Original", reader.GetString(0));
            Assert.Equal("Headline", reader.GetString(1));
            Assert.Equal(1, reader.GetInt64(2));
            Assert.True(reader.IsDBNull(3));
        }
        if (scenario == "after-write")
        {
            await using var drop = observer.CreateCommand("DROP TRIGGER reject_profile_write ON candidate_profiles; DROP FUNCTION reject_profile_write();");
            await drop.ExecuteNonQueryAsync();
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var updated = await repository.UpdateAsync(TestJwt.UserId, profile.Id, 1, input with { FullName = "After" }, timeout.Token);
        Assert.Equal(2, updated!.Version);
    }

    [Fact]
    public async Task Write_CancelledDuringObservedLockWait_ReleasesSessionAndPreservesRow()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var observer = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(observer);
        await TestJwt.SeedAuthorAsync(observer);
        var appName = $"profile-wait-{Guid.NewGuid():N}";
        var builder = new NpgsqlConnectionStringBuilder(database.GetConnectionString()) { ApplicationName = appName, Pooling = false };
        await using var source = NpgsqlDataSource.Create(builder.ConnectionString);
        var repository = new CandidateProfileRepository(source);
        var input = new CandidateProfileInput("Original", null, null, null);
        var profile = (await repository.CreateAsync(TestJwt.UserId, input, default))!;
        await using var blocker = await observer.OpenConnectionAsync();
        await using var transaction = await blocker.BeginTransactionAsync();
        await using (var locked = new NpgsqlCommand("SELECT id FROM candidate_profiles WHERE id = @id FOR UPDATE", blocker, transaction))
        {
            locked.Parameters.AddWithValue("id", profile.Id);
            await locked.ExecuteScalarAsync();
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var write = repository.UpdateAsync(TestJwt.UserId, profile.Id, 1, input with { FullName = "Changed" }, cancellation.Token);
        await using var waiting = observer.CreateCommand("SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE application_name = @app AND @blocker = ANY(pg_blocking_pids(pid)))");
        waiting.Parameters.AddWithValue("app", appName);
        waiting.Parameters.AddWithValue("blocker", blocker.ProcessID);
        while (!(bool)(await waiting.ExecuteScalarAsync(timeout.Token))!)
        {
            if (write.IsCompleted) await write;
            await Task.Delay(20, timeout.Token);
        }
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write);
        await WaitForSessionCountAsync(observer, appName, 0, timeout.Token);
        await transaction.CommitAsync(timeout.Token);
        var unchanged = await repository.GetAsync(TestJwt.UserId, timeout.Token);
        Assert.Equal("Original", unchanged!.FullName);
        Assert.Equal(1, unchanged.Version);
        var updated = await repository.UpdateAsync(TestJwt.UserId, profile.Id, 1, input with { FullName = "After" }, timeout.Token);
        Assert.Equal(2, updated!.Version);
    }

    private static async Task WaitForSessionCountAsync(NpgsqlDataSource observer, string applicationName, long expected, CancellationToken cancellationToken)
    {
        while (true)
        {
            await using var sessions = observer.CreateCommand("SELECT count(*) FROM pg_stat_activity WHERE application_name = @app");
            sessions.Parameters.AddWithValue("app", applicationName);
            var actual = (long)(await sessions.ExecuteScalarAsync(cancellationToken))!;
            if (actual == expected) return;
            await Task.Delay(20, cancellationToken);
        }
    }
}
