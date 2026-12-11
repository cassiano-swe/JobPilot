using JobPilot.Application.UseCases.CandidateProfiles;
using JobPilot.Application.Exceptions;
using JobPilot.Infrastructure.Persistence.Repositories;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class CandidateProfileSoftDeleteTests
{
    [Fact]
    public async Task Upgrade_RetainsRowsAndRestrictsPhysicalUserDeletion()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        var migrations = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "migrations"), "*.sql").OrderBy(x => x, StringComparer.Ordinal).ToArray();
        foreach (var path in migrations.Where(x => string.CompareOrdinal(Path.GetFileName(x), "006_") < 0))
        {
            await using var migration = source.CreateCommand(await File.ReadAllTextAsync(path));
            await migration.ExecuteNonQueryAsync();
        }
        await TestJwt.SeedAuthorAsync(source);
        await using (var insert = source.CreateCommand("INSERT INTO candidate_profiles (id, user_id, full_name, created_at, updated_at) VALUES (gen_random_uuid(), @owner, 'Existing', now(), now())"))
        {
            insert.Parameters.AddWithValue("owner", TestJwt.UserId);
            await insert.ExecuteNonQueryAsync();
        }
        await using (var migration = source.CreateCommand(await File.ReadAllTextAsync(migrations.Single(x => Path.GetFileName(x).StartsWith("006_", StringComparison.Ordinal)))))
            await migration.ExecuteNonQueryAsync();

        await using (var read = source.CreateCommand("SELECT full_name FROM candidate_profiles WHERE user_id = @owner AND deleted_at IS NULL"))
        {
            read.Parameters.AddWithValue("owner", TestJwt.UserId);
            Assert.Equal("Existing", await read.ExecuteScalarAsync());
        }
        await using var delete = source.CreateCommand("DELETE FROM users WHERE id = @owner");
        delete.Parameters.AddWithValue("owner", TestJwt.UserId);
        var error = await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
    }

    [Fact]
    public async Task Delete_RetainsHistoryAndAllowsExactlyOneNewActiveProfile()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await TestJwt.SeedAuthorAsync(source);
        var repository = new CandidateProfileRepository(source);
        var input = new CandidateProfileInput("Candidate", null, null, null);
        var old = await repository.CreateAsync(TestJwt.UserId, input, default);

        Assert.True(await repository.DeleteAsync(TestJwt.UserId, old!.Id, old.Version, default));
        await using var history = source.CreateCommand("SELECT deleted_at, updated_at FROM candidate_profiles WHERE id = @id");
        history.Parameters.AddWithValue("id", old!.Id);
        DateTime deletedAt;
        await using (var reader = await history.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            deletedAt = reader.GetDateTime(0);
            Assert.Equal(deletedAt, reader.GetDateTime(1));
        }
        Assert.False(await repository.DeleteAsync(TestJwt.UserId, old!.Id, old.Version, default));
        Assert.Null(await repository.GetAsync(TestJwt.UserId, default));
        Assert.Null(await repository.UpdateAsync(TestJwt.UserId, old!.Id, old.Version, input, default));
        await using (var timestamp = source.CreateCommand("SELECT deleted_at FROM candidate_profiles WHERE id = @id"))
        {
            timestamp.Parameters.AddWithValue("id", old.Id);
            Assert.Equal(deletedAt, await timestamp.ExecuteScalarAsync());
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => repository.CreateAsync(TestJwt.UserId, input, default)));
        var created = Assert.Single(results, x => x is not null);
        Assert.NotEqual(old.Id, created!.Id);
        await using var count = source.CreateCommand("SELECT count(*) FROM candidate_profiles WHERE deleted_at IS NULL");
        Assert.Equal(1L, await count.ExecuteScalarAsync());
        await using var total = source.CreateCommand("SELECT count(*) FROM candidate_profiles WHERE user_id = @owner");
        total.Parameters.AddWithValue("owner", TestJwt.UserId);
        Assert.Equal(2L, await total.ExecuteScalarAsync());
        var beforeUnauthorized = await ReadHistoryAsync(source, old.Id);
        Assert.Equal(("Candidate", 2L, deletedAt), beforeUnauthorized);
        Assert.Null(await repository.UpdateAsync(Guid.NewGuid(), old.Id, old.Version, input with { FullName = "Unauthorized" }, default));
        Assert.False(await repository.DeleteAsync(Guid.NewGuid(), old.Id, old.Version, default));
        Assert.Equal(beforeUnauthorized, await ReadHistoryAsync(source, old.Id));
    }

    [Fact]
    public async Task ConcurrentUpdateAndDelete_NeverRevivesDeletedProfile()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await TestJwt.SeedAuthorAsync(source);
        var repository = new CandidateProfileRepository(source);
        var input = new CandidateProfileInput("Candidate", null, null, null);
        var profile = (await repository.CreateAsync(TestJwt.UserId, input, default))!;

        async Task<bool> TryUpdate()
        {
            try { return await repository.UpdateAsync(TestJwt.UserId, profile.Id, profile.Version, input, default) is not null; }
            catch (OptimisticConcurrencyException) { return false; }
        }
        async Task<bool> TryDelete()
        {
            try { return await repository.DeleteAsync(TestJwt.UserId, profile.Id, profile.Version, default); }
            catch (OptimisticConcurrencyException) { return false; }
        }
        var results = await Task.WhenAll(TryDelete(), TryUpdate());

        Assert.Single(results, success => success);
        await using var command = source.CreateCommand("SELECT version, deleted_at IS NOT NULL FROM candidate_profiles WHERE id = @id");
        command.Parameters.AddWithValue("id", profile.Id);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(2, reader.GetInt64(0));
        Assert.Equal(results[0], reader.GetBoolean(1));
    }
    private static async Task<(string Name, long Version, DateTime DeletedAt)> ReadHistoryAsync(NpgsqlDataSource source, Guid id)
    {
        await using var command = source.CreateCommand("SELECT full_name, version, deleted_at FROM candidate_profiles WHERE id = @id");
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        var row = (reader.GetString(0), reader.GetInt64(1), reader.GetDateTime(2));
        Assert.False(await reader.ReadAsync());
        return row;
    }
}
