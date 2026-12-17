using JobPilot.Domain.Entities;
using JobPilot.Infrastructure.Persistence.Repositories;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class JobMigrationTests
{
    [Fact]
    public async Task Migration012_UpgradesExistingSourcesWithZeroMarker()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyThroughAsync(source, "011_create_job_sources.sql");
        var owner = Guid.NewGuid();
        await new UserRepository(source).CreateAsync(User.Reconstitute(owner, "Owner", "job-order@example.test", "hash", true), default);
        await using (var insert = source.CreateCommand("INSERT INTO job_sources (id, user_id, provider, board) VALUES (gen_random_uuid(), @owner, 'greenhouse', 'example')"))
        {
            insert.Parameters.AddWithValue("owner", owner);
            await insert.ExecuteNonQueryAsync();
        }
        await using (var migration = source.CreateCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", "012_job_discovery_order.sql"))))
            await migration.ExecuteNonQueryAsync();
        await using var query = source.CreateCommand("SELECT last_import_attempt, nextval('job_discovery_attempt_sequence') FROM job_sources WHERE user_id = @owner");
        query.Parameters.AddWithValue("owner", owner);
        await using var reader = await query.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(0L, reader.GetInt64(0));
        Assert.Equal(1L, reader.GetInt64(1));
    }

    [Fact]
    public async Task Migration011_UpgradesAndRestrictsCrossOwnerAndPhysicalDeletion()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyThroughAsync(source, "010_create_search_profiles.sql");
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var users = new UserRepository(source);
        await users.CreateAsync(User.Reconstitute(owner, "Owner", "jobs-owner@example.test", "hash", true), default);
        await users.CreateAsync(User.Reconstitute(other, "Other", "jobs-other@example.test", "hash", true), default);
        await using (var migration = source.CreateCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", "011_create_job_sources.sql"))))
            await migration.ExecuteNonQueryAsync();
        var sourceId = Guid.NewGuid();
        await using (var insert = source.CreateCommand("INSERT INTO job_sources (id, user_id, provider, board) VALUES (@id, @owner, 'greenhouse', 'example')"))
        {
            insert.Parameters.AddWithValue("id", sourceId);
            insert.Parameters.AddWithValue("owner", owner);
            await insert.ExecuteNonQueryAsync();
        }
        await using (var wrongOwner = source.CreateCommand("INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash) VALUES (gen_random_uuid(), @other, @source, '1', 'Title', '', 'https://example.test', 'hash')"))
        {
            wrongOwner.Parameters.AddWithValue("other", other);
            wrongOwner.Parameters.AddWithValue("source", sourceId);
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, (await Assert.ThrowsAsync<PostgresException>(() => wrongOwner.ExecuteNonQueryAsync())).SqlState);
        }
        await using var delete = source.CreateCommand("DELETE FROM users WHERE id = @owner");
        delete.Parameters.AddWithValue("owner", owner);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, (await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync())).SqlState);
    }
}
