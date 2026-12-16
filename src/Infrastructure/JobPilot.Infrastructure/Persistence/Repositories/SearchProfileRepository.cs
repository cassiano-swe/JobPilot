using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.SearchProfiles;
using Npgsql;
using NpgsqlTypes;

namespace JobPilot.Infrastructure.Persistence.Repositories;

public sealed class SearchProfileRepository(NpgsqlDataSource source) : ISearchProfileRepository
{
    private const string Columns = "id, version, resume_id, target_titles, required_skills, location, remote_only, minimum_salary, salary_currency, salary_period, minimum_score, maximum_age_days, is_active, created_at, updated_at";

    public async Task<IReadOnlyList<SearchProfile>> ListAsync(Guid owner, int limit, int offset, CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand($"SELECT {Columns} FROM search_profiles WHERE user_id = @owner AND deleted_at IS NULL ORDER BY updated_at DESC, id LIMIT @limit OFFSET @offset");
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        command.Parameters.AddWithValue("limit", NpgsqlDbType.Integer, limit);
        command.Parameters.AddWithValue("offset", NpgsqlDbType.Integer, offset);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var profiles = new List<SearchProfile>();
        while (await reader.ReadAsync(cancellationToken)) profiles.Add(Read(reader));
        return profiles;
    }

    public async Task<SearchProfile?> GetAsync(Guid owner, Guid id, CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand($"SELECT {Columns} FROM search_profiles WHERE user_id = @owner AND id = @id AND deleted_at IS NULL");
        AddIdentity(command, owner, id);
        return await ReadSingleAsync(command, cancellationToken);
    }

    public async Task<SearchProfile?> CreateAsync(Guid owner, SearchProfileInput input, bool isActive, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await LockOwnerAsync(connection, transaction, owner, cancellationToken) ||
            !await LockActiveResumeAsync(connection, transaction, owner, input.ResumeId, cancellationToken))
            return null;

