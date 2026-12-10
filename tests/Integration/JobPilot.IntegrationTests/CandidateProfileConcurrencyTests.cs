using JobPilot.Application.UseCases.CandidateProfiles;
using JobPilot.Application.Exceptions;
using JobPilot.Infrastructure.Persistence.Repositories;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class CandidateProfileConcurrencyTests
{
    [Fact]
    public async Task ConcurrentUpdates_WithSameVersion_ExactlyOneSucceeds()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await TestJwt.SeedAuthorAsync(source);
        var repository = new CandidateProfileRepository(source);
        var input = new CandidateProfileInput("Candidate", null, null, null);
        var profile = (await repository.CreateAsync(TestJwt.UserId, input, default))!;

        async Task<bool> Write(string name)
        {
            try { return await repository.UpdateAsync(TestJwt.UserId, profile.Id, profile.Version, input with { FullName = name }, default) is not null; }
            catch (OptimisticConcurrencyException) { return false; }
        }
        var results = await Task.WhenAll(Write("First"), Write("Second"));

        Assert.Single(results, x => x);
        var current = await repository.GetAsync(TestJwt.UserId, default);
        Assert.Equal(2, current!.Version);
        Assert.Contains(current.FullName, new[] { "First", "Second" });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateAndDelete_OrderedWrites_RespectVersionAndHistory(bool updateFirst)
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await TestJwt.SeedAuthorAsync(source);
        var repository = new CandidateProfileRepository(source);
        var input = new CandidateProfileInput("Candidate", null, null, null);
        var profile = (await repository.CreateAsync(TestJwt.UserId, input, default))!;

        if (updateFirst)
        {
            var updated = await repository.UpdateAsync(TestJwt.UserId, profile.Id, 1, input with { FullName = "Updated" }, default);
            Assert.Equal(2, updated!.Version);
            await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => repository.DeleteAsync(TestJwt.UserId, profile.Id, 1, default));
            Assert.True(await repository.DeleteAsync(TestJwt.UserId, profile.Id, 2, default));
        }
        else
        {
            Assert.True(await repository.DeleteAsync(TestJwt.UserId, profile.Id, 1, default));
            Assert.Null(await repository.UpdateAsync(TestJwt.UserId, profile.Id, 1, input, default));
        }
        Assert.False(await repository.DeleteAsync(TestJwt.UserId, profile.Id, 1, default));
        var replacement = (await repository.CreateAsync(TestJwt.UserId, input, default))!;
        Assert.NotEqual(profile.Id, replacement.Id);
        Assert.Null(await repository.UpdateAsync(TestJwt.UserId, profile.Id, 1, input, default));
        Assert.False(await repository.DeleteAsync(Guid.NewGuid(), replacement.Id, 1, default));
        Assert.Null(await repository.UpdateAsync(Guid.NewGuid(), replacement.Id, 1, input with { FullName = "Unauthorized" }, default));
        Assert.Equal(1, (await repository.GetAsync(TestJwt.UserId, default))!.Version);
        await using var command = source.CreateCommand("SELECT count(*) FILTER (WHERE deleted_at IS NULL), count(*) FILTER (WHERE deleted_at IS NOT NULL), max(version) FILTER (WHERE deleted_at IS NOT NULL) FROM candidate_profiles WHERE user_id = @owner");
        command.Parameters.AddWithValue("owner", TestJwt.UserId);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(1, reader.GetInt64(0));
        Assert.Equal(1, reader.GetInt64(1));
        Assert.Equal(updateFirst ? 3 : 2, reader.GetInt64(2));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateAndDelete_BlockedConcurrentWrites_RespectCommittedVersionAndHistory(bool updateFirst)
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await TestJwt.SeedAuthorAsync(source);
        var repository = new CandidateProfileRepository(source);
        var input = new CandidateProfileInput("Candidate", null, null, null);
        var profile = (await repository.CreateAsync(TestJwt.UserId, input, default))!;
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var set = updateFirst
            ? "full_name = 'Updated', version = version + 1"
            : "deleted_at = now(), version = version + 1";
        await using var first = new NpgsqlCommand($"UPDATE candidate_profiles SET {set} WHERE id = @id AND user_id = @owner AND version = @version AND deleted_at IS NULL", connection, transaction);
        first.Parameters.AddWithValue("id", profile.Id);
        first.Parameters.AddWithValue("owner", TestJwt.UserId);
        first.Parameters.AddWithValue("version", profile.Version);
        Assert.Equal(1, await first.ExecuteNonQueryAsync());

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var competingWrite = updateFirst
            ? repository.DeleteAsync(TestJwt.UserId, profile.Id, profile.Version, timeout.Token)
            : UpdateAsBoolean();

        async Task<bool> UpdateAsBoolean() =>
            await repository.UpdateAsync(TestJwt.UserId, profile.Id, profile.Version, input, timeout.Token) is not null;

        // Observe the actual PostgreSQL lock wait before allowing the first transaction to commit.
        await using var observer = await source.OpenConnectionAsync(timeout.Token);
        await using var blocked = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE @blocker = ANY(pg_blocking_pids(pid)))", observer);
        blocked.Parameters.AddWithValue("blocker", connection.ProcessID);
        while (!(bool)(await blocked.ExecuteScalarAsync(timeout.Token))!)
        {
            if (competingWrite.IsCompleted) await competingWrite;
            await Task.Delay(20, timeout.Token);
        }
        Assert.False(competingWrite.IsCompleted);
        await transaction.CommitAsync(timeout.Token);

        if (updateFirst)
            await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => competingWrite);
        else
            Assert.False(await competingWrite);

        await using var verify = source.CreateCommand("SELECT full_name, version, deleted_at IS NOT NULL FROM candidate_profiles WHERE id = @id AND user_id = @owner");
        verify.Parameters.AddWithValue("id", profile.Id);
        verify.Parameters.AddWithValue("owner", TestJwt.UserId);
        await using var reader = await verify.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(updateFirst ? "Updated" : "Candidate", reader.GetString(0));
        Assert.Equal(2, reader.GetInt64(1));
        Assert.Equal(!updateFirst, reader.GetBoolean(2));
        Assert.False(await reader.ReadAsync());
    }

    [Fact]
    public async Task Write_CancelledToken_DoesNotModifyRow()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await TestJwt.SeedAuthorAsync(source);
        var repository = new CandidateProfileRepository(source);
        var input = new CandidateProfileInput("Candidate", null, null, null);
        var profile = (await repository.CreateAsync(TestJwt.UserId, input, default))!;
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.UpdateAsync(TestJwt.UserId, profile.Id, profile.Version, input, cancellation.Token));
        Assert.Equal(1, (await repository.GetAsync(TestJwt.UserId, default))!.Version);
    }
}
