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
    public async Task Import_NormalizedChanges_UpdateHashAndPreserveMissingEvidence()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var repository = new JobRepository(scenario.Source);
        var job = new FakeProvider().Jobs[0] with
        {
            PublishedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(7),
            Salary = 5000m,
            Remote = true,
            Normalized = new(Location: "Brazil", LocationObserved: true,
            SalaryCurrency: "USD", SalaryPeriod: "month", SalaryObserved: true, HiringEligibility: ["US"],
            HiringEligibilityExclusive: true, EligibilityObserved: true, RemoteObserved: true,
            SalaryCurrencyObserved: true, SalaryPeriodObserved: true)
        };
        var first = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
        Assert.True(await repository.ImportAsync(TestJwt.UserId, "example", first, [job], default));
        var original = Assert.Single(await repository.ListAsync(TestJwt.UserId, 10, 0, default));
        Assert.Equal("Brazil", original.Normalized!.Location);
        var replay = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
        await repository.ImportAsync(TestJwt.UserId, "example", replay, [job], default);
        Assert.Equal(1, Assert.Single(await repository.ListAsync(TestJwt.UserId, 10, 0, default)).Version);
        var missing = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
        await repository.ImportAsync(TestJwt.UserId, "example", missing, [job with { Salary = null, PublishedAt = null, Remote = null, Normalized = new() }], default);
        var preserved = Assert.Single(await repository.ListAsync(TestJwt.UserId, 10, 0, default));
        Assert.Equal("Brazil", preserved.Normalized!.Location);
        Assert.Equal(original.ContentHash, preserved.ContentHash);
        Assert.Equal(1, preserved.Version);
        var changed = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
        await repository.ImportAsync(TestJwt.UserId, "example", changed, [job with { Normalized = new(Location: "Canada", LocationObserved: true) }], default);
        var updated = Assert.Single(await repository.ListAsync(TestJwt.UserId, 10, 0, default));
        Assert.Equal("Canada", updated.Normalized!.Location);
        Assert.NotEqual(original.ContentHash, updated.ContentHash);
        Assert.Equal(2, updated.Version);
        var removed = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
        await repository.ImportAsync(TestJwt.UserId, "example", removed, [job with { Normalized = new(LocationObserved: true) }], default);
        Assert.Null(Assert.Single(await repository.ListAsync(TestJwt.UserId, 10, 0, default)).Normalized!.Location);
        var unknown = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
        await repository.ImportAsync(TestJwt.UserId, "example", unknown, [job with { Salary = null, PublishedAt = null, Remote = null,
            Normalized = new(RemoteObserved: true, PublishedAtObserved: true, EligibilityObserved: true) }], default);
        var cleared = Assert.Single(await repository.ListAsync(TestJwt.UserId, 10, 0, default));
        Assert.Null(cleared.Remote);
        Assert.Null(cleared.PublishedAt);
        Assert.Null(cleared.Normalized!.HiringEligibility);
        Assert.Null(cleared.Normalized.HiringEligibilityExclusive);
    }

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
        var first = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
        var second = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
        await Task.WhenAll(repository.ImportAsync(TestJwt.UserId, "example", first, jobs, default), repository.ImportAsync(TestJwt.UserId, "example", second, jobs, default));
        var result = await repository.ListAsync(TestJwt.UserId, 100, 0, default);
        Assert.Equal(2, result.Count);
        Assert.All(result, j => Assert.Equal(1, j.Version));
    }

    [Fact]
    public async Task LateOlderAttempt_DoesNotOverwriteNewerAppliedResult()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var repository = new JobRepository(scenario.Source);
        var oldAttempt = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
        var newAttempt = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
        var original = new FakeProvider().Jobs[0];
        var newer = original with { Title = "Newer", ContentHash = new string('C', 64) };

        Assert.True(await repository.ImportAsync(TestJwt.UserId, "example", newAttempt, [newer], default));
        Assert.False(await repository.ImportAsync(TestJwt.UserId, "example", oldAttempt, [original], default));

        var posting = Assert.Single(await repository.ListAsync(TestJwt.UserId, 50, 0, default));
        Assert.Equal("Newer", posting.Title);
        Assert.Equal(1, posting.Version);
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
    public async Task ProviderFailure_DoesNotPreventRemainingSourceFromCommitting()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync(new PartiallyFailingProvider());

        var response = await scenario.Owner.PostAsync("/api/job-discovery/run", null);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var job = Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs")).EnumerateArray());
        Assert.Equal("successful", job.GetProperty("board").GetString());
    }

    [Fact]
    public async Task PersistenceFailure_ReturnsSafeInternalError_AndCommitsLaterSource()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync(new InvalidDataProvider());
        var response = await scenario.Owner.PostAsync("/api/job-discovery/run", null);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("JOB_PROVIDER_ERROR", body);
        Assert.DoesNotContain("value too long", body, StringComparison.OrdinalIgnoreCase);
        var jobs = await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs");
        Assert.Equal("successful", Assert.Single(jobs.EnumerateArray()).GetProperty("board").GetString());
        await using var command = scenario.Source.CreateCommand("SELECT last_import_attempt FROM job_sources WHERE user_id = @owner AND board = 'failed'");
        command.Parameters.AddWithValue("owner", TestJwt.UserId);
        Assert.Equal(0L, (long)(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task ConcurrentRuns_SecondRunSkipsBusySourceWithoutOverwritingFirst()
    {
        var provider = new OrderedProvider();
        await using var scenario = await ResumeApiScenario.CreateAsync(provider);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var first = scenario.Owner.PostAsync("/api/job-discovery/run", null, timeout.Token);
        await provider.FirstStarted.Task.WaitAsync(timeout.Token);
        var second = await scenario.Owner.PostAsync("/api/job-discovery/run", null, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(0, (await second.Content.ReadFromJsonAsync<JsonElement>(timeout.Token)).GetProperty("received").GetInt32());
        provider.ReleaseFirst.SetResult();
        Assert.Equal(HttpStatusCode.OK, (await first).StatusCode);
        var list = await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs", timeout.Token);
        Assert.Single(list.EnumerateArray());
        Assert.Equal("Old", list[0].GetProperty("title").GetString());
        Assert.Equal("1", list[0].GetProperty("version").GetString());
    }

    [Fact]
    public async Task FailedImport_RollsBackAttemptMarkerAndAllowsEarlierSuccessfulResponse()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var repository = new JobRepository(scenario.Source);
        var first = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
        var second = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
        var job = new FakeProvider().Jobs[0];
        await Assert.ThrowsAsync<JobDiscoverySourceException>(() => repository.ImportAsync(TestJwt.UserId, "example", second, [job with { Title = new string('x', 201) }], default));
        await repository.ImportAsync(TestJwt.UserId, "example", first, [job], default);
        Assert.Equal(job.Title, Assert.Single(await repository.ListAsync(TestJwt.UserId, 50, 0, default)).Title);
    }

    [Fact]
    public async Task Run_DeletedBoardIsNotFetchedAndActiveBoardContinues()
    {
        var provider = new DeletedBoardProvider();
        await using var scenario = await ResumeApiScenario.CreateAsync(provider);
        var repository = new JobRepository(scenario.Source);
        Assert.NotNull(await repository.BeginDiscoveryAsync(TestJwt.UserId, "deleted", default));
        await using (var command = scenario.Source.CreateCommand("UPDATE job_sources SET deleted_at = now(), version = version + 1 WHERE user_id = @owner AND board = 'deleted'"))
        {
            command.Parameters.AddWithValue("owner", TestJwt.UserId);
            await command.ExecuteNonQueryAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync("/api/job-discovery/run", null)).StatusCode);
        Assert.Equal(new[] { "active" }, provider.Requested);
        Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs")).EnumerateArray());
    }

    [Fact]
    public async Task Run_SourceDeletedDuringFetch_DoesNotImportResponse()
    {
        var provider = new OrderedProvider();
        await using var scenario = await ResumeApiScenario.CreateAsync(provider);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var run = scenario.Owner.PostAsync("/api/job-discovery/run", null, timeout.Token);
        await provider.FirstStarted.Task.WaitAsync(timeout.Token);
        await using (var command = scenario.Source.CreateCommand("UPDATE job_sources SET deleted_at = now(), version = version + 1 WHERE user_id = @owner AND board = 'example'"))
        {
            command.Parameters.AddWithValue("owner", TestJwt.UserId);
            await command.ExecuteNonQueryAsync(timeout.Token);
        }
        provider.ReleaseFirst.SetResult();
        Assert.Equal(HttpStatusCode.OK, (await run).StatusCode);
        Assert.Empty((await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs", timeout.Token)).EnumerateArray());
        await using var count = scenario.Source.CreateCommand("SELECT count(*) FROM job_postings");
        Assert.Equal(0L, (long)(await count.ExecuteScalarAsync(timeout.Token))!);
    }

    [Fact]
    public async Task Run_OwnerDeactivatedDuringFetch_DoesNotPersistResponse()
    {
        var provider = new OrderedProvider();
        await using var scenario = await ResumeApiScenario.CreateAsync(provider);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var run = scenario.Owner.PostAsync("/api/job-discovery/run", null, timeout.Token);
        await provider.FirstStarted.Task.WaitAsync(timeout.Token);
        await using (var deactivate = scenario.Source.CreateCommand("UPDATE users SET active = FALSE WHERE id = @owner"))
        {
            deactivate.Parameters.AddWithValue("owner", TestJwt.UserId);
            await deactivate.ExecuteNonQueryAsync(timeout.Token);
        }
        provider.ReleaseFirst.SetResult();

        var response = await run;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, (await response.Content.ReadFromJsonAsync<JsonElement>(timeout.Token)).GetProperty("received").GetInt32());
        await using var count = scenario.Source.CreateCommand("SELECT count(*) FROM job_postings");
        Assert.Equal(0L, (long)(await count.ExecuteScalarAsync(timeout.Token))!);
    }

    [Fact]
    public async Task Refresh_UpdatesChangedProviderDataButNeverRevivesDeletedSource()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var repository = new JobRepository(scenario.Source);
        var original = new FakeProvider().Jobs[0];
        await ImportAsync(repository, original);
        await ImportAsync(repository, original with { Title = "Updated", ContentHash = new string('C', 64) });
        var updated = Assert.Single(await repository.ListAsync(TestJwt.UserId, 50, 0, default));
        Assert.Equal("Updated", updated.Title);
        Assert.Equal(2, updated.Version);
        await using (var delete = scenario.Source.CreateCommand("UPDATE job_sources SET deleted_at = now(), version = version + 1 WHERE user_id = @owner"))
        {
            delete.Parameters.AddWithValue("owner", TestJwt.UserId);
            await delete.ExecuteNonQueryAsync();
        }
        Assert.Null(await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default));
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
        await ImportAsync(repository, original);
        var job = Assert.Single(await repository.ListAsync(TestJwt.UserId, 50, 0, default));
        var attempt = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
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
        var refresh = repository.ImportAsync(TestJwt.UserId, "example", attempt, [original with { ContentHash = new string('C', 64), Title = "Changed" }], timeout.Token);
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

    private static async Task ImportAsync(JobRepository repository, ProviderJob job)
    {
        var attempt = (await repository.BeginDiscoveryAsync(TestJwt.UserId, "example", default))!.Value;
        await repository.ImportAsync(TestJwt.UserId, "example", attempt, [job], default);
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

    private sealed class OrderedProvider : IJobProvider
    {
        private int calls;
        public IReadOnlyList<string> Boards => ["example"];
        public TaskCompletionSource FirstStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirst { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken)
        {
            var first = Interlocked.Increment(ref calls) == 1;
            if (first)
            {
                FirstStarted.SetResult();
                await ReleaseFirst.Task.WaitAsync(cancellationToken);
            }
            return [new("1", first ? "Old" : "New", null, "Text", null, null, null, "https://example.test/1", new string(first ? 'A' : 'B', 64))];
        }
    }

    private sealed class DeletedBoardProvider : IJobProvider
    {
        public IReadOnlyList<string> Boards => ["deleted", "active"];
        public List<string> Requested { get; } = [];
        public Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken)
        {
            Requested.Add(board);
            if (board == "deleted") throw new JobProviderException();
            return Task.FromResult<IReadOnlyList<ProviderJob>>([new("1", "Active", null, "", null, null, null, "https://example.test/1", new string('A', 64))]);
        }
    }

    private sealed class PartiallyFailingProvider : IJobProvider
    {
        public IReadOnlyList<string> Boards => ["failed", "successful"];

        public Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken) =>
            board == "failed"
                ? Task.FromException<IReadOnlyList<ProviderJob>>(new JobProviderException())
                : Task.FromResult<IReadOnlyList<ProviderJob>>([
                    new("1", "Successful", null, "", null, null, null,
                        "https://example.test/1", new string('A', 64))
                ]);
    }

    private sealed class InvalidDataProvider : IJobProvider
    {
        public IReadOnlyList<string> Boards => ["failed", "successful"];
        public Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ProviderJob>>([
                new("1", board == "failed" ? new string('x', 201) : "Valid", null, "", null, null, null,
                    "https://example.test/1", new string('A', 64))
            ]);
    }
}
