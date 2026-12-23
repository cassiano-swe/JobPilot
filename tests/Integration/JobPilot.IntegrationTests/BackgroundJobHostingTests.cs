extern alias business;

using System.Net;
using Hangfire;
using Hangfire.PostgreSql;
using Hangfire.Storage;
using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using JobPilot.Domain.Entities;
using JobPilot.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class BackgroundJobHostingTests
{
    [Fact]
    public async Task HostLogs_ManualRequestAndScheduledJob_EmitCorrelationWithoutSensitiveException()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await TestJwt.SeedAuthorAsync(source);
        var sink = new LogCaptureProvider();
        await using var app = Factory(database.GetConnectionString(), "Development", new StateProvider("systemic"), sink);
        using var client = app.CreateAuthenticatedClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var response = await client.PostAsync("/api/job-discovery/run", null, timeout.Token);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var jobId = app.Services.GetRequiredService<IBackgroundJobClient>().Enqueue<business::JobPilot.WebApi.BackgroundJobs.ScheduledJobDiscoveryJob>(
            job => job.RunAsync(null, CancellationToken.None));
        var storage = app.Services.GetRequiredService<JobStorage>();
        while (storage.GetMonitoringApi().JobDetails(jobId)?.History.FirstOrDefault()?.StateName != "Failed")
            await Task.Delay(100, timeout.Token);

        var entries = sink.Entries.ToArray();
        Assert.Contains(entries, e => e.Scope.ContainsKey("TraceIdentifier") && e.Message.Contains("HTTP POST", StringComparison.Ordinal));
        Assert.Contains(entries, e => e.Scope.TryGetValue("BackgroundJobId", out var id) && Equals(id, jobId) && e.Message.Contains("Scheduled discovery failed", StringComparison.Ordinal));
        Assert.All(entries, e =>
        {
            Assert.DoesNotContain("sensitive-marker", e.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sensitive-marker", e.Exception ?? "", StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task ExistingVersion22Storage_UpgradesAndPreservesBusinessAndTechnicalData()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        var owner = Guid.NewGuid();
        await new UserRepository(source).CreateAsync(User.Reconstitute(owner, "Existing user", "existing@example.test", "hash", true), default);
        var scripts = typeof(PostgreSqlStorage).Assembly;
        for (var version = 3; version <= 22; version++)
        {
            await using var stream = scripts.GetManifestResourceStream($"Hangfire.PostgreSql.Scripts.Install.v{version}.sql")!;
            using var reader = new StreamReader(stream);
            await using var migration = source.CreateCommand(await reader.ReadToEndAsync());
            await migration.ExecuteNonQueryAsync();
            await using var setVersion = source.CreateCommand("UPDATE hangfire.schema SET version = @version");
            setVersion.Parameters.AddWithValue("version", version);
            await setVersion.ExecuteNonQueryAsync();
        }
        await using (var seed = source.CreateCommand("INSERT INTO hangfire.hash (key, field, value) VALUES ('upgrade-test', 'marker', 'retained')"))
            await seed.ExecuteNonQueryAsync();

        await using (var app = Factory(database.GetConnectionString(), "Development"))
        {
            using var client = app.CreateClient();
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        }

        await using var verify = source.CreateCommand("SELECT (SELECT version FROM hangfire.schema), (SELECT value FROM hangfire.hash WHERE key = 'upgrade-test' AND field = 'marker'), (SELECT name FROM public.users WHERE id = @owner)");
        verify.Parameters.AddWithValue("owner", owner);
        await using var result = await verify.ExecuteReaderAsync();
        Assert.True(await result.ReadAsync());
        Assert.Equal(23, result.GetInt32(0));
        Assert.Equal("retained", result.GetString(1));
        Assert.Equal("Existing user", result.GetString(2));
    }

    [Fact]
    public async Task SeparateWebHosts_ManualHttpAndScheduledJob_ShareDistributedLock()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await TestJwt.SeedAuthorAsync(source);
        var provider = new OverlapProvider();
        await using var manualHost = Factory(database.GetConnectionString(), "Development", provider)
            .WithWebHostBuilder(builder => builder.UseSetting("BackgroundJobs:Enabled", "false"));
        await using var scheduledHost = Factory(database.GetConnectionString(), "Development", provider);
        using var manualClient = manualHost.CreateAuthenticatedClient();
        using var scheduledClient = scheduledHost.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));

        var manual = manualClient.PostAsync("/api/job-discovery/run", null, timeout.Token);
        await provider.Started.Task.WaitAsync(timeout.Token);
        var client = scheduledHost.Services.GetRequiredService<IBackgroundJobClient>();
        var storage = scheduledHost.Services.GetRequiredService<JobStorage>();
        var overlap = client.Enqueue<business::JobPilot.WebApi.BackgroundJobs.ScheduledJobDiscoveryJob>(job => job.RunAsync(null, CancellationToken.None));
        while (storage.GetMonitoringApi().JobDetails(overlap)?.History.FirstOrDefault()?.StateName != "Succeeded")
            await Task.Delay(100, timeout.Token);
        Assert.Equal(1, provider.Calls);
        provider.Release.TrySetResult();
        Assert.Equal(HttpStatusCode.OK, (await manual).StatusCode);

        var replay = client.Enqueue<business::JobPilot.WebApi.BackgroundJobs.ScheduledJobDiscoveryJob>(job => job.RunAsync(null, CancellationToken.None));
        while (storage.GetMonitoringApi().JobDetails(replay)?.History.FirstOrDefault()?.StateName != "Succeeded")
            await Task.Delay(100, timeout.Token);
        Assert.Equal(2, provider.Calls);
        await using var count = source.CreateCommand("SELECT count(*) FROM job_postings WHERE user_id = @owner AND version = 1");
        count.Parameters.AddWithValue("owner", TestJwt.UserId);
        Assert.Equal(1L, (long)(await count.ExecuteScalarAsync(timeout.Token))!);
    }

    [Fact]
    public async Task RelaxedMisfire_SeveralMissedOccurrences_CreateOneJob()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await new UserRepository(source).CreateAsync(
            User.Reconstitute(Guid.NewGuid(), "Scheduled user", "misfire@example.test", "hash", true), default);
        var provider = new CountingProvider();
        await using (var first = Factory(database.GetConnectionString(), "Development", provider))
        {
            using var client = first.CreateClient();
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
        var lastLocal = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).Date.AddDays(-4).AddHours(8);
        var last = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(lastLocal, zone));
        var past = last.AddDays(1);
        await using (var command = source.CreateCommand("""
            UPDATE hangfire.hash SET value = @past WHERE key = 'recurring-job:jobpilot-daily-greenhouse-discovery' AND field = 'NextExecution';
            UPDATE hangfire.hash SET value = @created WHERE key = 'recurring-job:jobpilot-daily-greenhouse-discovery' AND field = 'CreatedAt';
            INSERT INTO hangfire.hash (key, field, value) VALUES ('recurring-job:jobpilot-daily-greenhouse-discovery', 'LastExecution', @last)
            ON CONFLICT (key, field) DO UPDATE SET value = EXCLUDED.value;
            UPDATE hangfire.set SET score = @score WHERE key = 'recurring-jobs' AND value = 'jobpilot-daily-greenhouse-discovery';
            """))
        {
            command.Parameters.AddWithValue("past", past.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("last", last.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("created", last.AddDays(-1).UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("score", (double)past.ToUnixTimeSeconds());
            Assert.Equal(4, await command.ExecuteNonQueryAsync());
        }

        await using (var restarted = Factory(database.GetConnectionString(), "Development", provider))
        {
            using var client = restarted.CreateClient();
            var storage = restarted.Services.GetRequiredService<JobStorage>();
            using (var initial = storage.GetConnection())
            {
                var initialSchedule = initial.GetRecurringJobs().Single(x => x.Id == "jobpilot-daily-greenhouse-discovery");
                Assert.True(initialSchedule.NextExecution <= DateTime.UtcNow || initialSchedule.LastJobId is not null,
                    $"Startup changed NextExecution to {initialSchedule.NextExecution:O}; error: {initialSchedule.Error}");
            }
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            while (storage.GetMonitoringApi().SucceededListCount() < 1 && !timeout.IsCancellationRequested)
            {
                Assert.Equal(0, storage.GetMonitoringApi().FailedCount());
                await Task.Delay(100);
            }
            using var connection = storage.GetConnection();
            var recurring = connection.GetRecurringJobs().Single(x => x.Id == "jobpilot-daily-greenhouse-discovery");
            Assert.False(timeout.IsCancellationRequested, $"No job succeeded; next={recurring.NextExecution:O}; error={recurring.Error}; calls={provider.Calls}; scheduled={storage.GetMonitoringApi().ScheduledCount()}; failed={storage.GetMonitoringApi().FailedCount()}");
            Assert.True(recurring.NextExecution > DateTime.UtcNow);
            Assert.Equal(1, provider.Calls);
            Assert.Equal(1, storage.GetMonitoringApi().SucceededListCount());
            Assert.Equal(0, storage.GetMonitoringApi().EnqueuedCount("default"));
        }
    }

    [Fact]
    public async Task DevelopmentHost_ProvisionsTechnicalSchemaRegistersScheduleAndPersistsItAcrossRestart()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();

        await using (var first = Factory(database.GetConnectionString(), "Development"))
        {
            using var client = first.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/hangfire")).StatusCode);
            AssertSchedule(first.Services);
        }

        await using (var restarted = Factory(database.GetConnectionString(), "Development"))
        {
            using var client = restarted.CreateClient();
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
            AssertSchedule(restarted.Services);
        }

        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await using var schema = source.CreateCommand("SELECT count(*) FROM information_schema.tables WHERE table_schema = 'hangfire'");
        Assert.True((long)(await schema.ExecuteScalarAsync())! > 0);
    }

    [Theory]
    [InlineData("Staging")]
    [InlineData("Production")]
    public async Task NonDevelopmentHost_DoesNotRegisterDashboardEndpoint(string environment)
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var app = Factory(database.GetConnectionString(), environment);
        using var client = app.CreateAuthenticatedClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/hangfire")).StatusCode);
    }

    [Fact]
    public async Task PersistedDelayedJob_IsRecoveredAfterWebApiRestart()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await new UserRepository(source).CreateAsync(
            User.Reconstitute(Guid.NewGuid(), "Scheduled user", "scheduled@example.test", "hash", true),
            default);
        var provider = new FakeProvider();
        string jobId;

        await using (var first = Factory(database.GetConnectionString(), "Development", provider))
        {
            using var client = first.CreateClient();
            jobId = first.Services.GetRequiredService<IBackgroundJobClient>().Schedule<business::JobPilot.WebApi.BackgroundJobs.ScheduledJobDiscoveryJob>(
                job => job.RunAsync(null, CancellationToken.None),
                TimeSpan.FromSeconds(3));
        }

        await Task.Delay(TimeSpan.FromSeconds(3));
        await using (var restarted = Factory(database.GetConnectionString(), "Development", provider))
        {
            using var client = restarted.CreateClient();
            var storage = restarted.Services.GetRequiredService<JobStorage>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (storage.GetMonitoringApi().JobDetails(jobId)?.History.FirstOrDefault()?.StateName != "Succeeded")
                await Task.Delay(100, timeout.Token);
        }

        await using var count = source.CreateCommand("SELECT count(*) FROM job_postings");
        Assert.Equal(1L, (long)(await count.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task ProcessingJob_StopsAndRecoversAfterHostRestart()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await new UserRepository(source).CreateAsync(
            User.Reconstitute(Guid.NewGuid(), "Scheduled user", "restart@example.test", "hash", true), default);
        var provider = new RestartProvider();
        string jobId;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        await using (var first = Factory(database.GetConnectionString(), "Development", provider))
        {
            using var client = first.CreateClient();
            jobId = first.Services.GetRequiredService<IBackgroundJobClient>().Enqueue<business::JobPilot.WebApi.BackgroundJobs.ScheduledJobDiscoveryJob>(
                job => job.RunAsync(null, CancellationToken.None));
            await provider.Started.Task.WaitAsync(timeout.Token);
        }

        await using (var restarted = Factory(database.GetConnectionString(), "Development", provider))
        {
            using var client = restarted.CreateClient();
            var storage = restarted.Services.GetRequiredService<JobStorage>();
            while (storage.GetMonitoringApi().JobDetails(jobId)?.History.FirstOrDefault()?.StateName != "Succeeded")
                await Task.Delay(100, timeout.Token);
        }
        await using var count = source.CreateCommand("SELECT count(*) FROM job_postings WHERE version = 1");
        Assert.Equal(1L, (long)(await count.ExecuteScalarAsync(timeout.Token))!);
        Assert.Equal(2, provider.Calls);
    }

    [Theory]
    [InlineData("systemic", "Failed")]
    [InlineData("provider", "Failed")]
    [InlineData("partial", "Succeeded")]
    public async Task ScheduledJob_RecordsSafeTerminalStateWithoutRetry(string scenario, string expectedState)
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await new UserRepository(source).CreateAsync(
            User.Reconstitute(Guid.NewGuid(), "Scheduled user", "state@example.test", "hash", true), default);
        var provider = new StateProvider(scenario);
        await using var app = Factory(database.GetConnectionString(), "Development", provider);
        using var client = app.CreateClient();
        var jobId = app.Services.GetRequiredService<IBackgroundJobClient>().Enqueue<business::JobPilot.WebApi.BackgroundJobs.ScheduledJobDiscoveryJob>(
            job => job.RunAsync(null, CancellationToken.None));
        var storage = app.Services.GetRequiredService<JobStorage>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Hangfire.Storage.Monitoring.JobDetailsDto? details;
        do
        {
            details = storage.GetMonitoringApi().JobDetails(jobId);
            if (details?.History.FirstOrDefault()?.StateName == expectedState) break;
            await Task.Delay(100, timeout.Token);
        } while (true);

        Assert.DoesNotContain("sensitive-marker", System.Text.Json.JsonSerializer.Serialize(details!.History), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, details!.History.Count(entry => entry.StateName == "Processing"));
        Assert.Equal(scenario == "partial" ? 2 : 1, provider.Calls);
    }

    private static void AssertSchedule(IServiceProvider services)
    {
        var storage = services.GetRequiredService<JobStorage>();
        using var connection = storage.GetConnection();
        var schedule = connection.GetAllEntriesFromHash("recurring-job:jobpilot-daily-greenhouse-discovery");
        Assert.NotNull(schedule);
        Assert.Equal("0 8 * * *", schedule["Cron"]);
        Assert.Equal("America/Sao_Paulo", schedule["TimeZoneId"]);
    }

    private static WebApplicationFactory<business::Program> Factory(
        string connection,
        string environment,
        IJobProvider? provider = null,
        ILoggerProvider? sink = null) =>
        new WebApplicationFactory<business::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("ConnectionStrings:Postgres", connection);
            builder.UseSetting("Jwt:Issuer", TestJwt.Issuer);
            builder.UseSetting("Jwt:Audience", TestJwt.Audience);
            builder.UseSetting("Jwt:SigningKey", TestJwt.SigningKey);
            builder.UseSetting("BackgroundJobs:Enabled", "true");
            if (provider is not null)
                builder.ConfigureServices(services => services.AddSingleton(provider));
            if (sink is not null)
                builder.ConfigureLogging(logging => logging.AddProvider(sink));
        });

    private sealed class FakeProvider : IJobProvider
    {
        public IReadOnlyList<string> Boards => ["example"];

        public Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ProviderJob>>([
                new("1", "Scheduled", null, "Description", null, null, null,
                    "https://example.test/1", new string('A', 64))
            ]);
    }

    private sealed class StateProvider(string scenario) : IJobProvider
    {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public IReadOnlyList<string> Boards => scenario == "partial" ? ["failed", "success"] : ["failed"];
        public Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            if (scenario == "systemic") throw new InvalidOperationException("sensitive-marker");
            if (board == "failed") throw new JobProviderException();
            return Task.FromResult<IReadOnlyList<ProviderJob>>([]);
        }
    }

    private sealed class RestartProvider : IJobProvider
    {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<string> Boards => ["example"];
        public async Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                Started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            return [new("1", "Recovered", null, "Description", null, null, null, "https://example.test/1", new string('A', 64))];
        }
    }

    private sealed class OverlapProvider : IJobProvider
    {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<string> Boards => ["example"];
        public async Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                Started.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            return [new("1", "Job", null, "Description", null, null, null, "https://example.test/1", new string('A', 64))];
        }
    }

    private sealed class CountingProvider : IJobProvider
    {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public IReadOnlyList<string> Boards => ["example"];
        public Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult<IReadOnlyList<ProviderJob>>([]);
        }
    }

    private sealed class LogCaptureProvider : ILoggerProvider, ISupportExternalScope
    {
        private IExternalScopeProvider scopes = new LoggerExternalScopeProvider();
        public System.Collections.Concurrent.ConcurrentQueue<CapturedLog> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => new LogCapture(this);
        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => scopes = scopeProvider;
        public void Dispose() { }

        private sealed class LogCapture(LogCaptureProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => owner.scopes.Push(state);
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var scope = new Dictionary<string, object>();
                owner.scopes.ForEachScope((item, values) =>
                {
                    if (item is IEnumerable<KeyValuePair<string, object?>> pairs)
                        foreach (var pair in pairs) if (pair.Value is not null) values[pair.Key] = pair.Value;
                }, scope);
                owner.Entries.Enqueue(new(formatter(state, exception), exception?.ToString(), scope));
            }
        }
    }

    private sealed record CapturedLog(string Message, string? Exception, Dictionary<string, object> Scope);
}
