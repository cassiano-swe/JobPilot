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
using JobPilot.Application.Abstractions.Jobs;
using Microsoft.Extensions.DependencyInjection;

namespace JobPilot.IntegrationTests;

internal sealed class ResumeApiScenario : IAsyncDisposable
{
    private readonly PostgreSqlContainer database;
    private readonly WebApplicationFactory<business::Program> app;
    public NpgsqlDataSource Source { get; }
    public HttpClient Anonymous { get; }
    public HttpClient Owner { get; }
    public HttpClient Other { get; }

    private ResumeApiScenario(PostgreSqlContainer database, NpgsqlDataSource source, WebApplicationFactory<business::Program> app, Guid otherId)
    {
        this.database = database;
        Source = source;
        this.app = app;
        Anonymous = app.CreateClient();
        Owner = app.CreateAuthenticatedClient();
        Other = app.CreateClient();
        var settings = JwtSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Issuer"] = TestJwt.Issuer, ["Jwt:Audience"] = TestJwt.Audience, ["Jwt:SigningKey"] = TestJwt.SigningKey }).Build());
        Other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtAccessTokenIssuer(settings, TimeProvider.System).Issue(otherId).Value);
    }

    public static async Task<ResumeApiScenario> CreateAsync(IJobProvider? jobProvider = null)
    {
        var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await TestJwt.SeedAuthorAsync(source);
        var otherId = Guid.NewGuid();
        await new UserRepository(source).CreateAsync(User.Reconstitute(otherId, "Other", "other-resume@example.test", "hash", true), default);
        var app = new WebApplicationFactory<business::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("BackgroundJobs:Enabled", "false");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = TestJwt.Issuer,
                ["Jwt:Audience"] = TestJwt.Audience,
                ["Jwt:SigningKey"] = TestJwt.SigningKey,
                ["ConnectionStrings:Postgres"] = database.GetConnectionString()
            }));
            if (jobProvider is not null) builder.ConfigureServices(services => services.AddSingleton(jobProvider));
        });
        return new ResumeApiScenario(database, source, app, otherId);
    }

    public static MultipartFormDataContent Upload(byte[] bytes, string contentType = "application/pdf", string fileName = "resume.pdf", string name = "Primary resume")
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(name), "name");
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        content.Add(file, "file", fileName);
        return content;
    }

    public async ValueTask DisposeAsync()
    {
        Anonymous.Dispose();
        Owner.Dispose();
        Other.Dispose();
        await app.DisposeAsync();
        await Source.DisposeAsync();
        await database.DisposeAsync();
    }
}
