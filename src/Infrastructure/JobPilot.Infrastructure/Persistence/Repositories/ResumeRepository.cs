using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.Resumes;
using Npgsql;
using NpgsqlTypes;

namespace JobPilot.Infrastructure.Persistence.Repositories;

public sealed class ResumeRepository(NpgsqlDataSource source) : IResumeRepository
{
    private const string CurrentColumns = "r.id, r.version, r.name, rv.id, rv.extracted_text, rv.source_file_name, r.created_at, r.updated_at, rv.created_at";

    public async Task<IReadOnlyList<ResumeSummary>> ListAsync(Guid owner, int limit, int offset, CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("SELECT id, version, name, created_at, updated_at FROM resumes WHERE user_id = @owner AND deleted_at IS NULL ORDER BY updated_at DESC, id LIMIT @limit OFFSET @offset");
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        command.Parameters.AddWithValue("limit", NpgsqlDbType.Integer, limit);
        command.Parameters.AddWithValue("offset", NpgsqlDbType.Integer, offset);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<ResumeSummary>();
        while (await reader.ReadAsync(cancellationToken))
            results.Add(new(reader.GetGuid(0), reader.GetInt64(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3), reader.GetFieldValue<DateTimeOffset>(4)));
        return results;
    }

    public async Task<Resume?> GetAsync(Guid owner, Guid id, CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand(CurrentQuery("WHERE r.user_id = @owner AND r.id = @id AND r.deleted_at IS NULL"));
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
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
            resume.Parameters.AddWithValue("name", NpgsqlDbType.Varchar, input.Name!.Trim());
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
        var created = await ReadCurrentAsync(connection, transaction, owner, id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return created ?? throw new InvalidOperationException("Created resume could not be read.");
    }

    public Task<Resume?> UpdateAsync(Guid owner, Guid id, long version, ResumeInput input, CancellationToken cancellationToken) =>
        UpdateVersionAsync(owner, id, version, input, cancellationToken);

    public async Task<bool> DeleteAsync(Guid owner, Guid id, long version, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await LockAndValidateVersionAsync(connection, transaction, owner, id, version, cancellationToken)) return false;
        await using (var command = new NpgsqlCommand("UPDATE resumes SET deleted_at = now(), updated_at = now(), version = version + 1 WHERE user_id = @owner AND id = @id AND version = @version AND deleted_at IS NULL", connection, transaction))
        {
            AddWriteIdentity(command, owner, id, version);
            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("Locked resume was not deleted.");
        }
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task<Resume?> UpdateVersionAsync(Guid owner, Guid id, long version, ResumeInput input, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await LockAndValidateVersionAsync(connection, transaction, owner, id, version, cancellationToken)) return null;
        await using (var update = new NpgsqlCommand("UPDATE resumes SET name = @name, updated_at = now(), version = version + 1 WHERE user_id = @owner AND id = @id AND version = @version AND deleted_at IS NULL", connection, transaction))
        {
            AddWriteIdentity(update, owner, id, version);
            update.Parameters.AddWithValue("name", NpgsqlDbType.Varchar, input.Name!.Trim());
            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("Locked resume was not updated.");
        }
        await using (var revision = new NpgsqlCommand("INSERT INTO resume_versions (id, resume_id, version_number, extracted_text, source_file_name) SELECT @revision, @id, @nextVersion, @text, source_file_name FROM resume_versions WHERE resume_id = @id ORDER BY version_number DESC LIMIT 1", connection, transaction))
        {
            revision.Parameters.AddWithValue("revision", NpgsqlDbType.Uuid, Guid.NewGuid());
            revision.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
            revision.Parameters.AddWithValue("nextVersion", NpgsqlDbType.Bigint, version + 1);
            revision.Parameters.AddWithValue("text", NpgsqlDbType.Text, input.Text!);
            if (await revision.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("Resume revision history is missing.");
        }
        var result = await ReadCurrentAsync(connection, transaction, owner, id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result ?? throw new InvalidOperationException("Updated resume could not be read.");
    }

    private static async Task<bool> LockAndValidateVersionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid owner, Guid id, long version, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT version FROM resumes WHERE user_id = @owner AND id = @id AND deleted_at IS NULL FOR UPDATE", connection, transaction);
        AddIdentity(command, owner, id);
        var current = await command.ExecuteScalarAsync(cancellationToken);
        if (current is null) return false;
        if ((long)current != version) throw new OptimisticConcurrencyException();
        return true;
    }

    private static async Task<Resume?> ReadCurrentAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid owner, Guid id, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(CurrentQuery("WHERE r.user_id = @owner AND r.id = @id AND r.deleted_at IS NULL"), connection, transaction);
        AddIdentity(command, owner, id);
        return await ReadSingleAsync(command, cancellationToken);
    }

    private static string CurrentQuery(string where) => $"SELECT {CurrentColumns} FROM resumes r JOIN LATERAL (SELECT id, extracted_text, source_file_name, created_at FROM resume_versions WHERE resume_id = r.id ORDER BY version_number DESC LIMIT 1) rv ON true {where}";

    private static async Task<Resume?> ReadSingleAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(reader.GetGuid(0), reader.GetInt64(1), reader.GetString(2), reader.GetGuid(3), reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetFieldValue<DateTimeOffset>(6), reader.GetFieldValue<DateTimeOffset>(7), reader.GetFieldValue<DateTimeOffset>(8))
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
}
