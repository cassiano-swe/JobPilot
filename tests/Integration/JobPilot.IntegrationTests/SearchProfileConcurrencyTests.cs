using JobPilot.Application.UseCases.Resumes;
using JobPilot.Application.UseCases.SearchProfiles;
using JobPilot.Domain.Entities;
using JobPilot.Infrastructure.Persistence.Repositories;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class SearchProfileConcurrencyTests
{
    [Fact]
    public async Task PreCancelledRead_PropagatesCancellation()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new SearchProfileRepository(source).ListAsync(Guid.NewGuid(), 50, 0, cancellation.Token));
    }

    [Fact]
    public async Task AssociationWinningOwnerLock_IsDeactivatedByWaitingResumeDeletion()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var observer = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(observer);
        var owner = await CreateOwnerAsync(observer, "association-first@example.test");
        var resume = await new ResumeRepository(observer).CreateAsync(owner, new("Resume", "text"), "resume.pdf", default);

        await using var blocker = await observer.OpenConnectionAsync();
        await using var transaction = await blocker.BeginTransactionAsync();
        await LockOwnerAsync(blocker, transaction, owner);
        var profileId = Guid.NewGuid();
        await using (var insert = new NpgsqlCommand("INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active) VALUES (@id, @owner, @resume, ARRAY['Engineer'], TRUE, 70, 30, TRUE)", blocker, transaction))
        {
            insert.Parameters.AddWithValue("id", profileId);
            insert.Parameters.AddWithValue("owner", owner);
            insert.Parameters.AddWithValue("resume", resume.Id);
            Assert.Equal(1, await insert.ExecuteNonQueryAsync());
        }

        var appName = $"cp03-delete-{Guid.NewGuid():N}";
        await using var waitingSource = CreateUnpooledSource(database.GetConnectionString(), appName);
        var deletion = new ResumeRepository(waitingSource).DeleteAsync(owner, resume.Id, 1, default);
        await WaitUntilBlockedAsync(observer, appName, blocker.ProcessID, deletion);
        await transaction.CommitAsync();

        Assert.True(await deletion);
        await using var result = observer.CreateCommand("SELECT version, is_active, deleted_at IS NULL FROM search_profiles WHERE id = @id");
        result.Parameters.AddWithValue("id", profileId);
        await using var reader = await result.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(2, reader.GetInt64(0));
        Assert.False(reader.GetBoolean(1));
        Assert.True(reader.GetBoolean(2));
    }

    [Fact]
    public async Task ResumeDeletionWinningOwnerLock_MakesWaitingAssociationFailWithoutSubstitution()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var observer = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(observer);
        var owner = await CreateOwnerAsync(observer, "deletion-first@example.test");
        var resumes = new ResumeRepository(observer);
        var deletedResume = await resumes.CreateAsync(owner, new("Deleted", "text"), "deleted.pdf", default);
        var defaultResume = await resumes.CreateAsync(owner, new("Default", "text"), "default.pdf", default);
        await resumes.SetDefaultAsync(owner, defaultResume.Id, 1, true, default);

        await using var blocker = await observer.OpenConnectionAsync();
        await using var transaction = await blocker.BeginTransactionAsync();
        await LockOwnerAsync(blocker, transaction, owner);
        await using (var delete = new NpgsqlCommand("UPDATE resumes SET deleted_at = now(), updated_at = now(), version = version + 1 WHERE id = @id AND user_id = @owner AND deleted_at IS NULL", blocker, transaction))
        {
            delete.Parameters.AddWithValue("id", deletedResume.Id);
            delete.Parameters.AddWithValue("owner", owner);
            Assert.Equal(1, await delete.ExecuteNonQueryAsync());
        }

        var appName = $"cp03-create-{Guid.NewGuid():N}";
        await using var waitingSource = CreateUnpooledSource(database.GetConnectionString(), appName);
        var creation = new SearchProfileRepository(waitingSource).CreateAsync(owner, Input(deletedResume.Id), true, default);
        await WaitUntilBlockedAsync(observer, appName, blocker.ProcessID, creation);
        await transaction.CommitAsync();

        Assert.Null(await creation);
        await using var count = observer.CreateCommand("SELECT count(*) FROM search_profiles WHERE user_id = @owner");
        count.Parameters.AddWithValue("owner", owner);
        Assert.Equal(0L, await count.ExecuteScalarAsync());
    }

    [Fact]
    public async Task ResumeDeleteFailure_RollsBackProfileDeactivationAndResumeDeletion()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        var owner = await CreateOwnerAsync(source, "delete-rollback@example.test");
        var resumes = new ResumeRepository(source);
        var resume = await resumes.CreateAsync(owner, new("Resume", "text"), "resume.pdf", default);
        var profiles = new SearchProfileRepository(source);
        var profile = await profiles.CreateAsync(owner, Input(resume.Id), true, default);
        Assert.NotNull(profile);
        await using (var trigger = source.CreateCommand("CREATE FUNCTION reject_resume_delete() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF NEW.deleted_at IS NOT NULL THEN RAISE EXCEPTION 'test rollback'; END IF; RETURN NEW; END $$; CREATE TRIGGER reject_resume_delete AFTER UPDATE ON resumes FOR EACH ROW EXECUTE FUNCTION reject_resume_delete();"))
            await trigger.ExecuteNonQueryAsync();

        await Assert.ThrowsAsync<PostgresException>(() => resumes.DeleteAsync(owner, resume.Id, 1, default));

        var unchangedResume = await resumes.GetAsync(owner, resume.Id, default);
        var unchangedProfile = await profiles.GetAsync(owner, profile.Id, default);
        Assert.NotNull(unchangedResume);
        Assert.Equal(1, unchangedResume.Version);
        Assert.NotNull(unchangedProfile);
        Assert.True(unchangedProfile.IsActive);
        Assert.Equal(1, unchangedProfile.Version);
    }

    [Fact]
    public async Task ConcurrentSameVersionUpdates_OneWinsAndOneConflicts()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        var owner = await CreateOwnerAsync(source, "profile-update@example.test");
        var resume = await new ResumeRepository(source).CreateAsync(owner, new("Resume", "text"), "resume.pdf", default);
        var repository = new SearchProfileRepository(source);
        var profile = await repository.CreateAsync(owner, Input(resume.Id), true, default);
        Assert.NotNull(profile);

        var outcomes = await Task.WhenAll(
            Record.ExceptionAsync(() => repository.UpdateAsync(owner, profile.Id, 1, Input(resume.Id) with { Location = "Brazil" }, default)),
            Record.ExceptionAsync(() => repository.UpdateAsync(owner, profile.Id, 1, Input(resume.Id) with { Location = "Portugal" }, default)));

        Assert.Single(outcomes, outcome => outcome is null);
        Assert.Single(outcomes, outcome => outcome is JobPilot.Application.Exceptions.OptimisticConcurrencyException);
        Assert.Equal(2, (await repository.GetAsync(owner, profile.Id, default))!.Version);
    }

    private static SearchProfileInput Input(Guid resumeId) => new(resumeId, ["Engineer"], ["C#"], null, true, null, null, null, 70, 30);

    private static async Task<Guid> CreateOwnerAsync(NpgsqlDataSource source, string email)
    {
        var owner = Guid.NewGuid();
        await new UserRepository(source).CreateAsync(User.Reconstitute(owner, "Owner", email, "hash", true), default);
        return owner;
    }

    private static async Task LockOwnerAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid owner)
    {
        await using var command = new NpgsqlCommand("SELECT id FROM users WHERE id = @owner FOR UPDATE", connection, transaction);
        command.Parameters.AddWithValue("owner", owner);
        Assert.Equal(owner, (Guid)(await command.ExecuteScalarAsync())!);
    }

    private static NpgsqlDataSource CreateUnpooledSource(string connectionString, string applicationName)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { ApplicationName = applicationName, Pooling = false };
        return NpgsqlDataSource.Create(builder.ConnectionString);
    }

    private static async Task WaitUntilBlockedAsync(NpgsqlDataSource observer, string applicationName, int blockerPid, Task operation)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var command = observer.CreateCommand("SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE application_name = @app AND @blocker = ANY(pg_blocking_pids(pid)))");
        command.Parameters.AddWithValue("app", applicationName);
        command.Parameters.AddWithValue("blocker", blockerPid);
        while (!(bool)(await command.ExecuteScalarAsync(timeout.Token))!)
        {
            if (operation.IsCompleted) await operation;
            await Task.Delay(20, timeout.Token);
        }
    }
}
