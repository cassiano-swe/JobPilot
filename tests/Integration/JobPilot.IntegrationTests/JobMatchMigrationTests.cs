using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class JobMatchMigrationTests
{
    private const string Owner = "00000000-0000-0000-0000-000000000001";
    private const string Other = "00000000-0000-0000-0000-000000000002";
    private const string Resume = "00000000-0000-0000-0000-000000000003";
    private const string Profile = "00000000-0000-0000-0000-000000000004";
    private const string Source = "00000000-0000-0000-0000-000000000005";
    private const string Posting = "00000000-0000-0000-0000-000000000006";
    private const string OtherProfile = "00000000-0000-0000-0000-000000000008";
    private const string OtherPosting = "00000000-0000-0000-0000-000000000009";
    private const string Match = "00000000-0000-0000-0000-000000000007";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Migrations014And015_FreshAndUpgrade_EnforceOwnershipHistoryAndConstraints(bool upgrade)
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        if (upgrade) await DatabaseMigrations.ApplyThroughAsync(source, "013_linkedin_alert_imports.sql");
        else await DatabaseMigrations.ApplyAllAsync(source);

        await Execute(source, $"""
            INSERT INTO users (id, name, email, password_hash) VALUES ('{Owner}', 'Owner', 'owner@example.test', 'hash'), ('{Other}', 'Other', 'other@example.test', 'hash');
            INSERT INTO resumes (id, user_id, name) VALUES ('{Resume}', '{Owner}', 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES ('{Profile}', '{Owner}', '{Resume}', ARRAY['Developer'], false, 50, 30, true);
            INSERT INTO resumes (id, user_id, name) VALUES ('00000000-0000-0000-0000-000000000010', '{Other}', 'Other');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES ('{OtherProfile}', '{Other}', '00000000-0000-0000-0000-000000000010', ARRAY['Developer'], false, 50, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES ('{Source}', '{Owner}', 'linkedin-alert', 'manual');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, salary, url, content_hash)
                VALUES ('{Posting}', '{Owner}', '{Source}', 'job', 'Title', '', 5000, 'https://example.test/job', repeat('a', 64));
            INSERT INTO job_sources (id, user_id, provider, board) VALUES ('00000000-0000-0000-0000-000000000011', '{Other}', 'greenhouse', 'other');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
                VALUES ('{OtherPosting}', '{Other}', '00000000-0000-0000-0000-000000000011', 'job', 'Title', '', 'https://example.test/other', repeat('c', 64));
            INSERT INTO linkedin_alert_imports (id, user_id, source_id, content_hash, job_count)
                VALUES (gen_random_uuid(), '{Owner}', '{Source}', repeat('b', 64), 1);
            """);
        if (upgrade)
        {
            foreach (var file in new[] { "014_job_filtering.sql", "015_job_hiring_eligibility_exclusivity.sql", "016_job_posting_owner_keyset_index.sql", "017_job_posting_source_keyset_index.sql", "018_invalidate_legacy_linkedin_title_matches.sql", "019_invalidate_unverified_linkedin_title_matches.sql" })
                await Execute(source, await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", file)));
        }

        await using (var legacy = source.CreateCommand($"SELECT salary, salary_currency, salary_period, hiring_eligibility, hiring_eligibility_exclusive FROM job_postings WHERE id = '{Posting}'"))
        await using (var reader = await legacy.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal(5000m, reader.GetDecimal(0));
            for (var i = 1; i < 5; i++) Assert.True(reader.IsDBNull(i));
        }
        await using (var retained = source.CreateCommand("SELECT count(*) FROM linkedin_alert_imports"))
            Assert.Equal(1L, await retained.ExecuteScalarAsync());
        await using (var index = source.CreateCommand("SELECT to_regclass('public.ix_job_postings_active_owner_id') IS NOT NULL"))
            Assert.Equal(true, await index.ExecuteScalarAsync());
        await using (var index = source.CreateCommand("SELECT to_regclass('public.ix_job_postings_active_owner_source_id') IS NOT NULL"))
            Assert.Equal(true, await index.ExecuteScalarAsync());
        await using (var index = source.CreateCommand("SELECT to_regclass('public.ix_job_sources_active_owner_id') IS NOT NULL"))
            Assert.Equal(true, await index.ExecuteScalarAsync());

        var insert = $"INSERT INTO job_matches (id, user_id, search_profile_id, job_posting_id, filtering_status, restrictions, evaluated_search_profile_version, evaluated_job_posting_version, evaluated_at) VALUES ('{Match}', '{Owner}', '{Profile}', '{Posting}', 'Eligible', '[]', 1, 1, now())";
        await Execute(source, insert);
        await AssertViolation(source, insert.Replace(Match, Guid.NewGuid().ToString()), PostgresErrorCodes.UniqueViolation);
        await AssertViolation(source, insert.Replace(Match, Guid.NewGuid().ToString()).Replace(Owner, Other), PostgresErrorCodes.ForeignKeyViolation);
        await AssertViolation(source, insert.Replace(Match, Guid.NewGuid().ToString()).Replace(Profile, OtherProfile), PostgresErrorCodes.ForeignKeyViolation);
        await AssertViolation(source, insert.Replace(Match, Guid.NewGuid().ToString()).Replace(Posting, OtherPosting), PostgresErrorCodes.ForeignKeyViolation);
        await AssertViolation(source, $"DELETE FROM search_profiles WHERE id = '{Profile}'", PostgresErrorCodes.ForeignKeyViolation);
        await AssertViolation(source, $"DELETE FROM job_postings WHERE id = '{Posting}'", PostgresErrorCodes.ForeignKeyViolation);
        await AssertViolation(source, $"DELETE FROM users WHERE id = '{Owner}'", PostgresErrorCodes.ForeignKeyViolation);
        await using (var initialVersion = source.CreateCommand($"SELECT version FROM job_matches WHERE id = '{Match}'"))
            Assert.Equal(1L, await initialVersion.ExecuteScalarAsync());
        await AssertViolation(source, $"UPDATE job_matches SET evaluated_search_profile_version = 0 WHERE id = '{Match}'", PostgresErrorCodes.CheckViolation);
        await AssertViolation(source, $"UPDATE job_matches SET version = 0 WHERE id = '{Match}'", PostgresErrorCodes.CheckViolation);
        await AssertViolation(source, $"UPDATE job_matches SET evaluated_job_posting_version = 0 WHERE id = '{Match}'", PostgresErrorCodes.CheckViolation);
        await AssertViolation(source, $"UPDATE job_matches SET is_dismissed = true WHERE id = '{Match}'", PostgresErrorCodes.CheckViolation);
        await AssertViolation(source, $"UPDATE job_matches SET dismissed_at = now() WHERE id = '{Match}'", PostgresErrorCodes.CheckViolation);
        await AssertViolation(source, $"UPDATE job_postings SET salary = NULL, salary_min = 6000, salary_max = 5000 WHERE id = '{Posting}'", PostgresErrorCodes.CheckViolation);
        await AssertViolation(source, $"UPDATE job_postings SET salary = NULL, salary_min = 6000 WHERE id = '{Posting}'", PostgresErrorCodes.CheckViolation);
        await AssertViolation(source, $"UPDATE job_postings SET hiring_eligibility_exclusive = true WHERE id = '{Posting}'", PostgresErrorCodes.CheckViolation);
        await Execute(source, $"UPDATE job_matches SET deleted_at = now() WHERE id = '{Match}'");
        await Execute(source, insert.Replace(Match, Guid.NewGuid().ToString()));
        await using var history = source.CreateCommand($"SELECT count(*) FROM job_matches WHERE job_posting_id = '{Posting}'");
        Assert.Equal(2L, await history.ExecuteScalarAsync());
    }

    private static async Task Execute(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task AssertViolation(NpgsqlDataSource source, string sql, string expected)
    {
        var exception = await Assert.ThrowsAsync<PostgresException>(() => Execute(source, sql));
        Assert.Equal(expected, exception.SqlState);
    }
}