        const string sql = """
            INSERT INTO search_profiles
                (id, user_id, resume_id, target_titles, required_skills, location, remote_only,
                 minimum_salary, salary_currency, salary_period, minimum_score, maximum_age_days, is_active)
            VALUES
                (@id, @owner, @resume, @titles, @skills, @location, @remote,
                 @salary, @currency, @period, @score, @age, @active)
            """;
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            AddIdentity(command, owner, id);
            AddInput(command, input);
            command.Parameters.AddWithValue("active", NpgsqlDbType.Boolean, isActive);
            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("Search profile was not created.");
        }
        var created = await ReadCurrentAsync(connection, transaction, owner, id, cancellationToken)
            ?? throw new InvalidOperationException("Created search profile could not be read.");
        await transaction.CommitAsync(cancellationToken);
        return created;
    }

    public async Task<SearchProfile?> UpdateAsync(Guid owner, Guid id, long version, SearchProfileInput input, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await LockOwnerAsync(connection, transaction, owner, cancellationToken)) return null;
        var current = await LockProfileAsync(connection, transaction, owner, id, cancellationToken);
        if (current is null) return null;
        ValidateVersion(current.Value.Version, version);
        if ((input.ResumeId != current.Value.ResumeId || current.Value.IsActive) &&
            !await LockActiveResumeAsync(connection, transaction, owner, input.ResumeId, cancellationToken))
            return null;

        const string sql = """
            UPDATE search_profiles
            SET resume_id = @resume, target_titles = @titles, required_skills = @skills,
                location = @location, remote_only = @remote, minimum_salary = @salary,
                salary_currency = @currency, salary_period = @period, minimum_score = @score,
                maximum_age_days = @age, updated_at = now(), version = version + 1
            WHERE user_id = @owner AND id = @id AND version = @version AND deleted_at IS NULL
            """;
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            AddWriteIdentity(command, owner, id, version);
            AddInput(command, input);
            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("Locked search profile was not updated.");
        }
        var updated = await ReadCurrentAsync(connection, transaction, owner, id, cancellationToken)
            ?? throw new InvalidOperationException("Updated search profile could not be read.");
        await transaction.CommitAsync(cancellationToken);
        return updated;
    }

    public async Task<SearchProfile?> SetActiveAsync(Guid owner, Guid id, long version, bool isActive, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await LockOwnerAsync(connection, transaction, owner, cancellationToken)) return null;
        var current = await LockProfileAsync(connection, transaction, owner, id, cancellationToken);
        if (current is null) return null;
        ValidateVersion(current.Value.Version, version);
        if (isActive && !await LockActiveResumeAsync(connection, transaction, owner, current.Value.ResumeId, cancellationToken))
            return null;

        if (current.Value.IsActive != isActive)
        {
            await using var update = new NpgsqlCommand("UPDATE search_profiles SET is_active = @active, updated_at = now(), version = version + 1 WHERE user_id = @owner AND id = @id AND version = @version AND deleted_at IS NULL", connection, transaction);
            AddWriteIdentity(update, owner, id, version);
            update.Parameters.AddWithValue("active", NpgsqlDbType.Boolean, isActive);
            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("Locked search profile active state was not updated.");
        }

        var updated = await ReadCurrentAsync(connection, transaction, owner, id, cancellationToken)
            ?? throw new InvalidOperationException("Search profile active state could not be read.");
        await transaction.CommitAsync(cancellationToken);
        return updated;
    }

    public async Task<bool> DeleteAsync(Guid owner, Guid id, long version, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await LockOwnerAsync(connection, transaction, owner, cancellationToken)) return false;
        var current = await LockProfileAsync(connection, transaction, owner, id, cancellationToken);
        if (current is null) return false;
        ValidateVersion(current.Value.Version, version);
        await using (var update = new NpgsqlCommand("UPDATE search_profiles SET is_active = FALSE, deleted_at = now(), updated_at = now(), version = version + 1 WHERE user_id = @owner AND id = @id AND version = @version AND deleted_at IS NULL", connection, transaction))
        {
            AddWriteIdentity(update, owner, id, version);
            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("Locked search profile was not deleted.");
        }
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static async Task<bool> LockOwnerAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid owner, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT id FROM users WHERE id = @owner FOR UPDATE", connection, transaction);
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    private static async Task<bool> LockActiveResumeAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid owner, Guid resumeId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT id FROM resumes WHERE id = @resume AND user_id = @owner AND deleted_at IS NULL FOR UPDATE", connection, transaction);
        command.Parameters.AddWithValue("resume", NpgsqlDbType.Uuid, resumeId);
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    private static async Task<LockedProfile?> LockProfileAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid owner, Guid id, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT version, resume_id, is_active FROM search_profiles WHERE user_id = @owner AND id = @id AND deleted_at IS NULL FOR UPDATE", connection, transaction);
        AddIdentity(command, owner, id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(reader.GetInt64(0), reader.GetGuid(1), reader.GetBoolean(2))
            : null;
    }

    private static void ValidateVersion(long current, long expected)
    {
        if (current != expected) throw new OptimisticConcurrencyException();
    }

    private static async Task<SearchProfile?> ReadCurrentAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid owner, Guid id, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"SELECT {Columns} FROM search_profiles WHERE user_id = @owner AND id = @id AND deleted_at IS NULL", connection, transaction);
        AddIdentity(command, owner, id);
        return await ReadSingleAsync(command, cancellationToken);
    }

    private static async Task<SearchProfile?> ReadSingleAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
    }

    private static SearchProfile Read(NpgsqlDataReader reader) => new(
        reader.GetGuid(0), reader.GetInt64(1), reader.GetGuid(2), reader.GetFieldValue<string[]>(3),
        reader.GetFieldValue<string[]>(4), reader.IsDBNull(5) ? null : reader.GetString(5),
        reader.GetBoolean(6), reader.IsDBNull(7) ? null : reader.GetDecimal(7),
        reader.IsDBNull(8) ? null : reader.GetString(8), reader.IsDBNull(9) ? null : reader.GetString(9),
        reader.GetInt16(10), reader.GetInt16(11), reader.GetBoolean(12),
        reader.GetFieldValue<DateTimeOffset>(13), reader.GetFieldValue<DateTimeOffset>(14));

    private static void AddInput(NpgsqlCommand command, SearchProfileInput input)
    {
        command.Parameters.AddWithValue("resume", NpgsqlDbType.Uuid, input.ResumeId);
        command.Parameters.AddWithValue("titles", NpgsqlDbType.Array | NpgsqlDbType.Varchar, input.TargetTitles!.ToArray());
        command.Parameters.AddWithValue("skills", NpgsqlDbType.Array | NpgsqlDbType.Varchar, input.RequiredSkills!.ToArray());
        command.Parameters.AddWithValue("location", NpgsqlDbType.Varchar, (object?)input.Location ?? DBNull.Value);
        command.Parameters.AddWithValue("remote", NpgsqlDbType.Boolean, input.RemoteOnly);
        command.Parameters.AddWithValue("salary", NpgsqlDbType.Numeric, (object?)input.MinimumSalary ?? DBNull.Value);
        command.Parameters.AddWithValue("currency", NpgsqlDbType.Varchar, (object?)input.SalaryCurrency ?? DBNull.Value);
        command.Parameters.AddWithValue("period", NpgsqlDbType.Varchar, (object?)input.SalaryPeriod ?? DBNull.Value);
        command.Parameters.AddWithValue("score", NpgsqlDbType.Smallint, checked((short)input.MinimumScore));
        command.Parameters.AddWithValue("age", NpgsqlDbType.Smallint, checked((short)input.MaximumAgeDays));
    }

    private static void AddIdentity(NpgsqlCommand command, Guid owner, Guid id)
    {
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
    }

    private static void AddWriteIdentity(NpgsqlCommand command, Guid owner, Guid id, long version)
    {
        AddIdentity(command, owner, id);
        command.Parameters.AddWithValue("version", NpgsqlDbType.Bigint, version);
    }

    private readonly record struct LockedProfile(long Version, Guid ResumeId, bool IsActive);
}
