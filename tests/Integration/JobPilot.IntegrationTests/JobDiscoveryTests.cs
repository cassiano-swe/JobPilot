using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using JobPilot.Infrastructure.Persistence.Repositories;
using Npgsql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class JobDiscoveryTests
{
    [Fact]
    public async Task RunAndList_RepeatImportsAreIdempotentAndOwnerScoped()
    {
        var provider = new FakeProvider();
        await using var scenario = await ResumeApiScenario.CreateAsync(provider);
        Assert.Equal(HttpStatusCode.Unauthorized, (await scenario.Anonymous.PostAsync("/api/job-discovery/run", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await scenario.Anonymous.GetAsync("/api/jobs")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync("/api/job-discovery/run", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync("/api/job-discovery/run", null)).StatusCode);
        var list = await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs");
        Assert.Equal(2, list.GetArrayLength());
        Assert.All(list.EnumerateArray(), j => Assert.Equal("1", j.GetProperty("version").GetString()));
        Assert.Empty((await scenario.Other.GetFromJsonAsync<JsonElement>("/api/jobs")).EnumerateArray());
        Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs?limit=1&offset=1")).EnumerateArray());
        Assert.Equal(HttpStatusCode.BadRequest, (await scenario.Owner.GetAsync("/api/jobs?limit=101")).StatusCode);

        var id = list[0].GetProperty("id").GetGuid();
        await using (var delete = scenario.Source.CreateCommand("UPDATE job_postings SET deleted_at = now(), version = version + 1 WHERE id = @id"))
        {
            delete.Parameters.AddWithValue("id", id);
            await delete.ExecuteNonQueryAsync();
        }
        await scenario.Owner.PostAsync("/api/job-discovery/run", null);
        Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs")).EnumerateArray());
        await using var retained = scenario.Source.CreateCommand("SELECT count(*) FROM job_postings WHERE deleted_at IS NOT NULL AND version = 2");
        Assert.Equal(1L, (long)(await retained.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task ConcurrentImports_CreateOneRecordPerExternalIdentity()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var repository = new JobRepository(scenario.Source);
        var jobs = new FakeProvider().Jobs;
        await Task.WhenAll(repository.ImportAsync(TestJwt.UserId, "example", jobs, default), repository.ImportAsync(TestJwt.UserId, "example", jobs, default));
        var result = await repository.ListAsync(TestJwt.UserId, 100, 0, default);
        Assert.Equal(2, result.Count);
        Assert.All(result, j => Assert.Equal(1, j.Version));
    }

    [Fact]
    public async Task ProviderFailure_ProducesTraceableSafeProblem()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync(new FakeProvider { Fail = true });
        var response = await scenario.Owner.PostAsync("/api/job-discovery/run", null);
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("JOB_PROVIDER_ERROR", problem.GetProperty("errorCode").GetString());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("traceId").GetString()));
        Assert.Empty((await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs")).EnumerateArray());
    }

    [Fact]
    public async Task Refresh_UpdatesChangedProviderDataButNeverRevivesDeletedSource()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var repository = new JobRepository(scenario.Source);
        var original = new FakeProvider().Jobs[0];
        await repository.ImportAsync(TestJwt.UserId, "example", [original], default);
        await repository.ImportAsync(TestJwt.UserId, "example", [original with { Title = "Updated", ContentHash = new string('C', 64) }], default);
        var updated = Assert.Single(await repository.ListAsync(TestJwt.UserId, 50, 0, default));
        Assert.Equal("Updated", updated.Title);
        Assert.Equal(2, updated.Version);
        await using (var delete = scenario.Source.CreateCommand("UPDATE job_sources SET deleted_at = now(), version = version + 1 WHERE user_id = @owner"))
        {
            delete.Parameters.AddWithValue("owner", TestJwt.UserId);
            await delete.ExecuteNonQueryAsync();
        }
        await repository.ImportAsync(TestJwt.UserId, "example", [original], default);
        Assert.Empty(await repository.ListAsync(TestJwt.UserId, 50, 0, default));
        await using var retained = scenario.Source.CreateCommand("SELECT version FROM job_postings WHERE id = @id");
        retained.Parameters.AddWithValue("id", updated.Id);
        Assert.Equal(2L, (long)(await retained.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Refresh_WaitsForOwnerDeletionAndDoesNotRevivePosting()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var repository = new JobRepository(scenario.Source);
        var original = new FakeProvider().Jobs[0];
        await repository.ImportAsync(TestJwt.UserId, "example", [original], default);
        var job = Assert.Single(await repository.ListAsync(TestJwt.UserId, 50, 0, default));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var blocker = await scenario.Source.OpenConnectionAsync(timeout.Token);
        await using var transaction = await blocker.BeginTransactionAsync(timeout.Token);
        await using (var ownerLock = new NpgsqlCommand("SELECT id FROM users WHERE id = @owner FOR UPDATE", blocker, transaction))
        {
            ownerLock.Parameters.AddWithValue("owner", TestJwt.UserId);
            await ownerLock.ExecuteScalarAsync(timeout.Token);
        }
        await using (var deletion = new NpgsqlCommand("UPDATE job_postings SET deleted_at = now(), version = version + 1 WHERE id = @id AND user_id = @owner AND version = 1 AND deleted_at IS NULL", blocker, transaction))
        {
            deletion.Parameters.AddWithValue("id", job.Id);
            deletion.Parameters.AddWithValue("owner", TestJwt.UserId);
            Assert.Equal(1, await deletion.ExecuteNonQueryAsync(timeout.Token));
        }
        var refresh = repository.ImportAsync(TestJwt.UserId, "example", [original with { ContentHash = new string('C', 64), Title = "Changed" }], timeout.Token);
        await using var waiting = scenario.Source.CreateCommand("SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE @blocker = ANY(pg_blocking_pids(pid)))");
        waiting.Parameters.AddWithValue("blocker", blocker.ProcessID);
        while (!(bool)(await waiting.ExecuteScalarAsync(timeout.Token))!)
        {
            if (refresh.IsCompleted) await refresh;
            await Task.Delay(20, timeout.Token);
        }
        await transaction.CommitAsync(timeout.Token);
        await refresh;
        Assert.Empty(await repository.ListAsync(TestJwt.UserId, 50, 0, timeout.Token));
        await using var retained = scenario.Source.CreateCommand("SELECT title, version FROM job_postings WHERE id = @id");
        retained.Parameters.AddWithValue("id", job.Id);
        await using var reader = await retained.ExecuteReaderAsync(timeout.Token);
        Assert.True(await reader.ReadAsync(timeout.Token));
        Assert.Equal(original.Title, reader.GetString(0));
        Assert.Equal(2, reader.GetInt64(1));
    }

    private sealed class FakeProvider : IJobProvider
    {
        public bool Fail { get; init; }
        public IReadOnlyList<string> Boards => ["example"];
        public IReadOnlyList<ProviderJob> Jobs => [
            new("1", "Engineer", null, "Description", null, null, null, "https://example.test/1", new string('A', 64)),
            new("2", "Designer", null, "Description", null, null, null, "https://example.test/2", new string('B', 64))];
        public Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken) =>
            Fail ? Task.FromException<IReadOnlyList<ProviderJob>>(new JobProviderException()) : Task.FromResult(Jobs);
    }
}
