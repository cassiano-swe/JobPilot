using JobPilot.Domain.Entities;
using JobPilot.Infrastructure.Persistence.Repositories;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class LinkedInAlertMigrationTests
{
    [Fact]
    public async Task Migration013_UpgradesMetadataAndRestrictsOwnershipDeletionAndInvalidJson()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyThroughAsync(source, "012_job_discovery_order.sql");
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var users = new UserRepository(source);
        await users.CreateAsync(User.Reconstitute(owner, "Owner", "linkedin-migration@example.test", "hash", true), default);
        await users.CreateAsync(User.Reconstitute(other, "Other", "linkedin-migration-other@example.test", "hash", true), default);
        var sourceId = Guid.NewGuid();
        await using (var seed = source.CreateCommand("INSERT INTO job_sources (id, user_id, provider, board) VALUES (@source, @owner, 'linkedin-alert', 'manual'); INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash) VALUES (gen_random_uuid(), @owner, @source, '1', 'Title', '', 'https://linkedin.com/jobs/view/1', repeat('a', 64))"))
        {
            seed.Parameters.AddWithValue("source", sourceId);
            seed.Parameters.AddWithValue("owner", owner);
            await seed.ExecuteNonQueryAsync();
        }
        await using (var migration = source.CreateCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", "013_linkedin_alert_imports.sql"))))
            await migration.ExecuteNonQueryAsync();
        await using (var metadata = source.CreateCommand("SELECT metadata::text FROM job_postings"))
            Assert.Equal("{}", await metadata.ExecuteScalarAsync());

        await using var wrongOwner = source.CreateCommand("INSERT INTO linkedin_alert_imports (id, user_id, source_id, content_hash, job_count) VALUES (gen_random_uuid(), @other, @source, repeat('b', 64), 1)");
        wrongOwner.Parameters.AddWithValue("other", other);
        wrongOwner.Parameters.AddWithValue("source", sourceId);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, (await Assert.ThrowsAsync<PostgresException>(() => wrongOwner.ExecuteNonQueryAsync())).SqlState);

        await using (var import = source.CreateCommand("INSERT INTO linkedin_alert_imports (id, user_id, source_id, content_hash, metadata, job_count) VALUES (gen_random_uuid(), @owner, @source, repeat('c', 64), '{\"unknown\":\"retained\"}', 1)"))
        {
            import.Parameters.AddWithValue("owner", owner);
            import.Parameters.AddWithValue("source", sourceId);
            await import.ExecuteNonQueryAsync();
        }
        await using (var retainedMetadata = source.CreateCommand("SELECT metadata ->> 'unknown' FROM linkedin_alert_imports WHERE user_id = @owner"))
        {
            retainedMetadata.Parameters.AddWithValue("owner", owner);
            Assert.Equal("retained", await retainedMetadata.ExecuteScalarAsync());
        }
        await using var invalidMetadata = source.CreateCommand("UPDATE job_postings SET metadata = '[]'::jsonb");
        Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => invalidMetadata.ExecuteNonQueryAsync())).SqlState);
        await using var deleteSource = source.CreateCommand("DELETE FROM job_sources WHERE id = @source");
        deleteSource.Parameters.AddWithValue("source", sourceId);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, (await Assert.ThrowsAsync<PostgresException>(() => deleteSource.ExecuteNonQueryAsync())).SqlState);
        await using var deleteOwner = source.CreateCommand("DELETE FROM users WHERE id = @owner");
        deleteOwner.Parameters.AddWithValue("owner", owner);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, (await Assert.ThrowsAsync<PostgresException>(() => deleteOwner.ExecuteNonQueryAsync())).SqlState);
    }
}
