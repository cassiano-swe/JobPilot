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
    public async Task Migration008_UpgradesPreviousSchemaAndRestrictsPhysicalCascades()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyThroughAsync(source, "007_candidate_profile_version.sql");
        await using (var apply = source.CreateCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", "008_create_resumes.sql"))))
            await apply.ExecuteNonQueryAsync();

        var owner = Guid.NewGuid();
        await new UserRepository(source).CreateAsync(User.Reconstitute(owner, "Owner", "resume-migration@example.test", "hash", true), default);
        var resume = await new ResumeRepository(source).CreateAsync(owner, new ResumeInput("Resume", "text"), "resume.pdf", default);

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
