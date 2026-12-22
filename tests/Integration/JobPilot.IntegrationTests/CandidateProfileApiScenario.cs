extern alias business;
using System.Net.Http.Headers;
using JobPilot.Domain.Entities;
using JobPilot.Infrastructure.Persistence.Repositories;
using JobPilot.Infrastructure.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Testcontainers.PostgreSql;

namespace JobPilot.IntegrationTests;

internal sealed class CandidateProfileApiScenario : IAsyncDisposable
{
    private readonly PostgreSqlContainer database;
    private readonly NpgsqlDataSource source;
    private readonly WebApplicationFactory<business::Program> app;
    public HttpClient Anonymous { get; }
    public HttpClient Owner { get; }
    public HttpClient Other { get; }

    private CandidateProfileApiScenario(PostgreSqlContainer database, NpgsqlDataSource source, WebApplicationFactory<business::Program> app, Guid otherId)
    {
        this.database = database;
        this.source = source;
        this.app = app;
        Anonymous = app.CreateClient();
        Owner = app.CreateAuthenticatedClient();
        Other = app.CreateClient();
        var settings = JwtSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Issuer"] = TestJwt.Issuer, ["Jwt:Audience"] = TestJwt.Audience, ["Jwt:SigningKey"] = TestJwt.SigningKey }).Build());
        Other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtAccessTokenIssuer(settings, TimeProvider.System).Issue(otherId).Value);
    }

    public static async Task<CandidateProfileApiScenario> CreateAsync()
    {
        var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await TestJwt.SeedAuthorAsync(source);
        var otherId = Guid.NewGuid();
        await new UserRepository(source).CreateAsync(User.Reconstitute(otherId, "Other", "other@example.test", "hash", true), default);
        var app = new WebApplicationFactory<business::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("BackgroundJobs:Enabled", "false");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = TestJwt.Issuer, ["Jwt:Audience"] = TestJwt.Audience, ["Jwt:SigningKey"] = TestJwt.SigningKey,
                ["ConnectionStrings:Postgres"] = database.GetConnectionString()
            }));
        });
        return new CandidateProfileApiScenario(database, source, app, otherId);
    }

    public async ValueTask DisposeAsync()
    {
        Anonymous.Dispose();
        Owner.Dispose();
        Other.Dispose();
        await app.DisposeAsync();
        await source.DisposeAsync();
        await database.DisposeAsync();
    }
}
