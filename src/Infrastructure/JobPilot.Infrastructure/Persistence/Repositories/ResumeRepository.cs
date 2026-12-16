using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.Resumes;
using Npgsql;
using NpgsqlTypes;

namespace JobPilot.Infrastructure.Persistence.Repositories;

public sealed class ResumeRepository(NpgsqlDataSource source) : IResumeRepository
{
    private const string CurrentColumns = "r.id, r.version, r.name, r.is_default, rv.id, rv.version_number, rv.extracted_text, rv.source_file_name, r.created_at, r.updated_at, rv.created_at";

    public async Task<IReadOnlyList<ResumeSummary>> ListAsync(Guid owner, int limit, int offset, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT r.id, r.version, r.name, r.is_default, rv.id, rv.version_number, r.created_at, r.updated_at
            FROM resumes r
            JOIN LATERAL (
                SELECT id, version_number FROM resume_versions
                WHERE resume_id = r.id ORDER BY version_number DESC LIMIT 1
            ) rv ON true
            WHERE r.user_id = @owner AND r.deleted_at IS NULL
            ORDER BY r.updated_at DESC, r.id
            LIMIT @limit OFFSET @offset
            """;
        await using var command = source.CreateCommand(sql);
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        command.Parameters.AddWithValue("limit", NpgsqlDbType.Integer, limit);
        command.Parameters.AddWithValue("offset", NpgsqlDbType.Integer, offset);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<ResumeSummary>();
        while (await reader.ReadAsync(cancellationToken))
            results.Add(new(reader.GetGuid(0), reader.GetInt64(1), reader.GetString(2), reader.GetBoolean(3), reader.GetGuid(4), reader.GetInt64(5), reader.GetFieldValue<DateTimeOffset>(6), reader.GetFieldValue<DateTimeOffset>(7)));
        return results;
    }

    public async Task<Resume?> GetAsync(Guid owner, Guid id, CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand(CurrentQuery("WHERE r.user_id = @owner AND r.id = @id AND r.deleted_at IS NULL"));
        AddIdentity(command, owner, id);
        return await ReadSingleAsync(command, cancellationToken);
    }

    public async Task<Resume> CreateAsync(Guid owner, ResumeInput input, string sourceFileName, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var resume = new NpgsqlCommand("INSERT INTO resumes (id, user_id, name) VALUES (@id, @owner, @name)", connection, transaction))
        {
            AddIdentity(resume, owner, id);
            resume.Parameters.AddWithValue("name", NpgsqlDbType.Varchar, input.Name!);
            await resume.ExecuteNonQueryAsync(cancellationToken);
        }
        await using (var revision = new NpgsqlCommand("INSERT INTO resume_versions (id, resume_id, version_number, extracted_text, source_file_name) VALUES (@revision, @id, 1, @text, @file)", connection, transaction))
        {
            revision.Parameters.AddWithValue("revision", NpgsqlDbType.Uuid, Guid.NewGuid());
            revision.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
            revision.Parameters.AddWithValue("text", NpgsqlDbType.Text, input.Text!);
            revision.Parameters.AddWithValue("file", NpgsqlDbType.Varchar, sourceFileName);
            await revision.ExecuteNonQueryAsync(cancellationToken);
        }
        var created = await ReadCurrentAsync(connection, transaction, owner, id, cancellationToken)
            ?? throw new InvalidOperationException("Created resume could not be read.");
        await transaction.CommitAsync(cancellationToken);
        return created;
    }

    public async Task<Resume?> UpdateAsync(Guid owner, Guid id, long version, ResumeInput input, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var locked = await LockResumeAsync(connection, transaction, owner, id, cancellationToken);
        if (locked is null) return null;
        ValidateVersion(locked.Value.Version, version);
        var currentRevision = await ReadLatestRevisionAsync(connection, transaction, id, cancellationToken)
            ?? throw new InvalidOperationException("Locked resume revision history is missing.");

        var nameChanged = !string.Equals(locked.Value.Name, input.Name, StringComparison.Ordinal);
        var textChanged = !string.Equals(currentRevision.Text, input.Text, StringComparison.Ordinal);
        if (nameChanged || textChanged)
        {
            await using (var update = new NpgsqlCommand("UPDATE resumes SET name = @name, updated_at = now(), version = version + 1 WHERE user_id = @owner AND id = @id AND version = @version AND deleted_at IS NULL", connection, transaction))
            {
                AddWriteIdentity(update, owner, id, version);
                update.Parameters.AddWithValue("name", NpgsqlDbType.Varchar, input.Name!);
                if (await update.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("Locked resume was not updated.");
            }
            if (textChanged)
            {
                await using var revision = new NpgsqlCommand("INSERT INTO resume_versions (id, resume_id, version_number, extracted_text, source_file_name) VALUES (@revision, @id, @nextRevision, @text, @file)", connection, transaction);
                revision.Parameters.AddWithValue("revision", NpgsqlDbType.Uuid, Guid.NewGuid());
                revision.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
                revision.Parameters.AddWithValue("nextRevision", NpgsqlDbType.Bigint, currentRevision.RevisionNumber + 1);
                revision.Parameters.AddWithValue("text", NpgsqlDbType.Text, input.Text!);
                revision.Parameters.AddWithValue("file", NpgsqlDbType.Varchar, (object?)currentRevision.SourceFileName ?? DBNull.Value);
                if (await revision.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("Resume revision was not appended.");
            }
        }

        var result = await ReadCurrentAsync(connection, transaction, owner, id, cancellationToken)
            ?? throw new InvalidOperationException("Updated resume could not be read.");
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<Resume?> SetDefaultAsync(Guid owner, Guid id, long version, bool isDefault, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var ownerLock = new NpgsqlCommand("SELECT id FROM users WHERE id = @owner FOR UPDATE", connection, transaction))
        {
            ownerLock.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
            if (await ownerLock.ExecuteScalarAsync(cancellationToken) is null) return null;
        }

        long? targetVersion = null;
        var targetDefault = false;
        var hadOtherDefault = false;
        await using (var locks = new NpgsqlCommand("SELECT id, version, is_default FROM resumes WHERE user_id = @owner AND deleted_at IS NULL AND (id = @id OR is_default) ORDER BY id FOR UPDATE", connection, transaction))
        {
            AddIdentity(locks, owner, id);
            await using var reader = await locks.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (reader.GetGuid(0) != id)
                {
                    hadOtherDefault = true;
                    continue;
                }
                targetVersion = reader.GetInt64(1);
                targetDefault = reader.GetBoolean(2);
            }
        }
        if (targetVersion is null) return null;
        ValidateVersion(targetVersion.Value, version);

        if (targetDefault != isDefault)
        {
            if (isDefault)
            {
                await using var clear = new NpgsqlCommand("UPDATE resumes SET is_default = FALSE, version = version + 1, updated_at = now() WHERE user_id = @owner AND id <> @id AND is_default AND deleted_at IS NULL", connection, transaction);
                AddIdentity(clear, owner, id);
                var cleared = await clear.ExecuteNonQueryAsync(cancellationToken);
                if (cleared != (hadOtherDefault ? 1 : 0)) throw new InvalidOperationException("Locked previous default was not updated.");
            }
            await using var target = new NpgsqlCommand("UPDATE resumes SET is_default = @isDefault, version = version + 1, updated_at = now() WHERE user_id = @owner AND id = @id AND version = @version AND deleted_at IS NULL", connection, transaction);
            AddWriteIdentity(target, owner, id, version);
            target.Parameters.AddWithValue("isDefault", NpgsqlDbType.Boolean, isDefault);
            if (await target.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("Locked resume default was not updated.");
        }

        var result = await ReadCurrentAsync(connection, transaction, owner, id, cancellationToken)
            ?? throw new InvalidOperationException("Default resume could not be read.");
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<bool> DeleteAsync(Guid owner, Guid id, long version, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var ownerLock = new NpgsqlCommand("SELECT id FROM users WHERE id = @owner FOR UPDATE", connection, transaction))
        {
            ownerLock.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
            if (await ownerLock.ExecuteScalarAsync(cancellationToken) is null) return false;
        }
        var locked = await LockResumeAsync(connection, transaction, owner, id, cancellationToken);
        if (locked is null) return false;
        ValidateVersion(locked.Value.Version, version);
        await using (var profileLocks = new NpgsqlCommand("SELECT id FROM search_profiles WHERE user_id = @owner AND resume_id = @id AND is_active AND deleted_at IS NULL ORDER BY id FOR UPDATE", connection, transaction))
        {
            AddIdentity(profileLocks, owner, id);
            await using var reader = await profileLocks.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) { }
        }
        await using (var profiles = new NpgsqlCommand("UPDATE search_profiles SET is_active = FALSE, version = version + 1, updated_at = now() WHERE user_id = @owner AND resume_id = @id AND is_active AND deleted_at IS NULL", connection, transaction))
        {
            AddIdentity(profiles, owner, id);
            await profiles.ExecuteNonQueryAsync(cancellationToken);
        }
        await using (var command = new NpgsqlCommand("UPDATE resumes SET deleted_at = now(), updated_at = now(), version = version + 1 WHERE user_id = @owner AND id = @id AND version = @version AND deleted_at IS NULL", connection, transaction))
        {
            AddWriteIdentity(command, owner, id, version);
            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("Locked resume was not deleted.");
        }
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static async Task<LockedResume?> LockResumeAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid owner, Guid id, CancellationToken cancellationToken)
    {
        const string sql = "SELECT version, name FROM resumes WHERE user_id = @owner AND id = @id AND deleted_at IS NULL FOR UPDATE";
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        AddIdentity(command, owner, id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(reader.GetInt64(0), reader.GetString(1))
            : null;
    }

    private static async Task<LatestRevision?> ReadLatestRevisionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid id, CancellationToken cancellationToken)
    {
        const string sql = "SELECT version_number, extracted_text, source_file_name FROM resume_versions WHERE resume_id = @id ORDER BY version_number DESC LIMIT 1";
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2))
            : null;
    }

    private static void ValidateVersion(long current, long expected)
    {
        if (current != expected) throw new OptimisticConcurrencyException();
    }

    private static async Task<Resume?> ReadCurrentAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid owner, Guid id, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(CurrentQuery("WHERE r.user_id = @owner AND r.id = @id AND r.deleted_at IS NULL"), connection, transaction);
        AddIdentity(command, owner, id);
        return await ReadSingleAsync(command, cancellationToken);
    }

    private static string CurrentQuery(string where) => $"SELECT {CurrentColumns} FROM resumes r JOIN LATERAL (SELECT id, version_number, extracted_text, source_file_name, created_at FROM resume_versions WHERE resume_id = r.id ORDER BY version_number DESC LIMIT 1) rv ON true {where}";

    private static async Task<Resume?> ReadSingleAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(reader.GetGuid(0), reader.GetInt64(1), reader.GetString(2), reader.GetBoolean(3), reader.GetGuid(4), reader.GetInt64(5), reader.GetString(6), reader.IsDBNull(7) ? null : reader.GetString(7), reader.GetFieldValue<DateTimeOffset>(8), reader.GetFieldValue<DateTimeOffset>(9), reader.GetFieldValue<DateTimeOffset>(10))
            : null;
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

    private readonly record struct LockedResume(long Version, string Name);
    private readonly record struct LatestRevision(long RevisionNumber, string Text, string? SourceFileName);
}
