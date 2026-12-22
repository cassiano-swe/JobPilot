extern alias business;
extern alias identity;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using JobPilot.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class AuthenticationTests
{
    private const string DemoEmail = "demo@superapp.example";
    private const string DemoPassword = "SuperApp@2026!";
    private const string LoginPath = "/api/auth/login";

    [Fact]
    public async Task DemoLoginAuthenticatesAcrossHosts()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        var repository = new UserRepository(source);
        var seed = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "seeds", "001_create_demo_user.sql"));
        await using var seedCommand = source.CreateCommand(seed);
        await seedCommand.ExecuteNonQueryAsync();
        var before = await repository.GetByEmailAsync(DemoEmail, default);
        Assert.NotNull(before);
        await seedCommand.ExecuteNonQueryAsync();
        var after = await repository.GetByEmailAsync(DemoEmail, default);
        Assert.NotNull(after);
        Assert.Equal((before.Id, before.Name, before.Email, before.Active), (after.Id, after.Name, after.Email, after.Active));
        Assert.True(before.PasswordHash == after.PasswordHash);
        await using var count = source.CreateCommand("SELECT count(*) FROM users WHERE email = 'demo@superapp.example'");
        Assert.Equal(1L, await count.ExecuteScalarAsync());

        using var logs = new TestLogProvider();
        await using var identityApp = Factory<identity::Program>(database.GetConnectionString(), logs);
        await using var businessApp = Factory<business::Program>(database.GetConnectionString(), logs);
        using var identityClient = identityApp.CreateClient();
        using var businessClient = businessApp.CreateClient();
        using var login = await identityClient.PostAsJsonAsync(LoginPath, new { email = " DEMO@SUPERAPP.EXAMPLE ", password = DemoPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True(login.Headers.CacheControl?.NoStore);
        var loginBody = await login.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { "accessToken", "expiresIn", "tokenType" }, loginBody.EnumerateObject().Select(field => field.Name).Order());
        Assert.Equal("Bearer", loginBody.GetProperty("tokenType").GetString());
        Assert.Equal(1800, loginBody.GetProperty("expiresIn").GetInt32());
        var token = loginBody.GetProperty("accessToken").GetString()!;
        Assert.Equal(before.Id.ToString(), new JsonWebTokenHandler().ReadJsonWebToken(token).Subject);
        businessClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var failures = new[]
        {
            await AuthenticationFailure(identityClient, DemoEmail, "incorrect"),
            await AuthenticationFailure(identityClient, "missing@example.com", DemoPassword)
        };
        await using var deactivate = source.CreateCommand("""
            UPDATE users SET name = 'Test account', active = FALSE WHERE email = 'demo@superapp.example';
            """);
        await deactivate.ExecuteNonQueryAsync();
        await seedCommand.ExecuteNonQueryAsync();
        var preserved = await repository.GetByEmailAsync(DemoEmail, default);
        Assert.NotNull(preserved);
        Assert.False(preserved.Active);
        Assert.Equal("Test account", preserved.Name);
        Assert.Equal(before.Id, preserved.Id);
        Assert.True(before.PasswordHash == preserved.PasswordHash);
        var inactiveFailure = await AuthenticationFailure(identityClient, DemoEmail, DemoPassword);
        Assert.All(failures, failure => Assert.Equal(inactiveFailure, failure));
        using var invalid = await identityClient.PostAsJsonAsync(LoginPath, new { email = "invalid-sensitive-email", password = "" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.DoesNotContain("invalid-sensitive-email", await invalid.Content.ReadAsStringAsync());

        var logged = string.Join("\n", logs.Entries.SelectMany(entry => entry.Values));
        Assert.False(logged.Contains(DemoPassword, StringComparison.Ordinal));
        Assert.False(logged.Contains(token, StringComparison.Ordinal));
        Assert.False(logged.Contains(before.PasswordHash, StringComparison.Ordinal));
    }

    [Fact]
    public async Task SwaggerAndHealthExposeOnlyIntendedAnonymousOperations()
    {
        await using var identityApp = Factory<identity::Program>();
        await using var webApp = Factory<business::Program>();
        using var identityClient = identityApp.CreateClient();
        using var webClient = webApp.CreateClient();
        foreach (var client in new[] { identityClient, webClient })
        {
            using var health = await client.GetAsync("/health");
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
            var swagger = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
            var bearer = swagger.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
            Assert.Equal("bearer", bearer.GetProperty("scheme").GetString());
            var paths = swagger.GetProperty("paths");
            Assert.False(paths.GetProperty("/health").GetProperty("get").TryGetProperty("security", out _));
            if (ReferenceEquals(client, identityClient))
            {
                var login = paths.GetProperty(LoginPath).GetProperty("post");
                Assert.False(login.TryGetProperty("security", out _));
                Assert.Equal(new[] { "200", "400", "401", "500" }, login.GetProperty("responses").EnumerateObject().Select(x => x.Name).Order());
            }
        }
    }

    private static WebApplicationFactory<T> Factory<T>(string? connection = null, ILoggerProvider? logs = null) where T : class =>
        new WebApplicationFactory<T>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("BackgroundJobs:Enabled", "false");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = TestJwt.Issuer, ["Jwt:Audience"] = TestJwt.Audience, ["Jwt:SigningKey"] = TestJwt.SigningKey,
                ["Jwt:AccessTokenLifetimeSeconds"] = "1800",
                ["ConnectionStrings:Postgres"] = connection ?? "Host=localhost;Database=unused;Username=unused"
            }));
            if (logs is not null)
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
        });

    private static async Task<(string?, string?, string?)> AuthenticationFailure(HttpClient client, string email, string password)
    {
        using var response = await client.PostAsJsonAsync(LoginPath, new { email, password });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(problem.TryGetProperty("accessToken", out _));
        Assert.False(problem.GetRawText().Contains(password, StringComparison.Ordinal));
        Assert.False(problem.GetRawText().Contains(email, StringComparison.Ordinal));
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
        return (problem.GetProperty("type").GetString(), problem.GetProperty("title").GetString(), problem.GetProperty("detail").GetString());
    }


}
