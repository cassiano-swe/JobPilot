using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class JobMatchLifecycleTests
{
    [Fact]
    public async Task DeletedPostingSourceAndResume_HideMatchesButRetainHistory()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var profile = Guid.NewGuid(); var resume = Guid.NewGuid(); var source = Guid.NewGuid();
        var first = Guid.NewGuid(); var second = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], false, 0, 30, true);
            INSERT INTO job_sources (id, user_id, provider, board) VALUES (@source, @owner, 'greenhouse', 'lifecycle');
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash) VALUES
                (@first, @owner, @source, '1', 'Developer', '', 'https://example.test/1', repeat('a',64)),
                (@second, @owner, @source, '2', 'Developer', '', 'https://example.test/2', repeat('b',64));
            """))
        {
            seed.Parameters.AddWithValue("owner", TestJwt.UserId); seed.Parameters.AddWithValue("resume", resume);
            seed.Parameters.AddWithValue("profile", profile); seed.Parameters.AddWithValue("source", source);
            seed.Parameters.AddWithValue("first", first); seed.Parameters.AddWithValue("second", second);
            await seed.ExecuteNonQueryAsync();
        }
        var path = $"/api/search-profiles/{profile}/matches";
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync(path + "/refresh", null)).StatusCode);
        var before = await scenario.Owner.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(2, before.GetArrayLength());
        var firstMatch = before.EnumerateArray().Single(x => x.GetProperty("jobPostingId").GetGuid() == first).GetProperty("id").GetGuid();
        await using (var delete = scenario.Source.CreateCommand("UPDATE job_postings SET deleted_at = now(), version = version + 1 WHERE id = @id"))
        { delete.Parameters.AddWithValue("id", first); await delete.ExecuteNonQueryAsync(); }
        Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>(path)).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Owner.PostAsJsonAsync($"/api/matches/{firstMatch}/dismiss", new { version = "1" })).StatusCode);
        await using (var delete = scenario.Source.CreateCommand("UPDATE job_sources SET deleted_at = now(), version = version + 1 WHERE id = @id"))
        { delete.Parameters.AddWithValue("id", source); await delete.ExecuteNonQueryAsync(); }
        Assert.Empty((await scenario.Owner.GetFromJsonAsync<JsonElement>(path)).EnumerateArray());
        Assert.Equal(HttpStatusCode.NoContent, (await scenario.Owner.DeleteAsync($"/api/resumes/{resume}?version=1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Owner.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Owner.PostAsync(path + "/refresh", null)).StatusCode);
        await using var retained = scenario.Source.CreateCommand("SELECT count(*) FROM job_matches WHERE search_profile_id = @profile");
        retained.Parameters.AddWithValue("profile", profile);
        Assert.Equal(2L, await retained.ExecuteScalarAsync());
    }
}
