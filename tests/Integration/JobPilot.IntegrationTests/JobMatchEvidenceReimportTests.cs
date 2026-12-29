using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using JobPilot.Application.UseCases.JobMatches;
using JobPilot.Infrastructure.Jobs;
using JobPilot.Infrastructure.Persistence.Repositories;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class JobMatchEvidenceReimportTests
{
    [Theory]
    [InlineData("\"salary\":{\"currency\":\"EUR\"}", "EUR", null, null)]
    [InlineData("\"salary\":{\"period\":\"year\"}", null, "year", null)]
    [InlineData("\"salary\":{\"amount\":7000}", null, null, 7000)]
    [InlineData("\"salary\":{\"min\":5000}", null, null, null)]
    [InlineData("\"salary\":42", null, null, null)]
    public async Task PartialSalaryReimport_DoesNotCombineObservations_AndReplayIsIdempotent(
        string fields, string? currency, string? period, int? amount)
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var repository = new JobRepository(scenario.Source);
        await Import(repository, "\"salary\":{\"amount\":6000,\"currency\":\"USD\",\"period\":\"month\"}");
        var before = Assert.Single(await repository.ListAsync(TestJwt.UserId, 10, 0, default));
        await Import(repository, fields);
        var changed = Assert.Single(await repository.ListAsync(TestJwt.UserId, 10, 0, default));
        Assert.Equal(currency, changed.Normalized!.SalaryCurrency);
        Assert.Equal(period, changed.Normalized.SalaryPeriod);
        Assert.Equal(amount, changed.Salary);
        Assert.Null(changed.Normalized.SalaryMin);
        Assert.Null(changed.Normalized.SalaryMax);
        var now = DateTimeOffset.UtcNow;
        var result = new DeterministicJobFilter().Evaluate(
            new FilterProfile(["Developer"], [], null, false, 5000, "EUR", "month", 30),
            new FilterPosting(changed.Title, null, null, null, changed.Salary, changed.Normalized.SalaryMin,
                changed.Normalized.SalaryMax, changed.Normalized.SalaryCurrency, changed.Normalized.SalaryPeriod, null), now);
        Assert.Contains(result.Restrictions, r => r.Criterion == "MinimumSalary" && r.Outcome == "Unknown");
        Assert.NotEqual(before.ContentHash, changed.ContentHash);
        Assert.Equal(before.Version + 1, changed.Version);
        await Import(repository, fields);
        var replay = Assert.Single(await repository.ListAsync(TestJwt.UserId, 10, 0, default));
        Assert.Equal(changed.ContentHash, replay.ContentHash);
        Assert.Equal(changed.Version, replay.Version);
    }

    [Theory]
    [InlineData("\"hiring_eligibility_exclusive\":false,\"onsite_required\":true")]
    [InlineData("\"hiring_eligibility_exclusive\":null,\"onsite_required\":null")]
    [InlineData("\"hiring_eligibility\":[\"US residents only\"],\"hiring_eligibility_exclusive\":false,\"workplace_type\":\"remote\",\"onsite_required\":true")]
    public async Task RevokedOrContradictoryEvidence_ReimportAndRefresh_NoLongerUsesOldEvidence(string fields)
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var profile = Guid.NewGuid(); var resume = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, location, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], 'Brazil', true, 0, 30, true);
            """))
        {
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("profile", profile);
            seed.Parameters.AddWithValue("owner", TestJwt.UserId); await seed.ExecuteNonQueryAsync();
        }
        var repository = new JobRepository(scenario.Source);
        await Import(repository, "\"hiring_eligibility\":[\"US\"],\"hiring_eligibility_exclusive\":true,\"workplace_type\":\"remote\"");
        var path = $"/api/search-profiles/{profile}/matches";
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync(path + "/refresh", null)).StatusCode);
        var excluded = await scenario.Owner.GetFromJsonAsync<JsonElement>(path + "?status=Excluded");
        Assert.Single(excluded.EnumerateArray());
        await Import(repository, fields);
        var updated = Assert.Single(await repository.ListAsync(TestJwt.UserId, 10, 0, default));
        Assert.Null(updated.Remote);
        Assert.Null(updated.Normalized!.HiringEligibilityExclusive);
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync(path + "/refresh", null)).StatusCode);
        var matches = await scenario.Owner.GetFromJsonAsync<JsonElement>(path);
        var match = Assert.Single(matches.EnumerateArray());
        Assert.Equal("Reviewable", match.GetProperty("status").GetString());
    }

    private static async Task Import(JobRepository repository, string fields)
    {
        var body = "{\"jobs\":[{\"id\":1,\"title\":\"Developer\",\"absolute_url\":\"https://example.test/1\"," + fields + "}]}";
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Greenhouse:AuthorizedBoards:0"] = "example" }).Build();
        var provider = new GreenhouseJobProvider(new HttpClient(new JsonHandler(body)), config);
        var jobs = await provider.FetchAsync("example", default);
        var attempt = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
        Assert.True(await repository.ImportAsync(TestJwt.UserId, "example", attempt, jobs, default));
    }

    private sealed class JsonHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}
