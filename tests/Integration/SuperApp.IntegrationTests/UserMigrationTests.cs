using Npgsql;
using NpgsqlTypes;
using Testcontainers.PostgreSql;
using Xunit;

namespace SuperApp.IntegrationTests;

public class UserMigrationTests
{
    [Fact]
    public async Task CreatesUsersWithExpectedConstraints()
    {
        await using var database = new PostgreSqlBuilder().WithImage("postgres:17").Build();
        await database.StartAsync();
        await using var source = NpgsqlDataSource.Create(database.GetConnectionString());
        await DatabaseMigrations.ApplyAllAsync(source);
        await using var count = source.CreateCommand("SELECT count(*) FROM users");
        Assert.Equal(0L, await count.ExecuteScalarAsync());
        await using var insert = source.CreateCommand("""
            INSERT INTO users (id, name, email, password_hash)
            VALUES (gen_random_uuid(), 'Example', 'user@example.com', 'synthetic-hash')
            RETURNING active;
            """);
        Assert.Equal(true, await insert.ExecuteScalarAsync());

        await AssertConstraintAsync(source, "name", null, PostgresErrorCodes.NotNullViolation);
        await AssertConstraintAsync(source, "email", null, PostgresErrorCodes.NotNullViolation);
        await AssertConstraintAsync(source, "password_hash", null, PostgresErrorCodes.NotNullViolation);
        await AssertConstraintAsync(source, "name", " ", PostgresErrorCodes.CheckViolation);
        await AssertConstraintAsync(source, "email", " ", PostgresErrorCodes.CheckViolation);
        await AssertConstraintAsync(source, "password_hash", " ", PostgresErrorCodes.CheckViolation);
        foreach (var (sql, column) in new[] { ("UPDATE users SET active = NULL", "active"), ("UPDATE users SET id = NULL", "id") })
        {
            await using var command = source.CreateCommand(sql);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.NotNullViolation, error.SqlState);
            Assert.Equal(column, error.ColumnName);
        }
    }

    private static async Task AssertConstraintAsync(NpgsqlDataSource source, string column, string? value, string sqlState)
    {
        await using var command = source.CreateCommand("""
            INSERT INTO users (id, name, email, password_hash) VALUES (gen_random_uuid(), @name, @email, @password_hash);
            """);
        command.Parameters.AddWithValue("name", NpgsqlDbType.Varchar, column == "name" ? (object?)value ?? DBNull.Value : "Example");
        command.Parameters.AddWithValue("email", NpgsqlDbType.Varchar, column == "email" ? (object?)value ?? DBNull.Value : "other@example.com");
        command.Parameters.AddWithValue("password_hash", NpgsqlDbType.Text, column == "password_hash" ? (object?)value ?? DBNull.Value : "synthetic-hash");
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(sqlState, error.SqlState);
        if (value is null)
            Assert.Equal(column, error.ColumnName);
        else
            Assert.Equal($"ck_users_{column}", error.ConstraintName);
    }
}
