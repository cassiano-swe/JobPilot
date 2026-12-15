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

    [Fact]
    public async Task ConcurrentDefaultSelections_SerializeAndIncrementEveryChangedAggregate()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        var owner = Guid.NewGuid();
        await new UserRepository(source).CreateAsync(User.Reconstitute(owner, "Owner", "resume-default-concurrency@example.test", "hash", true), default);
        var repository = new ResumeRepository(source);
        var first = await repository.CreateAsync(owner, new("First", "first"), "first.pdf", default);
        var second = await repository.CreateAsync(owner, new("Second", "second"), "second.pdf", default);

        var outcomes = await Task.WhenAll(
            Record.ExceptionAsync(() => repository.SetDefaultAsync(owner, first.Id, 1, true, default)),
            Record.ExceptionAsync(() => repository.SetDefaultAsync(owner, second.Id, 1, true, default)));

        Assert.All(outcomes, Assert.Null);
        await using var command = source.CreateCommand("SELECT id, version, is_default FROM resumes WHERE user_id = @owner ORDER BY id");
        command.Parameters.AddWithValue("owner", owner);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<(Guid Id, long Version, bool IsDefault)>();
        while (await reader.ReadAsync()) rows.Add((reader.GetGuid(0), reader.GetInt64(1), reader.GetBoolean(2)));
        Assert.Single(rows, row => row.IsDefault);
        Assert.Equal([2L, 3L], rows.Select(row => row.Version).Order().ToArray());
    }

    [Fact]
    public async Task ConcurrentSelectionOfSameTarget_OneWinsAndOneConflicts()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        var owner = Guid.NewGuid();
        await new UserRepository(source).CreateAsync(User.Reconstitute(owner, "Owner", "resume-default-stale@example.test", "hash", true), default);
        var repository = new ResumeRepository(source);
        var resume = await repository.CreateAsync(owner, new("Resume", "text"), "resume.pdf", default);

        var outcomes = await Task.WhenAll(
            Record.ExceptionAsync(() => repository.SetDefaultAsync(owner, resume.Id, 1, true, default)),
            Record.ExceptionAsync(() => repository.SetDefaultAsync(owner, resume.Id, 1, true, default)));

        Assert.Single(outcomes, outcome => outcome is null);
        Assert.Single(outcomes, outcome => outcome is OptimisticConcurrencyException);
    }

    [Fact]
    public async Task RevisionInsertFailure_RollsBackParentAndHistory()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        var owner = Guid.NewGuid();
        await new UserRepository(source).CreateAsync(User.Reconstitute(owner, "Owner", "resume-revision-rollback@example.test", "hash", true), default);
        var repository = new ResumeRepository(source);
        var resume = await repository.CreateAsync(owner, new("Original", "original"), "resume.pdf", default);
        await using (var trigger = source.CreateCommand("CREATE FUNCTION reject_resume_revision() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'test rollback'; END $$; CREATE TRIGGER reject_resume_revision AFTER INSERT ON resume_versions FOR EACH ROW EXECUTE FUNCTION reject_resume_revision();"))
            await trigger.ExecuteNonQueryAsync();

        await Assert.ThrowsAsync<PostgresException>(() => repository.UpdateAsync(owner, resume.Id, 1, new("Changed", "changed"), default));

        var unchanged = await repository.GetAsync(owner, resume.Id, default);
        Assert.NotNull(unchanged);
        Assert.Equal("Original", unchanged.Name);
        Assert.Equal("original", unchanged.Text);
        Assert.Equal(1, unchanged.Version);
        Assert.Equal(1, unchanged.CurrentRevisionNumber);
        await using var count = source.CreateCommand("SELECT count(*) FROM resume_versions WHERE resume_id = @id");
        count.Parameters.AddWithValue("id", resume.Id);
        Assert.Equal(1L, await count.ExecuteScalarAsync());
    }

    [Fact]
    public async Task WaitingUpdate_ReadsLatestRevisionAfterParentLockIsReleased()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var observer = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(observer);
        var owner = Guid.NewGuid();
        await new UserRepository(observer).CreateAsync(User.Reconstitute(owner, "Owner", "resume-waiting-revision@example.test", "hash", true), default);
        var appName = $"resume-wait-{Guid.NewGuid():N}";
        var builder = new NpgsqlConnectionStringBuilder(database.GetConnectionString()) { ApplicationName = appName, Pooling = false };
        await using var source = NpgsqlDataSource.Create(builder.ConnectionString);
        var repository = new ResumeRepository(source);
        var resume = await repository.CreateAsync(owner, new("Initial", "initial"), "resume.pdf", default);

        await using var blocker = await observer.OpenConnectionAsync();
        await using var transaction = await blocker.BeginTransactionAsync();
        await using (var parent = new NpgsqlCommand("UPDATE resumes SET name = 'First', version = 2, updated_at = now() WHERE id = @id", blocker, transaction))
        {
            parent.Parameters.AddWithValue("id", resume.Id);
            Assert.Equal(1, await parent.ExecuteNonQueryAsync());
        }
        await using (var revision = new NpgsqlCommand("INSERT INTO resume_versions (id, resume_id, version_number, extracted_text, source_file_name) VALUES (@revision, @id, 2, 'first', 'resume.pdf')", blocker, transaction))
        {
            revision.Parameters.AddWithValue("revision", Guid.NewGuid());
            revision.Parameters.AddWithValue("id", resume.Id);
            Assert.Equal(1, await revision.ExecuteNonQueryAsync());
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var waitingUpdate = repository.UpdateAsync(owner, resume.Id, 2, new("Second", "second"), timeout.Token);
        await using var waiting = observer.CreateCommand("SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE application_name = @app AND @blocker = ANY(pg_blocking_pids(pid)))");
        waiting.Parameters.AddWithValue("app", appName);
        waiting.Parameters.AddWithValue("blocker", blocker.ProcessID);
        while (!(bool)(await waiting.ExecuteScalarAsync(timeout.Token))!)
        {
            if (waitingUpdate.IsCompleted) await waitingUpdate;
            await Task.Delay(20, timeout.Token);
        }

        await transaction.CommitAsync(timeout.Token);
        var updated = await waitingUpdate.WaitAsync(timeout.Token);

        Assert.NotNull(updated);
        Assert.Equal(3, updated.Version);
        Assert.Equal(3, updated.CurrentRevisionNumber);
        Assert.Equal("Second", updated.Name);
        Assert.Equal("second", updated.Text);
        await using var history = observer.CreateCommand("SELECT array_agg(version_number ORDER BY version_number), array_agg(extracted_text ORDER BY version_number) FROM resume_versions WHERE resume_id = @id");
        history.Parameters.AddWithValue("id", resume.Id);
        await using var reader = await history.ExecuteReaderAsync(timeout.Token);
        Assert.True(await reader.ReadAsync(timeout.Token));
        Assert.Equal([1L, 2L, 3L], reader.GetFieldValue<long[]>(0));
        Assert.Equal(["initial", "first", "second"], reader.GetFieldValue<string[]>(1));
    }
}
