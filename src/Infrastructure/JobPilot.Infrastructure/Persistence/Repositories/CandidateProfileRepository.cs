using JobPilot.Application.UseCases.CandidateProfiles;
using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;
using Npgsql;
using NpgsqlTypes;

namespace JobPilot.Infrastructure.Persistence.Repositories;

public sealed class CandidateProfileRepository(NpgsqlDataSource source) : ICandidateProfileRepository
{
    private const string Columns = "id, version, full_name, headline, location, summary, created_at, updated_at";

    public async Task<CandidateProfile?> GetAsync(Guid owner, CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand($"SELECT {Columns} FROM candidate_profiles WHERE user_id = @owner AND deleted_at IS NULL");
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        return await ReadSingleAsync(command, cancellationToken);
    }

    public async Task<CandidateProfile?> CreateAsync(Guid owner, CandidateProfileInput input, CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand($"INSERT INTO candidate_profiles (id, user_id, full_name, headline, location, summary, created_at, updated_at) VALUES (@id, @owner, @name, @headline, @location, @summary, now(), now()) ON CONFLICT (user_id) WHERE deleted_at IS NULL DO NOTHING RETURNING {Columns}");
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, Guid.NewGuid());
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        AddInput(command, input);
        return await ReadSingleAsync(command, cancellationToken);
    }

    private static async Task<CandidateProfile?> ReadSingleAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
    }

    public Task<CandidateProfile?> UpdateAsync(Guid owner, Guid id, long version, CandidateProfileInput input, CancellationToken cancellationToken) =>
        WriteAsync(owner, id, version, input, cancellationToken);

    public async Task<bool> DeleteAsync(Guid owner, Guid id, long version, CancellationToken cancellationToken) =>
        await WriteAsync(owner, id, version, null, cancellationToken) is not null;

    private async Task<CandidateProfile?> WriteAsync(Guid owner, Guid id, long version, CandidateProfileInput? input, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await LockAndValidateVersionAsync(connection, transaction, owner, id, version, ct)) return null;
        var result = await ExecuteWriteAsync(connection, transaction, owner, id, version, input, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private static async Task<bool> LockAndValidateVersionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid owner, Guid id, long version, CancellationToken ct)
    {
        await using var check = new NpgsqlCommand("SELECT version FROM candidate_profiles WHERE user_id = @owner AND id = @id AND deleted_at IS NULL FOR UPDATE", connection, transaction);
        check.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        check.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
        var current = await check.ExecuteScalarAsync(ct);
        if (current is null) return false;
        if ((long)current != version) throw new OptimisticConcurrencyException();
        return true;
    }

    private static async Task<CandidateProfile> ExecuteWriteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid owner, Guid id, long version, CandidateProfileInput? input, CancellationToken ct)
    {
        var set = input is null
            ? "deleted_at = now(), updated_at = now(), version = version + 1"
            : "full_name = @name, headline = @headline, location = @location, summary = @summary, updated_at = now(), version = version + 1";
        await using var command = new NpgsqlCommand($"UPDATE candidate_profiles SET {set} WHERE user_id = @owner AND id = @id AND version = @version AND deleted_at IS NULL RETURNING {Columns}", connection, transaction);
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
        command.Parameters.AddWithValue("version", NpgsqlDbType.Bigint, version);
        if (input is not null) AddInput(command, input);
        return await ReadSingleAsync(command, ct) ?? throw new InvalidOperationException("Locked profile was not updated.");
    }

    private static void AddInput(NpgsqlCommand command, CandidateProfileInput input)
    {
        command.Parameters.AddWithValue("name", NpgsqlDbType.Varchar, input.FullName!.Trim());
        command.Parameters.AddWithValue("headline", NpgsqlDbType.Varchar, (object?)input.Headline ?? DBNull.Value);
        command.Parameters.AddWithValue("location", NpgsqlDbType.Varchar, (object?)input.Location ?? DBNull.Value);
        command.Parameters.AddWithValue("summary", NpgsqlDbType.Varchar, (object?)input.Summary ?? DBNull.Value);
    }

    private static CandidateProfile Read(NpgsqlDataReader reader) => new(reader.GetGuid(0), reader.GetInt64(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetFieldValue<DateTimeOffset>(6), reader.GetFieldValue<DateTimeOffset>(7));
}
