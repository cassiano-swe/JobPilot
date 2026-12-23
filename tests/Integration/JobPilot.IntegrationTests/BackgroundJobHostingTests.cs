extern alias business;

using System.Net;
using Hangfire;
using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using JobPilot.Domain.Entities;
using JobPilot.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class BackgroundJobHostingTests
{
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
        IJobProvider? provider = null) =>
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
}
