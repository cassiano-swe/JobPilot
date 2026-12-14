using JobPilot.Application.UseCases.Resumes;
using JobPilot.Domain.Entities;
using JobPilot.Infrastructure.Persistence.Repositories;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class ResumeMigrationTests
{
    [Fact]
    public async Task Migrations008And009_UpgradePreviousSchemaAndRestrictDefaultsAndCascades()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyThroughAsync(source, "007_candidate_profile_version.sql");
        await using (var apply = source.CreateCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", "008_create_resumes.sql"))))
            await apply.ExecuteNonQueryAsync();

        var owner = Guid.NewGuid();
        await new UserRepository(source).CreateAsync(User.Reconstitute(owner, "Owner", "resume-migration@example.test", "hash", true), default);
        await using (var existingResume = source.CreateCommand("INSERT INTO resumes (id, user_id, name) VALUES (@id, @owner, 'Existing'); INSERT INTO resume_versions (id, resume_id, version_number, extracted_text) VALUES (gen_random_uuid(), @id, 1, 'existing text')"))
        {
            existingResume.Parameters.AddWithValue("id", Guid.NewGuid());
            existingResume.Parameters.AddWithValue("owner", owner);
            await existingResume.ExecuteNonQueryAsync();
        }
        await using (var apply = source.CreateCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", "009_resume_default.sql"))))
            await apply.ExecuteNonQueryAsync();
        await using (var migrated = source.CreateCommand("SELECT bool_and(NOT is_default) FROM resumes"))
            Assert.True((bool)(await migrated.ExecuteScalarAsync())!);

        var repository = new ResumeRepository(source);
        var resume = await repository.CreateAsync(owner, new ResumeInput("Resume", "text"), "resume.pdf", default);
        var second = await repository.CreateAsync(owner, new ResumeInput("Second", "second"), "second.pdf", default);
        await repository.SetDefaultAsync(owner, resume.Id, 1, true, default);
        await using var duplicateDefault = source.CreateCommand("UPDATE resumes SET is_default = TRUE WHERE id = @id");
        duplicateDefault.Parameters.AddWithValue("id", second.Id);
        var uniqueness = await Assert.ThrowsAsync<PostgresException>(() => duplicateDefault.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, uniqueness.SqlState);

        await using var deleteUser = source.CreateCommand("DELETE FROM users WHERE id = @id");
        deleteUser.Parameters.AddWithValue("id", owner);
        var userRestriction = await Assert.ThrowsAsync<PostgresException>(() => deleteUser.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, userRestriction.SqlState);

        await using var deleteResume = source.CreateCommand("DELETE FROM resumes WHERE id = @id");
        deleteResume.Parameters.AddWithValue("id", resume.Id);
        var historyRestriction = await Assert.ThrowsAsync<PostgresException>(() => deleteResume.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, historyRestriction.SqlState);

        await using var invalidVersion = source.CreateCommand("UPDATE resumes SET version = 0 WHERE id = @id");
        invalidVersion.Parameters.AddWithValue("id", resume.Id);
        var check = await Assert.ThrowsAsync<PostgresException>(() => invalidVersion.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, check.SqlState);
    }
}
