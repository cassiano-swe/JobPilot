using JobPilot.Application.UseCases.Resumes;
using JobPilot.Domain.Entities;
using JobPilot.Infrastructure.Persistence.Repositories;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class SearchProfileMigrationTests
{
    [Fact]
    public async Task Migration010_UpgradesPreviousSchemaAndEnforcesOwnershipChecksAndRestrictions()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyThroughAsync(source, "009_resume_default.sql");

        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var users = new UserRepository(source);
        await users.CreateAsync(User.Reconstitute(owner, "Owner", "search-migration@example.test", "hash", true), default);
        await users.CreateAsync(User.Reconstitute(other, "Other", "search-migration-other@example.test", "hash", true), default);
        var resume = await new ResumeRepository(source).CreateAsync(owner, new ResumeInput("Resume", "text"), "resume.pdf", default);

        await using (var apply = source.CreateCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", "010_create_search_profiles.sql"))))
            await apply.ExecuteNonQueryAsync();

        await using var wrongOwner = source.CreateCommand("INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active) VALUES (gen_random_uuid(), @other, @resume, ARRAY['Engineer'], TRUE, 70, 30, TRUE)");
        wrongOwner.Parameters.AddWithValue("other", other);
        wrongOwner.Parameters.AddWithValue("resume", resume.Id);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, (await Assert.ThrowsAsync<PostgresException>(() => wrongOwner.ExecuteNonQueryAsync())).SqlState);

        await using var invalidRange = source.CreateCommand("INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active) VALUES (gen_random_uuid(), @owner, @resume, ARRAY['Engineer'], TRUE, 101, 0, TRUE)");
        invalidRange.Parameters.AddWithValue("owner", owner);
        invalidRange.Parameters.AddWithValue("resume", resume.Id);
        Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => invalidRange.ExecuteNonQueryAsync())).SqlState);

        var profileId = Guid.NewGuid();
        await using (var insert = source.CreateCommand("INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active) VALUES (@id, @owner, @resume, ARRAY['Engineer'], TRUE, 70, 30, TRUE)"))
        {
            insert.Parameters.AddWithValue("id", profileId);
            insert.Parameters.AddWithValue("owner", owner);
            insert.Parameters.AddWithValue("resume", resume.Id);
            await insert.ExecuteNonQueryAsync();
        }
        await using var deleteResume = source.CreateCommand("DELETE FROM resumes WHERE id = @resume");
        deleteResume.Parameters.AddWithValue("resume", resume.Id);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, (await Assert.ThrowsAsync<PostgresException>(() => deleteResume.ExecuteNonQueryAsync())).SqlState);
        await using var deleteOwner = source.CreateCommand("DELETE FROM users WHERE id = @owner");
        deleteOwner.Parameters.AddWithValue("owner", owner);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, (await Assert.ThrowsAsync<PostgresException>(() => deleteOwner.ExecuteNonQueryAsync())).SqlState);
    }
}
