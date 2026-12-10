using JobPilot.Application.UseCases.CandidateProfiles;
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
        foreach (var path in migrations.Where(x => !Path.GetFileName(x).StartsWith("006_", StringComparison.Ordinal)))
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

        var repository = new CandidateProfileRepository(source);
        Assert.Equal("Existing", (await repository.GetAsync(TestJwt.UserId, default))?.FullName);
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

        Assert.True(await repository.DeleteAsync(TestJwt.UserId, default));
        await using var history = source.CreateCommand("SELECT deleted_at, updated_at FROM candidate_profiles WHERE id = @id");
        history.Parameters.AddWithValue("id", old!.Id);
        DateTime deletedAt;
        await using (var reader = await history.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            deletedAt = reader.GetDateTime(0);
            Assert.Equal(deletedAt, reader.GetDateTime(1));
        }
        Assert.False(await repository.DeleteAsync(TestJwt.UserId, default));
        Assert.Null(await repository.GetAsync(TestJwt.UserId, default));
        Assert.Null(await repository.UpdateAsync(TestJwt.UserId, input, default));
        await using (var timestamp = source.CreateCommand("SELECT deleted_at FROM candidate_profiles WHERE id = @id"))
        {
            timestamp.Parameters.AddWithValue("id", old.Id);
            Assert.Equal(deletedAt, await timestamp.ExecuteScalarAsync());
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => repository.CreateAsync(TestJwt.UserId, input, default)));
        var created = Assert.Single(results, x => x is not null);
        Assert.NotEqual(old.Id, created!.Id);
        await using var count = source.CreateCommand("SELECT count(*) FROM candidate_profiles");
        Assert.Equal(2L, await count.ExecuteScalarAsync());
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
        await repository.CreateAsync(TestJwt.UserId, input, default);

        await Task.WhenAll(repository.DeleteAsync(TestJwt.UserId, default), repository.UpdateAsync(TestJwt.UserId, input, default));

        Assert.Null(await repository.GetAsync(TestJwt.UserId, default));
        await using var command = source.CreateCommand("SELECT count(*) FROM candidate_profiles WHERE deleted_at IS NOT NULL");
        Assert.Equal(1L, await command.ExecuteScalarAsync());
    }
}
