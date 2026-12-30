using System.Net;
using Npgsql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class JobMatchTransactionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Refresh_BlockedDuringInsert_CancellationOrTimeoutRollsBack(bool cancelRequest)
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var profile = Guid.NewGuid(); var resume = Guid.NewGuid(); var source = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], false, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES (@source, @owner, 'greenhouse', 'gate');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
                VALUES (gen_random_uuid(), @owner, @source, '1', 'Developer', '', 'https://example.test/job1', repeat('a',64)),
                       (gen_random_uuid(), @owner, @source, '2', 'Developer', '', 'https://example.test/job2', repeat('b',64));
            CREATE FUNCTION block_match_insert() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN IF (SELECT count(*) FROM job_matches) > 0 THEN PERFORM pg_advisory_xact_lock(772231); END IF; RETURN NEW; END $$;
            CREATE TRIGGER block_match BEFORE INSERT ON job_matches FOR EACH ROW EXECUTE FUNCTION block_match_insert();
            """))
        {
            seed.Parameters.AddWithValue("owner", TestJwt.UserId); seed.Parameters.AddWithValue("profile", profile);
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("source", source);
            await seed.ExecuteNonQueryAsync();
        }
        await using var gate = await scenario.Source.OpenConnectionAsync();
        await using (var acquire = new NpgsqlCommand("SELECT pg_advisory_lock(772231), pg_backend_pid()", gate))
        await using (var reader = await acquire.ExecuteReaderAsync()) { await reader.ReadAsync(); }
        var gatePid = gate.ProcessID;
        using var cancellation = new CancellationTokenSource();
        var request = scenario.Owner.PostAsync($"/api/search-profiles/{profile}/matches/refresh", null, cancellation.Token);
        using var waitLimit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            waitLimit.Token.ThrowIfCancellationRequested();
            await using var waiting = scenario.Source.CreateCommand("SELECT count(*) FROM pg_stat_activity WHERE @gate = ANY(pg_blocking_pids(pid))");
            waiting.Parameters.AddWithValue("gate", gatePid);
            if ((long)(await waiting.ExecuteScalarAsync(waitLimit.Token))! > 0) break;
            await Task.Delay(20, waitLimit.Token);
        }
        if (cancelRequest)
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        }
        else
        {
            var response = await request.WaitAsync(TimeSpan.FromSeconds(45));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
        await using (var release = new NpgsqlCommand("SELECT pg_advisory_unlock(772231)", gate)) await release.ExecuteNonQueryAsync();
        await using var observer = await scenario.Source.OpenConnectionAsync();
        await using var transaction = await observer.BeginTransactionAsync();
        await using (var ownerLock = new NpgsqlCommand("SELECT id FROM users WHERE id = @owner FOR UPDATE", observer, transaction))
        {
            ownerLock.Parameters.AddWithValue("owner", TestJwt.UserId);
            await ownerLock.ExecuteScalarAsync();
        }
        await using var count = new NpgsqlCommand("SELECT count(*) FROM job_matches WHERE search_profile_id = @profile", observer, transaction);
        count.Parameters.AddWithValue("profile", profile);
        Assert.Equal(0L, await count.ExecuteScalarAsync());
    }
}
