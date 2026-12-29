using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class LinkedInTitleEvidenceMigrationTests
{
    [Fact]
    public async Task Upgrade_V1EvidenceIsInvalidated_WhileV2AndDeletedHistoryRemain()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyThroughAsync(source, "018_invalidate_legacy_linkedin_title_matches.sql");
        await using (var seed = source.CreateCommand("""
            INSERT INTO users (id, name, email, password_hash) VALUES ('00000000-0000-0000-0000-000000000001', 'Owner', 'owner@example.test', 'hash');
            INSERT INTO resumes (id, user_id, name) VALUES ('00000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-000000000001', 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
            VALUES ('00000000-0000-0000-0000-000000000003', '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000002', ARRAY['Developer'], false, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES ('00000000-0000-0000-0000-000000000004', '00000000-0000-0000-0000-000000000001', 'linkedin-alert', 'manual');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash, metadata)
            SELECT ('00000000-0000-0000-0000-' || lpad(n::text,12,'0'))::uuid, '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000004', n::text,
                'Developer', '', 'https://example.test', repeat('a',64), jsonb_build_object('linkedin.titleEvidence', CASE WHEN n = 11 THEN 'anchor-text-v2' ELSE 'anchor-text-v1' END)
            FROM generate_series(10,12) n;
            INSERT INTO job_matches (id, user_id, search_profile_id, job_posting_id, filtering_status, restrictions, evaluated_search_profile_version, evaluated_job_posting_version, evaluated_at, deleted_at)
            SELECT ('00000000-0000-0000-0000-' || lpad((n+10)::text,12,'0'))::uuid, '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000003',
                ('00000000-0000-0000-0000-' || lpad(n::text,12,'0'))::uuid, 'Eligible',
                '[{"Criterion":"TargetTitles","Outcome":"Passed","Code":"TITLE_MATCH"}]'::jsonb, 1, 1, now(), CASE WHEN n = 12 THEN now() ELSE NULL END
            FROM generate_series(10,12) n;
            """)) await seed.ExecuteNonQueryAsync();
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", "019_invalidate_unverified_linkedin_title_matches.sql"));
        await using (var migration = source.CreateCommand(sql)) await migration.ExecuteNonQueryAsync();
        await using (var repeated = source.CreateCommand(sql)) await repeated.ExecuteNonQueryAsync();
        await using var query = source.CreateCommand("SELECT filtering_status, restrictions->0->>'Code', version FROM job_matches ORDER BY id");
        await using var rows = await query.ExecuteReaderAsync();
        Assert.True(await rows.ReadAsync()); Assert.Equal("Reviewable", rows.GetString(0)); Assert.Equal("TITLE_UNCONFIRMED", rows.GetString(1)); Assert.Equal(2, rows.GetInt64(2));
        Assert.True(await rows.ReadAsync()); Assert.Equal("Eligible", rows.GetString(0)); Assert.Equal("TITLE_MATCH", rows.GetString(1)); Assert.Equal(1, rows.GetInt64(2));
        Assert.True(await rows.ReadAsync()); Assert.Equal("Eligible", rows.GetString(0)); Assert.Equal("TITLE_MATCH", rows.GetString(1)); Assert.Equal(1, rows.GetInt64(2));
        Assert.False(await rows.ReadAsync());
    }

    [Fact]
    public async Task Upgrade_LegacyPositiveTitleMatchesBecomeUnknown_WithoutChangingHistory()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyThroughAsync(source, "017_job_posting_source_keyset_index.sql");
        await using (var seed = source.CreateCommand("""
            INSERT INTO users (id, name, email, password_hash) VALUES ('00000000-0000-0000-0000-000000000001', 'Owner', 'owner@example.test', 'hash');
            INSERT INTO resumes (id, user_id, name) VALUES ('00000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-000000000001', 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
            VALUES ('00000000-0000-0000-0000-000000000003', '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000002', ARRAY['Developer'], false, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES ('00000000-0000-0000-0000-000000000004', '00000000-0000-0000-0000-000000000001', 'linkedin-alert', 'manual');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
            SELECT ('00000000-0000-0000-0000-' || lpad(n::text,12,'0'))::uuid, '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000004', n::text, 'Developer', '', 'https://example.test', repeat('a',64)
            FROM generate_series(10,12) n;
            INSERT INTO job_matches (id, user_id, search_profile_id, job_posting_id, filtering_status, restrictions, evaluated_search_profile_version, evaluated_job_posting_version, evaluated_at, deleted_at)
            SELECT ('00000000-0000-0000-0000-' || lpad((n+10)::text,12,'0'))::uuid, '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000003',
                ('00000000-0000-0000-0000-' || lpad(n::text,12,'0'))::uuid, CASE WHEN n = 11 THEN 'Excluded' ELSE 'Eligible' END,
                '[{"Criterion":"TargetTitles","Outcome":"Passed","Code":"TITLE_MATCH"}]'::jsonb, 1, 1, now(), CASE WHEN n = 12 THEN now() ELSE NULL END
            FROM generate_series(10,12) n;
            """)) await seed.ExecuteNonQueryAsync();
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", "018_invalidate_legacy_linkedin_title_matches.sql"));
        await using (var migration = source.CreateCommand(sql)) await migration.ExecuteNonQueryAsync();
        await using (var repeated = source.CreateCommand(sql)) await repeated.ExecuteNonQueryAsync();
        await using var query = source.CreateCommand("SELECT filtering_status, restrictions->0->>'Code', version FROM job_matches ORDER BY id");
        await using var rows = await query.ExecuteReaderAsync();
        Assert.True(await rows.ReadAsync()); Assert.Equal("Reviewable", rows.GetString(0)); Assert.Equal("TITLE_UNCONFIRMED", rows.GetString(1)); Assert.Equal(2, rows.GetInt64(2));
        Assert.True(await rows.ReadAsync()); Assert.Equal("Excluded", rows.GetString(0)); Assert.Equal("TITLE_UNCONFIRMED", rows.GetString(1)); Assert.Equal(2, rows.GetInt64(2));
        Assert.True(await rows.ReadAsync()); Assert.Equal("Eligible", rows.GetString(0)); Assert.Equal("TITLE_MATCH", rows.GetString(1)); Assert.Equal(1, rows.GetInt64(2));
        Assert.False(await rows.ReadAsync());
    }
}
