using JobPilot.Application.UseCases.CandidateProfiles;
using Npgsql;
using NpgsqlTypes;

namespace JobPilot.Infrastructure.Persistence.Repositories;

public sealed class CandidateProfileRepository(NpgsqlDataSource source) : ICandidateProfileRepository
{
    private const string Columns = "id, full_name, headline, location, summary, created_at, updated_at";
    public Task<CandidateProfile?> GetAsync(Guid owner, CancellationToken cancellationToken) =>
        QueryAsync($"SELECT {Columns} FROM candidate_profiles WHERE user_id = @owner AND deleted_at IS NULL", owner, null, cancellationToken);
    public Task<CandidateProfile?> CreateAsync(Guid owner, CandidateProfileInput input, CancellationToken cancellationToken) =>
        QueryAsync($"INSERT INTO candidate_profiles (id, user_id, full_name, headline, location, summary, created_at, updated_at) VALUES (@id, @owner, @name, @headline, @location, @summary, now(), now()) ON CONFLICT (user_id) WHERE deleted_at IS NULL DO NOTHING RETURNING {Columns}", owner, input, cancellationToken);
    public Task<CandidateProfile?> UpdateAsync(Guid owner, CandidateProfileInput input, CancellationToken cancellationToken) =>
        QueryAsync($"UPDATE candidate_profiles SET full_name = @name, headline = @headline, location = @location, summary = @summary, updated_at = now() WHERE user_id = @owner AND deleted_at IS NULL RETURNING {Columns}", owner, input, cancellationToken);

    private async Task<CandidateProfile?> QueryAsync(string sql, Guid owner, CandidateProfileInput? input, CancellationToken ct)
    {
        await using var command = source.CreateCommand(sql);
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        if (input is not null)
        {
            command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, Guid.NewGuid());
            command.Parameters.AddWithValue("name", NpgsqlDbType.Varchar, input.FullName!.Trim());
            command.Parameters.AddWithValue("headline", NpgsqlDbType.Varchar, (object?)input.Headline ?? DBNull.Value);
            command.Parameters.AddWithValue("location", NpgsqlDbType.Varchar, (object?)input.Location ?? DBNull.Value);
            command.Parameters.AddWithValue("summary", NpgsqlDbType.Varchar, (object?)input.Summary ?? DBNull.Value);
        }
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return new(reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetFieldValue<DateTimeOffset>(5), reader.GetFieldValue<DateTimeOffset>(6));
    }
    public async Task<bool> DeleteAsync(Guid owner, CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("UPDATE candidate_profiles SET deleted_at = now(), updated_at = now() WHERE user_id = @owner AND deleted_at IS NULL");
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }
}
