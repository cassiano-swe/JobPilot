using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.Resumes;
using JobPilot.Application.UseCases.Resumes.Delete;
using JobPilot.Application.UseCases.Resumes.Update;
using JobPilot.Domain.Entities;
using JobPilot.Infrastructure.Persistence.Repositories;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class ResumeConcurrencyTests
{
    [Fact]
    public async Task ConcurrentSameVersionUpdates_OneWinsAndOneConflictsWithoutLosingHistory()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        var owner = Guid.NewGuid();
        await new UserRepository(source).CreateAsync(User.Reconstitute(owner, "Owner", "resume-concurrency@example.test", "hash", true), default);
        var repository = new ResumeRepository(source);
        var resume = await repository.CreateAsync(owner, new("Resume", "initial"), "resume.pdf", default);

        var first = Record.ExceptionAsync(() => repository.UpdateAsync(owner, resume.Id, 1, new ResumeInput("First", "first"), default));
        var second = Record.ExceptionAsync(() => repository.UpdateAsync(owner, resume.Id, 1, new ResumeInput("Second", "second"), default));
        var outcomes = await Task.WhenAll(first, second);

        Assert.Single(outcomes, outcome => outcome is null);
        Assert.Single(outcomes, outcome => outcome is OptimisticConcurrencyException);
        var current = await repository.GetAsync(owner, resume.Id, default);
        Assert.NotNull(current);
        Assert.Equal(2, current.Version);
        await using var count = source.CreateCommand("SELECT count(*) FROM resume_versions WHERE resume_id = @id");
        count.Parameters.AddWithValue("id", resume.Id);
        Assert.Equal(2L, await count.ExecuteScalarAsync());
    }

    [Fact]
    public async Task PreCancelledRead_PropagatesCancellation()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ResumeRepository(source).ListAsync(Guid.NewGuid(), 50, 0, cancellation.Token));
    }

    [Fact]
    public async Task ConcurrentUpdateAndDelete_OneWinsAndTheOtherIsSafelyClassified()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        var owner = Guid.NewGuid();
        await new UserRepository(source).CreateAsync(User.Reconstitute(owner, "Owner", "resume-update-delete@example.test", "hash", true), default);
        var repository = new ResumeRepository(source);
        var resume = await repository.CreateAsync(owner, new("Resume", "initial"), "resume.pdf", default);
        var updateHandler = new UpdateResumeHandler(repository, new ResumeValidator());
        var deleteHandler = new DeleteResumeHandler(repository);

        var update = Record.ExceptionAsync(() => updateHandler.HandleAsync(owner, resume.Id, 1, new("Updated", "updated"), default));
        var delete = Record.ExceptionAsync(() => deleteHandler.HandleAsync(owner, resume.Id, 1, default));
        var outcomes = await Task.WhenAll(update, delete);

        Assert.Single(outcomes, outcome => outcome is null);
        Assert.Single(outcomes, outcome => outcome is OptimisticConcurrencyException or ResourceNotFoundException);
        var active = await repository.GetAsync(owner, resume.Id, default);
        await using var history = source.CreateCommand("SELECT version, deleted_at IS NOT NULL, (SELECT count(*) FROM resume_versions WHERE resume_id = @id) FROM resumes WHERE id = @id");
        history.Parameters.AddWithValue("id", resume.Id);
        await using var reader = await history.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(2, reader.GetInt64(0));
        Assert.Equal(active is null, reader.GetBoolean(1));
        Assert.Equal(active is null ? 1 : 2, reader.GetInt64(2));
    }
}
