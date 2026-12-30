using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class JobMatchApiTests
{
    [Fact]
    public async Task RefreshListDismiss_EnforcesOwnershipIdempotencyAndStaleness()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync(new NoExternalJobProvider());
        var profile = Guid.NewGuid();
        var resume = Guid.NewGuid();
        var source = Guid.NewGuid();
        var posting = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, required_skills, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], ARRAY['C#'], false, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES (@source, @owner, 'greenhouse', 'test');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, published_at, url, content_hash)
                VALUES (@posting, @owner, @source, '1', 'Developer', '<p>C#</p>', now(), 'https://example.test/job', repeat('a',64));
            """))
        {
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("owner", TestJwt.UserId);
            seed.Parameters.AddWithValue("profile", profile); seed.Parameters.AddWithValue("source", source); seed.Parameters.AddWithValue("posting", posting);
            await seed.ExecuteNonQueryAsync();
        }
        var path = $"/api/search-profiles/{profile}/matches";
        Assert.Equal(HttpStatusCode.Unauthorized, (await scenario.Anonymous.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await scenario.Anonymous.PostAsync(path + "/refresh", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Other.GetAsync(path)).StatusCode);
        Assert.Empty((await scenario.Owner.GetFromJsonAsync<JsonElement>(path)).EnumerateArray());
        var response = await scenario.Owner.PostAsync(path + "/refresh", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var summary = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, summary.GetProperty("created").GetInt32());
        var match = Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>(path)).EnumerateArray());
        Assert.Equal("Eligible", match.GetProperty("status").GetString());
        Assert.Equal("1", match.GetProperty("version").GetString());
        Assert.False(match.GetProperty("isStale").GetBoolean());
        var matchId = match.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Unauthorized, (await scenario.Anonymous.PostAsJsonAsync($"/api/matches/{matchId}/dismiss", new { version = "1" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Other.PostAsJsonAsync($"/api/matches/{matchId}/dismiss", new { version = "1" })).StatusCode);
        var dismissed = await scenario.Owner.PostAsJsonAsync($"/api/matches/{matchId}/dismiss", new { version = "1" });
        Assert.Equal(HttpStatusCode.OK, dismissed.StatusCode);
        var dismissedBody = await dismissed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("2", dismissedBody.GetProperty("version").GetString());
        var repeatDismissal = await scenario.Owner.PostAsJsonAsync($"/api/matches/{matchId}/dismiss", new { version = "2" });
        Assert.Equal(HttpStatusCode.OK, repeatDismissal.StatusCode);
        Assert.Equal("2", (await repeatDismissal.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await scenario.Owner.PostAsJsonAsync($"/api/matches/{matchId}/dismiss", new { version = "1" })).StatusCode);
        Assert.Empty((await scenario.Owner.GetFromJsonAsync<JsonElement>(path)).EnumerateArray());
        var rerun = await scenario.Owner.PostAsync(path + "/refresh", null);
        Assert.Equal(1, (await rerun.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("unchanged").GetInt32());
        var retained = Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>(path + "?includeDismissed=true")).EnumerateArray());
        Assert.True(retained.GetProperty("isDismissed").GetBoolean());
        Assert.Equal("2", retained.GetProperty("version").GetString());
        Assert.Equal(dismissedBody.GetProperty("evaluatedAt").GetString(), retained.GetProperty("evaluatedAt").GetString());
        Assert.Equal(dismissedBody.GetProperty("updatedAt").GetString(), retained.GetProperty("updatedAt").GetString());
        await using (var change = scenario.Source.CreateCommand("UPDATE job_postings SET version = version + 1 WHERE id = @id"))
        { change.Parameters.AddWithValue("id", posting); await change.ExecuteNonQueryAsync(); }
        var stale = Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>(path + "?includeDismissed=true")).EnumerateArray());
        Assert.True(stale.GetProperty("isStale").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await scenario.Owner.GetAsync(path + "?limit=101")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await scenario.Owner.PostAsJsonAsync($"/api/matches/{matchId}/dismiss", new { version = 2 })).StatusCode);
        Assert.False(match.GetProperty("posting").TryGetProperty("description", out _));
        await using (var largeVersion = scenario.Source.CreateCommand("UPDATE job_matches SET version = 9007199254740993 WHERE id = @id"))
        { largeVersion.Parameters.AddWithValue("id", matchId); await largeVersion.ExecuteNonQueryAsync(); }
        var largeVersionResponse = await scenario.Owner.PostAsJsonAsync($"/api/matches/{matchId}/dismiss", new { version = "9007199254740993" });
        Assert.Equal(HttpStatusCode.OK, largeVersionResponse.StatusCode);
        Assert.Equal("9007199254740993", (await largeVersionResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetString());
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PutAsJsonAsync($"/api/search-profiles/{profile}/active", new { version = "1", isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Owner.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PutAsJsonAsync($"/api/search-profiles/{profile}/active", new { version = "2", isActive = true })).StatusCode);
        var reactivated = Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>(path + "?includeDismissed=true")).EnumerateArray());
        Assert.True(reactivated.GetProperty("isDismissed").GetBoolean());
        Assert.True(reactivated.GetProperty("isStale").GetBoolean());
        await using (var delete = scenario.Source.CreateCommand("UPDATE job_matches SET deleted_at = now(), version = version + 1 WHERE id = @id"))
        { delete.Parameters.AddWithValue("id", matchId); await delete.ExecuteNonQueryAsync(); }
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync(path + "/refresh", null)).StatusCode);
        Assert.Empty((await scenario.Owner.GetFromJsonAsync<JsonElement>(path + "?includeDismissed=true")).EnumerateArray());
        await using (var count = scenario.Source.CreateCommand("SELECT count(*) FROM job_matches WHERE search_profile_id = @id"))
        { count.Parameters.AddWithValue("id", profile); Assert.Equal(1L, await count.ExecuteScalarAsync()); }
    }
    [Fact]
    public async Task Refresh_OverCapacity_RollsBackAllRows()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var profile = Guid.NewGuid(); var resume = Guid.NewGuid(); var source = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], false, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES (@source, @owner, 'greenhouse', 'large');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
                SELECT gen_random_uuid(), @owner, @source, n::text, 'Developer', '', 'https://example.test/job', repeat('a',64)
                FROM generate_series(1, 2001) n;
            CREATE FUNCTION unexpected_match_write() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'capacity preflight must precede writes'; END $$;
            CREATE TRIGGER reject_match_write BEFORE INSERT ON job_matches FOR EACH ROW EXECUTE FUNCTION unexpected_match_write();
            """))
        {
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("owner", TestJwt.UserId);
            seed.Parameters.AddWithValue("profile", profile); seed.Parameters.AddWithValue("source", source);
            await seed.ExecuteNonQueryAsync();
        }
        var response = await scenario.Owner.PostAsync($"/api/search-profiles/{profile}/matches/refresh", null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("JOB_MATCH_CAPACITY", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetString());
        await using var count = scenario.Source.CreateCommand("SELECT count(*) FROM job_matches WHERE search_profile_id = @profile");
        count.Parameters.AddWithValue("profile", profile);
        Assert.Equal(0L, await count.ExecuteScalarAsync());
    }
    [Fact]
    public async Task Refresh_PostingsFromDeletedSource_DoNotConsumeCapacity()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var profile = Guid.NewGuid(); var resume = Guid.NewGuid(); var deleted = Guid.NewGuid(); var active = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], false, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board, deleted_at) VALUES
                (@deleted, @owner, 'greenhouse', 'old', now()), (@active, @owner, 'greenhouse', 'current', NULL);
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
                SELECT gen_random_uuid(), @owner, @deleted, n::text, 'Developer', '', 'https://example.test/job', repeat('a',64)
                FROM generate_series(1, 2001) n;
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
                VALUES (gen_random_uuid(), @owner, @active, 'active', 'Developer', '', 'https://example.test/active', repeat('b',64));
            """))
        {
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("owner", TestJwt.UserId);
            seed.Parameters.AddWithValue("profile", profile); seed.Parameters.AddWithValue("deleted", deleted); seed.Parameters.AddWithValue("active", active);
            await seed.ExecuteNonQueryAsync();
        }
        var response = await scenario.Owner.PostAsync($"/api/search-profiles/{profile}/matches/refresh", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var summary = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, summary.GetProperty("evaluated").GetInt32());
        Assert.Equal(1, summary.GetProperty("created").GetInt32());
    }
    [Fact]
    public async Task List_UsesDefaultFiltersOrderingAndReadOnlyStaleness()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var profile = Guid.NewGuid(); var resume = Guid.NewGuid(); var source = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], true, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES (@source, @owner, 'greenhouse', 'filter');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, remote, published_at, url, content_hash, created_at)
            VALUES (gen_random_uuid(), @owner, @source, 'old', 'Developer', '', true, now(), 'https://example.test/old', repeat('a',64), now() - interval '2 day'),
                   (gen_random_uuid(), @owner, @source, 'new', 'Developer', '', NULL, now(), 'https://example.test/new', repeat('b',64), now() - interval '1 day'),
                   (gen_random_uuid(), @owner, @source, 'onsite', 'Developer', '', false, now(), 'https://example.test/onsite', repeat('c',64), now());
            """))
        {
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("owner", TestJwt.UserId);
            seed.Parameters.AddWithValue("profile", profile); seed.Parameters.AddWithValue("source", source);
            await seed.ExecuteNonQueryAsync();
        }
        var path = $"/api/search-profiles/{profile}/matches";
        var refreshed = await scenario.Owner.PostAsync(path + "/refresh", null);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var summary = await refreshed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, summary.GetProperty("evaluated").GetInt32());
        Assert.Equal(1, summary.GetProperty("excluded").GetInt32());
        var page = await scenario.Owner.GetFromJsonAsync<JsonElement>(path + "?limit=1");
        Assert.Equal("https://example.test/new", page[0].GetProperty("posting").GetProperty("url").GetString());
        var next = await scenario.Owner.GetFromJsonAsync<JsonElement>(path + "?limit=1&offset=1");
        Assert.Equal("https://example.test/old", next[0].GetProperty("posting").GetProperty("url").GetString());
        var excluded = Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>(path + "?status=Excluded")).EnumerateArray());
        Assert.Equal("https://example.test/onsite", excluded.GetProperty("posting").GetProperty("url").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await scenario.Owner.GetAsync(path + "?status=wrong")).StatusCode);
        await using (var change = scenario.Source.CreateCommand("UPDATE job_postings SET published_at = now() - interval '31 days' WHERE external_id = 'old' AND user_id = @owner"))
        { change.Parameters.AddWithValue("owner", TestJwt.UserId); await change.ExecuteNonQueryAsync(); }
        var stale = await scenario.Owner.GetFromJsonAsync<JsonElement>(path + "?limit=1&offset=1");
        Assert.True(stale[0].GetProperty("isStale").GetBoolean());
        Assert.Equal("1", stale[0].GetProperty("version").GetString());
        Assert.Equal("Eligible", stale[0].GetProperty("status").GetString());
        var updatedRefresh = await scenario.Owner.PostAsync(path + "/refresh", null);
        Assert.Equal(HttpStatusCode.OK, updatedRefresh.StatusCode);
        Assert.Equal(1, (await updatedRefresh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("updated").GetInt32());
        var expired = (await scenario.Owner.GetFromJsonAsync<JsonElement>(path + "?status=Excluded")).EnumerateArray()
            .Single(item => item.GetProperty("posting").GetProperty("url").GetString() == "https://example.test/old");
        Assert.Equal("2", expired.GetProperty("version").GetString());
        Assert.Contains(expired.GetProperty("restrictions").EnumerateArray(), restriction => restriction.GetProperty("code").GetString() == "AGE_EXCEEDED");
    }
    [Fact]
    public async Task Refresh_SameJobAcrossSources_RemainsSeparateMatches()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var profile = Guid.NewGuid(); var resume = Guid.NewGuid(); var a = Guid.NewGuid(); var b = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], false, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES (@a, @owner, 'greenhouse', 'same'), (@b, @owner, 'linkedin-alert', 'manual');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
                VALUES (gen_random_uuid(), @owner, @a, '1', 'Developer', '', 'https://example.test/shared', repeat('a',64)),
                       (gen_random_uuid(), @owner, @b, '1', 'Developer', '', 'https://example.test/shared', repeat('b',64));
            """))
        {
            seed.Parameters.AddWithValue("owner", TestJwt.UserId); seed.Parameters.AddWithValue("profile", profile);
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("a", a); seed.Parameters.AddWithValue("b", b);
            await seed.ExecuteNonQueryAsync();
        }
        var path = $"/api/search-profiles/{profile}/matches";
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync(path + "/refresh", null)).StatusCode);
        var matches = await scenario.Owner.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(2, matches.GetArrayLength());
        Assert.NotEqual(matches[0].GetProperty("jobPostingId").GetGuid(), matches[1].GetProperty("jobPostingId").GetGuid());
    }

    [Fact]
    public async Task Refresh_MultipleSourcesAcrossBatches_EvaluatesEachPostingExactlyOnce()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var profile = Guid.NewGuid(); var resume = Guid.NewGuid(); var first = Guid.NewGuid(); var second = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], false, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES (@first, @owner, 'greenhouse', 'batch-a'), (@second, @owner, 'greenhouse', 'batch-b');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
                SELECT gen_random_uuid(), @owner, CASE WHEN n <= 75 THEN @first ELSE @second END, n::text,
                       'Developer', '', 'https://example.test/' || n, repeat('a',64) FROM generate_series(1, 150) n;
            """))
        {
            seed.Parameters.AddWithValue("owner", TestJwt.UserId); seed.Parameters.AddWithValue("profile", profile);
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("first", first); seed.Parameters.AddWithValue("second", second);
            await seed.ExecuteNonQueryAsync();
        }
        var path = $"/api/search-profiles/{profile}/matches/refresh";
        var firstRun = await scenario.Owner.PostAsync(path, null);
        Assert.Equal(HttpStatusCode.OK, firstRun.StatusCode);
        var summary = await firstRun.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(150, summary.GetProperty("evaluated").GetInt32());
        Assert.Equal(150, summary.GetProperty("created").GetInt32());
        var repeated = await scenario.Owner.PostAsync(path, null);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(150, (await repeated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("unchanged").GetInt32());
        await using var count = scenario.Source.CreateCommand("SELECT count(*), count(DISTINCT job_posting_id) FROM job_matches WHERE search_profile_id = @profile");
        count.Parameters.AddWithValue("profile", profile);
        await using var rows = await count.ExecuteReaderAsync();
        Assert.True(await rows.ReadAsync()); Assert.Equal(150, rows.GetInt64(0)); Assert.Equal(150, rows.GetInt64(1));
    }

    [Fact]
    public async Task Refresh_AtCapacity_ProcessesEveryPosting()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var profile = Guid.NewGuid(); var resume = Guid.NewGuid(); var source = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], false, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES (@source, @owner, 'greenhouse', 'capacity');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
                SELECT gen_random_uuid(), @owner, @source, n::text, 'Developer', '', 'https://example.test/job', repeat('a',64)
                FROM generate_series(1, 2000) n;
            """))
        {
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("owner", TestJwt.UserId);
            seed.Parameters.AddWithValue("profile", profile); seed.Parameters.AddWithValue("source", source);
            await seed.ExecuteNonQueryAsync();
        }
        var response = await scenario.Owner.PostAsync($"/api/search-profiles/{profile}/matches/refresh", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var summary = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2000, summary.GetProperty("evaluated").GetInt32());
        Assert.Equal(2000, summary.GetProperty("created").GetInt32());
        await using var count = scenario.Source.CreateCommand("SELECT count(*) FROM job_matches WHERE search_profile_id = @profile");
        count.Parameters.AddWithValue("profile", profile);
        Assert.Equal(2000L, await count.ExecuteScalarAsync());
    }

}
