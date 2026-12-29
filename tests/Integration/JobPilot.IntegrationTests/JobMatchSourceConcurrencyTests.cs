using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class JobMatchSourceConcurrencyTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task RefreshAndRelatedDeletion_SerializeWithoutExposingInactiveRows(bool refreshFirst, bool deleteSource)
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var profile = Guid.NewGuid(); var resume = Guid.NewGuid(); var source = Guid.NewGuid(); var posting = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], false, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES (@source, @owner, 'greenhouse', 'source-race');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
                VALUES (@posting, @owner, @source, '1', 'Developer', '', 'https://example.test/job', repeat('a',64));
            """))
        {
            seed.Parameters.AddWithValue("owner", TestJwt.UserId); seed.Parameters.AddWithValue("profile", profile);
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("source", source); seed.Parameters.AddWithValue("posting", posting);
            await seed.ExecuteNonQueryAsync();
        }
        var triggerTarget = refreshFirst ? "INSERT ON job_matches" : deleteSource ? "UPDATE ON job_sources" : "UPDATE ON job_postings";
        await using (var trigger = scenario.Source.CreateCommand($"""
            CREATE FUNCTION gate_source_change() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN PERFORM pg_advisory_xact_lock(772234); RETURN NEW; END $$;
            CREATE TRIGGER gate_source BEFORE {triggerTarget} FOR EACH ROW EXECUTE FUNCTION gate_source_change();
            """)) await trigger.ExecuteNonQueryAsync();
        await using var gate = await scenario.Source.OpenConnectionAsync();
        await using (var acquire = new NpgsqlCommand("SELECT pg_advisory_lock(772234)", gate)) await acquire.ExecuteNonQueryAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var path = $"/api/search-profiles/{profile}/matches";
        Task<HttpResponseMessage> Refresh() => scenario.Owner.PostAsync(path + "/refresh", null, deadline.Token);
        async Task<HttpResponseMessage> Delete()
        {
            await using var connection = await scenario.Source.OpenConnectionAsync(deadline.Token);
            await using var transaction = await connection.BeginTransactionAsync(deadline.Token);
            await using (var ownerLock = new NpgsqlCommand("SELECT id FROM users WHERE id = @owner FOR UPDATE", connection, transaction))
            { ownerLock.Parameters.AddWithValue("owner", TestJwt.UserId); await ownerLock.ExecuteScalarAsync(deadline.Token); }
            var sql = deleteSource ? "UPDATE job_sources SET deleted_at = now(), version = version + 1 WHERE id = @id AND user_id = @owner" :
                "UPDATE job_postings SET deleted_at = now(), version = version + 1 WHERE id = @id AND user_id = @owner";
            await using (var update = new NpgsqlCommand(sql, connection, transaction))
            { update.Parameters.AddWithValue("id", deleteSource ? source : posting); update.Parameters.AddWithValue("owner", TestJwt.UserId); await update.ExecuteNonQueryAsync(deadline.Token); }
            await transaction.CommitAsync(deadline.Token);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        var first = refreshFirst ? Refresh() : Delete();
        var firstPid = await WaitForBlockedPid(scenario.Source, gate.ProcessID, deadline.Token);
        var second = refreshFirst ? Delete() : Refresh();
        await WaitForBlockedPid(scenario.Source, firstPid, deadline.Token);
        await using (var release = new NpgsqlCommand("SELECT pg_advisory_unlock(772234)", gate)) await release.ExecuteNonQueryAsync();
        var firstResponse = await first; var secondResponse = await second;
        Assert.Equal(refreshFirst ? HttpStatusCode.OK : HttpStatusCode.NoContent, firstResponse.StatusCode);
        Assert.Equal(refreshFirst ? HttpStatusCode.NoContent : HttpStatusCode.OK, secondResponse.StatusCode);
        Assert.Empty((await scenario.Owner.GetFromJsonAsync<JsonElement>(path)).EnumerateArray());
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
