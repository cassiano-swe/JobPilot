using JobPilot.Application.UseCases.CandidateProfiles;
using JobPilot.Application.Exceptions;
using JobPilot.Infrastructure.Persistence.Repositories;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class CandidateProfileConcurrencyTests
{
    [Fact]
    public async Task ConcurrentUpdates_WithSameVersion_ExactlyOneSucceeds()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await TestJwt.SeedAuthorAsync(source);
        var repository = new CandidateProfileRepository(source);
        var input = new CandidateProfileInput("Candidate", null, null, null);
        var profile = (await repository.CreateAsync(TestJwt.UserId, input, default))!;

        async Task<bool> Write(string name)
        {
            try { return await repository.UpdateAsync(TestJwt.UserId, profile.Id, profile.Version, input with { FullName = name }, default) is not null; }
            catch (OptimisticConcurrencyException) { return false; }
        }
        var results = await Task.WhenAll(Write("First"), Write("Second"));

        Assert.Single(results, x => x);
        var current = await repository.GetAsync(TestJwt.UserId, default);
        Assert.Equal(2, current!.Version);
        Assert.Contains(current.FullName, new[] { "First", "Second" });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateAndDelete_OrderedWrites_RespectVersionAndHistory(bool updateFirst)
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await TestJwt.SeedAuthorAsync(source);
        var repository = new CandidateProfileRepository(source);
        var input = new CandidateProfileInput("Candidate", null, null, null);
        var profile = (await repository.CreateAsync(TestJwt.UserId, input, default))!;

        if (updateFirst)
        {
            var updated = await repository.UpdateAsync(TestJwt.UserId, profile.Id, 1, input with { FullName = "Updated" }, default);
            Assert.Equal(2, updated!.Version);
            await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => repository.DeleteAsync(TestJwt.UserId, profile.Id, 1, default));
            Assert.True(await repository.DeleteAsync(TestJwt.UserId, profile.Id, 2, default));
        }
        else
        {
            Assert.True(await repository.DeleteAsync(TestJwt.UserId, profile.Id, 1, default));
            Assert.Null(await repository.UpdateAsync(TestJwt.UserId, profile.Id, 1, input, default));
        }
        Assert.False(await repository.DeleteAsync(TestJwt.UserId, profile.Id, 1, default));
        var replacement = (await repository.CreateAsync(TestJwt.UserId, input, default))!;
        Assert.NotEqual(profile.Id, replacement.Id);
        Assert.Null(await repository.UpdateAsync(TestJwt.UserId, profile.Id, 1, input, default));
        Assert.False(await repository.DeleteAsync(Guid.NewGuid(), replacement.Id, 1, default));
        Assert.Null(await repository.UpdateAsync(Guid.NewGuid(), replacement.Id, 1, input with { FullName = "Unauthorized" }, default));
        Assert.Equal(1, (await repository.GetAsync(TestJwt.UserId, default))!.Version);
        await using var command = source.CreateCommand("SELECT count(*) FILTER (WHERE deleted_at IS NULL), count(*) FILTER (WHERE deleted_at IS NOT NULL), max(version) FILTER (WHERE deleted_at IS NOT NULL) FROM candidate_profiles WHERE user_id = @owner");
        command.Parameters.AddWithValue("owner", TestJwt.UserId);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(1, reader.GetInt64(0));
        Assert.Equal(1, reader.GetInt64(1));
        Assert.Equal(updateFirst ? 3 : 2, reader.GetInt64(2));
    }

    [Fact]
    public async Task Write_CancelledToken_DoesNotModifyRow()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await TestJwt.SeedAuthorAsync(source);
        var repository = new CandidateProfileRepository(source);
        var input = new CandidateProfileInput("Candidate", null, null, null);
        var profile = (await repository.CreateAsync(TestJwt.UserId, input, default))!;
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.UpdateAsync(TestJwt.UserId, profile.Id, profile.Version, input, cancellation.Token));
        Assert.Equal(1, (await repository.GetAsync(TestJwt.UserId, default))!.Version);
    }
}
