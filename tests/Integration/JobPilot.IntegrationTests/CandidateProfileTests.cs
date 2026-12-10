extern alias business;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using JobPilot.Domain.Entities;
using JobPilot.Infrastructure.Persistence.Repositories;
using JobPilot.Infrastructure.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class CandidateProfileTests
{
    [Fact]
    public async Task CrudEnforcesValidationUniquenessAndOwnership()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await TestJwt.SeedAuthorAsync(source);
        var otherId = Guid.NewGuid();
        await new UserRepository(source).CreateAsync(User.Reconstitute(otherId, "Other", "other@example.test", "hash", true), default);
        await using var app = new WebApplicationFactory<business::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = TestJwt.Issuer, ["Jwt:Audience"] = TestJwt.Audience, ["Jwt:SigningKey"] = TestJwt.SigningKey,
                ["ConnectionStrings:Postgres"] = database.GetConnectionString()
            }));
        });
        using var anonymous = app.CreateClient();
        using var owner = app.CreateAuthenticatedClient();
        using var other = app.CreateClient();
        var settings = JwtSettings.Load(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Issuer"] = TestJwt.Issuer, ["Jwt:Audience"] = TestJwt.Audience, ["Jwt:SigningKey"] = TestJwt.SigningKey }).Build());
        other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtAccessTokenIssuer(settings, TimeProvider.System).Issue(otherId).Value);
        const string path = "/api/candidate-profile";
        var valid = new { fullName = "Candidate", headline = "Engineer", location = "Remote", summary = "Experience" };
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
        var missing = await owner.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using (var missingJson = JsonDocument.Parse(await missing.Content.ReadAsStringAsync()))
        {
            Assert.Equal("RESOURCE_NOT_FOUND", missingJson.RootElement.GetProperty("errorCode").GetString());
            Assert.False(string.IsNullOrEmpty(missingJson.RootElement.GetProperty("traceId").GetString()));
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(path, new { fullName = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(path, new { fullName = new string('x', 201) })).StatusCode);
        var created = await owner.PostAsJsonAsync(path, valid);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = createdJson.RootElement.GetProperty("id").GetString();
        Assert.Equal("1", createdJson.RootElement.GetProperty("version").GetString());
        var update = new { id, version = "1", fullName = "Updated" };
        var delete = $"{path}?id={id}&version=1";
        var duplicate = await owner.PostAsJsonAsync(path, valid);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using (var duplicateJson = JsonDocument.Parse(await duplicate.Content.ReadAsStringAsync()))
        {
            Assert.Equal("CANDIDATE_PROFILE_ALREADY_EXISTS", duplicateJson.RootElement.GetProperty("errorCode").GetString());
            Assert.False(string.IsNullOrEmpty(duplicateJson.RootElement.GetProperty("traceId").GetString()));
        }
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync(path, update)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync(delete)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(path, new { id = Guid.Empty, version = "1", fullName = "Candidate" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(path, new { id, version = "9223372036854775808", fullName = "Candidate" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.DeleteAsync($"{path}?id={id}&version=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.DeleteAsync($"{path}?id=invalid&version=1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync(delete)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(path, valid)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.DeleteAsync(path)).StatusCode);
        var updated = await owner.PutAsJsonAsync(path, update);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var updatedJson = JsonDocument.Parse(await updated.Content.ReadAsStringAsync());
        Assert.Equal("2", updatedJson.RootElement.GetProperty("version").GetString());
        var stale = await owner.PutAsJsonAsync(path, update);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var conflict = JsonDocument.Parse(await stale.Content.ReadAsStringAsync());
        Assert.Equal("CONCURRENCY_CONFLICT", conflict.RootElement.GetProperty("errorCode").GetString());
        Assert.Equal("Concurrency conflict", conflict.RootElement.GetProperty("title").GetString());
        Assert.Equal("The resource has been modified by another operation. Refresh the resource and try again.", conflict.RootElement.GetProperty("detail").GetString());
        Assert.False(string.IsNullOrEmpty(conflict.RootElement.GetProperty("traceId").GetString()));
        Assert.Equal(HttpStatusCode.Conflict, (await owner.DeleteAsync(delete)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"{path}?id={id}&version=2")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync($"{path}?id={id}&version=2")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await owner.PostAsJsonAsync(path, valid)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PutAsJsonAsync(path, update)).StatusCode);
    }
}
