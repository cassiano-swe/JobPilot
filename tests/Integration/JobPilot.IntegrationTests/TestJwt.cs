using System.Net.Http.Headers;
using System.Security.Cryptography;
using JobPilot.Domain.Entities;
using JobPilot.Infrastructure.Persistence.Repositories;
using JobPilot.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace JobPilot.IntegrationTests;

internal static class TestJwt
{
    public const string Issuer = "jobpilot-tests";
    public const string Audience = "jobpilot-tests-api";
    public static readonly string SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    public static readonly Guid UserId = Guid.NewGuid();

    public static Task SeedAuthorAsync(NpgsqlDataSource source) => new UserRepository(source).CreateAsync(
        User.Reconstitute(UserId, "Test author", "author@example.test", "synthetic-test-hash", true), default);

    public static HttpClient CreateAuthenticatedClient<T>(this WebApplicationFactory<T> factory) where T : class
    {
        var settings = JwtSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = Issuer, ["Jwt:Audience"] = Audience, ["Jwt:SigningKey"] = SigningKey
            }).Build());
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", new JwtAccessTokenIssuer(settings, TimeProvider.System).Issue(UserId).Value);
        return client;
    }
}
