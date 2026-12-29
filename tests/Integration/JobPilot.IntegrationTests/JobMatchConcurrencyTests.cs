using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class JobMatchConcurrencyTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RefreshAndDismiss_BothLockOrders_RespectVersionAndPreserveDismissal(bool refreshFirst)
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var profile = Guid.NewGuid(); var resume = Guid.NewGuid(); var source = Guid.NewGuid(); var posting = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], false, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES (@source, @owner, 'greenhouse', 'concurrency');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
                VALUES (@posting, @owner, @source, '1', 'Developer', '', 'https://example.test/job', repeat('a',64));
            """))
        {
            seed.Parameters.AddWithValue("owner", TestJwt.UserId); seed.Parameters.AddWithValue("profile", profile);
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("source", source); seed.Parameters.AddWithValue("posting", posting);
            await seed.ExecuteNonQueryAsync();
        }
        var path = $"/api/search-profiles/{profile}/matches";
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync(path + "/refresh", null)).StatusCode);
        var initial = Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>(path)).EnumerateArray());
        var match = initial.GetProperty("id").GetGuid();
        await using (var change = scenario.Source.CreateCommand("UPDATE job_postings SET version = version + 1 WHERE id = @id"))
        { change.Parameters.AddWithValue("id", posting); await change.ExecuteNonQueryAsync(); }
        var gateCondition = refreshFirst ? "NOT NEW.is_dismissed" : "NEW.is_dismissed";
        await using (var trigger = scenario.Source.CreateCommand($"""
            CREATE FUNCTION gate_match_update() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN IF {gateCondition} THEN PERFORM pg_advisory_xact_lock(772232); END IF; RETURN NEW; END $$;
            CREATE TRIGGER gate_match BEFORE UPDATE ON job_matches FOR EACH ROW EXECUTE FUNCTION gate_match_update();
            """)) await trigger.ExecuteNonQueryAsync();
        await using var gate = await scenario.Source.OpenConnectionAsync();
        await using (var acquire = new NpgsqlCommand("SELECT pg_advisory_lock(772232)", gate)) await acquire.ExecuteNonQueryAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        Task<HttpResponseMessage> first = refreshFirst
            ? scenario.Owner.PostAsync(path + "/refresh", null, deadline.Token)
            : scenario.Owner.PostAsJsonAsync($"/api/matches/{match}/dismiss", new { version = "1" }, deadline.Token);
        var firstPid = await WaitForBlockedPid(scenario.Source, gate.ProcessID, deadline.Token);
        Task<HttpResponseMessage> second = refreshFirst
            ? scenario.Owner.PostAsJsonAsync($"/api/matches/{match}/dismiss", new { version = "1" }, deadline.Token)
            : scenario.Owner.PostAsync(path + "/refresh", null, deadline.Token);
        await WaitForBlockedPid(scenario.Source, firstPid, deadline.Token);
        await using (var release = new NpgsqlCommand("SELECT pg_advisory_unlock(772232)", gate)) await release.ExecuteNonQueryAsync();
        var firstResponse = await first; var secondResponse = await second;
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.Equal(refreshFirst ? HttpStatusCode.Conflict : HttpStatusCode.OK, secondResponse.StatusCode);
        var retained = Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>(path + "?includeDismissed=true")).EnumerateArray());
        Assert.Equal(!refreshFirst, retained.GetProperty("isDismissed").GetBoolean());
        Assert.Equal(refreshFirst ? "2" : "3", retained.GetProperty("version").GetString());
    }

    [Fact]
    public async Task Refresh_SameProfile_ConcurrentRequestsAreIdempotent()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var profile = Guid.NewGuid(); var resume = Guid.NewGuid(); var source = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], false, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES (@source, @owner, 'greenhouse', 'same-refresh');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
                VALUES (gen_random_uuid(), @owner, @source, '1', 'Developer', '', 'https://example.test/job', repeat('a',64));
            CREATE FUNCTION gate_refresh() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN PERFORM pg_advisory_xact_lock(772236); RETURN NEW; END $$;
            CREATE TRIGGER gate_refresh BEFORE INSERT ON job_matches FOR EACH ROW EXECUTE FUNCTION gate_refresh();
            """))
        {
            seed.Parameters.AddWithValue("owner", TestJwt.UserId); seed.Parameters.AddWithValue("profile", profile);
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("source", source);
            await seed.ExecuteNonQueryAsync();
        }
        await using var gate = await scenario.Source.OpenConnectionAsync();
        await using (var acquire = new NpgsqlCommand("SELECT pg_advisory_lock(772236)", gate)) await acquire.ExecuteNonQueryAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var path = $"/api/search-profiles/{profile}/matches/refresh";
        var first = scenario.Owner.PostAsync(path, null, deadline.Token);
        var firstPid = await WaitForBlockedPid(scenario.Source, gate.ProcessID, deadline.Token);
        var second = scenario.Owner.PostAsync(path, null, deadline.Token);
        await WaitForBlockedPid(scenario.Source, firstPid, deadline.Token);
        await using (var release = new NpgsqlCommand("SELECT pg_advisory_unlock(772236)", gate)) await release.ExecuteNonQueryAsync();
        var firstResponse = await first; var secondResponse = await second;
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        Assert.Equal(1, (await firstResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("created").GetInt32());
        Assert.Equal(1, (await secondResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("unchanged").GetInt32());
        await using var count = scenario.Source.CreateCommand("SELECT count(*) FROM job_matches WHERE search_profile_id = @profile");
        count.Parameters.AddWithValue("profile", profile);
        Assert.Equal(1L, await count.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Refresh_DifferentOwners_ProceedIndependently()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        Guid other;
        await using (var getOther = scenario.Source.CreateCommand("SELECT id FROM users WHERE email = 'other-resume@example.test'"))
            other = (Guid)(await getOther.ExecuteScalarAsync())!;
        var profileA = Guid.NewGuid(); var profileB = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            WITH input(owner, profile) AS (VALUES (@owner, @profile_a), (@other, @profile_b)),
            resumes_created AS (
                INSERT INTO resumes (id, user_id, name) SELECT gen_random_uuid(), owner, 'Resume' FROM input RETURNING id, user_id
            ), sources_created AS (
                INSERT INTO job_sources (id, user_id, provider, board) SELECT gen_random_uuid(), owner, 'greenhouse', 'independent' FROM input RETURNING id, user_id
            ), profiles_created AS (
                INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                SELECT input.profile, input.owner, resumes_created.id, ARRAY['Developer'], false, 0, 30, true
                FROM input JOIN resumes_created ON resumes_created.user_id = input.owner RETURNING id
            )
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
            SELECT gen_random_uuid(), user_id, id, '1', 'Developer', '', 'https://example.test/job', repeat('a',64) FROM sources_created;
            """))
        {
            seed.Parameters.AddWithValue("owner", TestJwt.UserId); seed.Parameters.AddWithValue("other", other);
            seed.Parameters.AddWithValue("profile_a", profileA); seed.Parameters.AddWithValue("profile_b", profileB);
            await seed.ExecuteNonQueryAsync();
        }
        await using (var trigger = scenario.Source.CreateCommand($"""
            CREATE FUNCTION gate_one_owner() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN IF NEW.user_id = '{TestJwt.UserId}'::uuid THEN PERFORM pg_advisory_xact_lock(772235); END IF; RETURN NEW; END $$;
            CREATE TRIGGER gate_owner BEFORE INSERT ON job_matches FOR EACH ROW EXECUTE FUNCTION gate_one_owner();
            """)) await trigger.ExecuteNonQueryAsync();
        await using var gate = await scenario.Source.OpenConnectionAsync();
        await using (var acquire = new NpgsqlCommand("SELECT pg_advisory_lock(772235)", gate)) await acquire.ExecuteNonQueryAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var blocked = scenario.Owner.PostAsync($"/api/search-profiles/{profileA}/matches/refresh", null, deadline.Token);
        await WaitForBlockedPid(scenario.Source, gate.ProcessID, deadline.Token);
        var independent = await scenario.Other.PostAsync($"/api/search-profiles/{profileB}/matches/refresh", null, deadline.Token);
        Assert.Equal(HttpStatusCode.OK, independent.StatusCode);
        Assert.False(blocked.IsCompleted);
        await using (var release = new NpgsqlCommand("SELECT pg_advisory_unlock(772235)", gate)) await release.ExecuteNonQueryAsync();
        Assert.Equal(HttpStatusCode.OK, (await blocked).StatusCode);
    }

    private static async Task<int> WaitForBlockedPid(NpgsqlDataSource source, int blocker, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var command = source.CreateCommand("SELECT pid FROM pg_stat_activity WHERE @blocker = ANY(pg_blocking_pids(pid)) LIMIT 1");
            command.Parameters.AddWithValue("blocker", blocker);
            if (await command.ExecuteScalarAsync(cancellationToken) is int pid) return pid;
            await Task.Delay(20, cancellationToken);
        }
    }
}
