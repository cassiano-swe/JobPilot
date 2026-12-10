using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class CandidateProfileVersionMigrationTests
{
    [Fact]
    public async Task Upgrade_InitializesExistingActiveAndDeletedRows()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        var migrations = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "migrations"), "*.sql")
            .OrderBy(x => x, StringComparer.Ordinal).ToArray();
        foreach (var path in migrations.Where(x => string.CompareOrdinal(Path.GetFileName(x), "007_") < 0))
        {
            await using var migration = source.CreateCommand(await File.ReadAllTextAsync(path));
            await migration.ExecuteNonQueryAsync();
        }
        await TestJwt.SeedAuthorAsync(source);
        await using (var insert = source.CreateCommand("INSERT INTO candidate_profiles (id, user_id, full_name, created_at, updated_at, deleted_at) VALUES (gen_random_uuid(), @owner, 'History', now(), now(), now()), (gen_random_uuid(), @owner, 'Active', now(), now(), NULL)"))
        {
            insert.Parameters.AddWithValue("owner", TestJwt.UserId);
            await insert.ExecuteNonQueryAsync();
        }

        await using (var migration = source.CreateCommand(await File.ReadAllTextAsync(migrations.Single(x => Path.GetFileName(x).StartsWith("007_", StringComparison.Ordinal)))))
            await migration.ExecuteNonQueryAsync();

        await using var check = source.CreateCommand("SELECT count(*) FROM candidate_profiles WHERE version = 1");
        Assert.Equal(2L, await check.ExecuteScalarAsync());
    }
}
