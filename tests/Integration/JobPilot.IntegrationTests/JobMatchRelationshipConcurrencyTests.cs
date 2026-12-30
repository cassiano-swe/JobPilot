using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class JobMatchRelationshipConcurrencyTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task RefreshAndProfileOrResumeDeactivation_SerializeInBothOrders(bool refreshFirst, bool deleteResume)
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var profile = Guid.NewGuid(); var resume = Guid.NewGuid(); var source = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], false, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES (@source, @owner, 'greenhouse', 'relations');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
                VALUES (gen_random_uuid(), @owner, @source, '1', 'Developer', '', 'https://example.test/job', repeat('a',64));
            """))
        {
            seed.Parameters.AddWithValue("owner", TestJwt.UserId); seed.Parameters.AddWithValue("profile", profile);
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("source", source);
            await seed.ExecuteNonQueryAsync();
        }
        var triggerTarget = refreshFirst ? "INSERT ON job_matches" : "UPDATE ON search_profiles";
        await using (var trigger = scenario.Source.CreateCommand($"""
            CREATE FUNCTION gate_relationship() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN PERFORM pg_advisory_xact_lock(772233); RETURN NEW; END $$;
            CREATE TRIGGER gate_relation BEFORE {triggerTarget} FOR EACH ROW EXECUTE FUNCTION gate_relationship();
            """)) await trigger.ExecuteNonQueryAsync();
        await using var gate = await scenario.Source.OpenConnectionAsync();
        await using (var acquire = new NpgsqlCommand("SELECT pg_advisory_lock(772233)", gate)) await acquire.ExecuteNonQueryAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var path = $"/api/search-profiles/{profile}/matches";
        Task<HttpResponseMessage> Refresh() => scenario.Owner.PostAsync(path + "/refresh", null, deadline.Token);
        Task<HttpResponseMessage> Deactivate() => deleteResume
            ? scenario.Owner.DeleteAsync($"/api/resumes/{resume}?version=1", deadline.Token)
            : scenario.Owner.PutAsJsonAsync($"/api/search-profiles/{profile}/active", new { version = "1", isActive = false }, deadline.Token);
        var first = refreshFirst ? Refresh() : Deactivate();
        var firstPid = await WaitForBlockedPid(scenario.Source, gate.ProcessID, deadline.Token);
        var second = refreshFirst ? Deactivate() : Refresh();
        await WaitForBlockedPid(scenario.Source, firstPid, deadline.Token);
        await using (var release = new NpgsqlCommand("SELECT pg_advisory_unlock(772233)", gate)) await release.ExecuteNonQueryAsync();
        var firstResponse = await first; var secondResponse = await second;
        var deactivateStatus = deleteResume ? HttpStatusCode.NoContent : HttpStatusCode.OK;
        Assert.Equal(refreshFirst ? HttpStatusCode.OK : deactivateStatus, firstResponse.StatusCode);
        Assert.Equal(refreshFirst ? deactivateStatus : HttpStatusCode.NotFound, secondResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Owner.GetAsync(path)).StatusCode);
        await using var count = scenario.Source.CreateCommand("SELECT count(*) FROM job_matches WHERE search_profile_id = @profile");
        count.Parameters.AddWithValue("profile", profile);
        Assert.Equal(refreshFirst ? 1L : 0L, await count.ExecuteScalarAsync());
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
