using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using Npgsql;
using NpgsqlTypes;
using System.Text.Json;

namespace JobPilot.Infrastructure.Persistence.Repositories;

public sealed class JobRepository(NpgsqlDataSource source) : IJobRepository
{
    public async Task<long?> BeginDiscoveryAsync(Guid owner, string board, CancellationToken cancellationToken)
    {
        try { return await BeginDiscoveryCoreAsync(owner, board, cancellationToken); }
        catch (PostgresException exception) when (IsSourceDataFailure(exception)) { throw new JobDiscoverySourceException(); }
    }

    private async Task<long?> BeginDiscoveryCoreAsync(Guid owner, string board, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var ownerLock = new NpgsqlCommand("SELECT id FROM users WHERE id = @owner AND active FOR UPDATE", connection, transaction))
        {
            ownerLock.Parameters.AddWithValue("owner", owner);
            if (await ownerLock.ExecuteScalarAsync(cancellationToken) is null) return null;
        }
        await using (var insertSource = new NpgsqlCommand("INSERT INTO job_sources (id, user_id, provider, board) VALUES (@id, @owner, 'greenhouse', @board) ON CONFLICT (user_id, provider, board) DO NOTHING", connection, transaction))
        {
            insertSource.Parameters.AddWithValue("id", Guid.NewGuid());
            insertSource.Parameters.AddWithValue("owner", owner);
            insertSource.Parameters.AddWithValue("board", board);
            await insertSource.ExecuteNonQueryAsync(cancellationToken);
        }
        long? attempt;
        await using (var getSource = new NpgsqlCommand("SELECT nextval('job_discovery_attempt_sequence') FROM job_sources WHERE user_id = @owner AND provider = 'greenhouse' AND board = @board AND deleted_at IS NULL FOR UPDATE", connection, transaction))
        {
            getSource.Parameters.AddWithValue("owner", owner);
            getSource.Parameters.AddWithValue("board", board);
            attempt = (long?)await getSource.ExecuteScalarAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return attempt;
    }

    public async Task<bool> ImportAsync(Guid owner, string board, long attempt, IReadOnlyList<ProviderJob> jobs, CancellationToken cancellationToken)
    {
        try { return await ImportCoreAsync(owner, board, attempt, jobs, cancellationToken); }
        catch (PostgresException exception) when (IsSourceDataFailure(exception)) { throw new JobDiscoverySourceException(); }
    }

    private static bool IsSourceDataFailure(PostgresException exception) =>
        exception.SqlState.StartsWith("22", StringComparison.Ordinal) || exception.SqlState.StartsWith("23", StringComparison.Ordinal);

    private async Task<bool> ImportCoreAsync(Guid owner, string board, long attempt, IReadOnlyList<ProviderJob> jobs, CancellationToken cancellationToken)
    {
        if (attempt <= 0) throw new ArgumentOutOfRangeException(nameof(attempt));
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var ownerLock = new NpgsqlCommand("SELECT id FROM users WHERE id = @owner AND active FOR UPDATE", connection, transaction))
        {
            ownerLock.Parameters.AddWithValue("owner", owner);
            if (await ownerLock.ExecuteScalarAsync(cancellationToken) is null) return false;
        }
        Guid sourceId;
        await using (var claim = new NpgsqlCommand("UPDATE job_sources SET last_import_attempt = @attempt WHERE user_id = @owner AND provider = 'greenhouse' AND board = @board AND deleted_at IS NULL AND last_import_attempt < @attempt RETURNING id", connection, transaction))
        {
            claim.Parameters.AddWithValue("owner", owner);
            claim.Parameters.AddWithValue("board", board);
            claim.Parameters.AddWithValue("attempt", attempt);
            var value = await claim.ExecuteScalarAsync(cancellationToken);
            if (value is not Guid id) return false;
            sourceId = id;
        }
        foreach (var job in jobs)
        {
            var merged = await JobMetadataMerger.MergeAsync(connection, transaction, owner, sourceId, job, cancellationToken);
            const string sql = """
                INSERT INTO job_postings (id, user_id, source_id, external_id, title, company, description, remote, published_at, salary, url, content_hash, metadata, location, salary_currency, salary_period, salary_min, salary_max, hiring_eligibility, hiring_eligibility_exclusive)
                VALUES (@id, @owner, @source, @external, @title, @company, @description, @remote, @published, @salary, @url, @hash, @metadata, @location, @currency, @period, @min, @max, @eligibility, @exclusive)
                ON CONFLICT (source_id, external_id) DO UPDATE SET
                    title = EXCLUDED.title, company = EXCLUDED.company, description = EXCLUDED.description,
                    remote = EXCLUDED.remote, published_at = EXCLUDED.published_at, salary = EXCLUDED.salary,
                    url = EXCLUDED.url, content_hash = EXCLUDED.content_hash, metadata = EXCLUDED.metadata,
                    location = EXCLUDED.location, salary_currency = EXCLUDED.salary_currency, salary_period = EXCLUDED.salary_period,
                    salary_min = EXCLUDED.salary_min, salary_max = EXCLUDED.salary_max, hiring_eligibility = EXCLUDED.hiring_eligibility,
                    hiring_eligibility_exclusive = EXCLUDED.hiring_eligibility_exclusive,
                    version = job_postings.version + 1, updated_at = now()
                WHERE job_postings.user_id = @owner AND job_postings.deleted_at IS NULL AND job_postings.content_hash <> EXCLUDED.content_hash
                """;
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            command.Parameters.AddWithValue("id", Guid.NewGuid());
            command.Parameters.AddWithValue("owner", owner);
            command.Parameters.AddWithValue("source", sourceId);
            command.Parameters.AddWithValue("external", job.ExternalId);
            command.Parameters.AddWithValue("title", job.Title);
            command.Parameters.AddWithValue("company", NpgsqlDbType.Varchar, (object?)merged.Company ?? DBNull.Value);
            command.Parameters.AddWithValue("description", job.Description);
            command.Parameters.AddWithValue("remote", NpgsqlDbType.Boolean, (object?)merged.Remote ?? DBNull.Value);
            command.Parameters.AddWithValue("published", NpgsqlDbType.TimestampTz, (object?)merged.PublishedAt ?? DBNull.Value);
            command.Parameters.AddWithValue("salary", NpgsqlDbType.Numeric, (object?)merged.Salary ?? DBNull.Value);
            command.Parameters.AddWithValue("url", job.Url);
            command.Parameters.AddWithValue("hash", merged.ContentHash);
            JobMetadataMerger.AddParameters(command, merged);
            command.Parameters.AddWithValue("metadata", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(job.Metadata ?? new Dictionary<string, string>()));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<JobPosting>> ListAsync(Guid owner, int limit, int offset, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT p.id, p.version, s.board, p.external_id, p.title, p.company, p.description, p.remote,
                   p.published_at, p.salary, p.url, p.content_hash, p.created_at, p.updated_at, p.metadata::text,
                   p.location, p.salary_currency, p.salary_period, p.salary_min, p.salary_max, p.hiring_eligibility, p.hiring_eligibility_exclusive
            FROM job_postings p JOIN job_sources s ON s.id = p.source_id AND s.user_id = p.user_id
            WHERE p.user_id = @owner AND p.deleted_at IS NULL AND s.deleted_at IS NULL
            ORDER BY p.created_at DESC, p.id LIMIT @limit OFFSET @offset
            """;
        await using var command = source.CreateCommand(sql);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("limit", limit);
        command.Parameters.AddWithValue("offset", offset);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var jobs = new List<JobPosting>();
        while (await reader.ReadAsync(cancellationToken))
            jobs.Add(new(reader.GetGuid(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetString(6), reader.IsDBNull(7) ? null : reader.GetBoolean(7),
                reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8), reader.IsDBNull(9) ? null : reader.GetDecimal(9),
                reader.GetString(10), reader.GetString(11), reader.GetFieldValue<DateTimeOffset>(12), reader.GetFieldValue<DateTimeOffset>(13),
                JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(14)) ?? new Dictionary<string, string>(),
                new NormalizedJobMetadata(Location: reader.IsDBNull(15) ? null : reader.GetString(15),
                    SalaryCurrency: reader.IsDBNull(16) ? null : reader.GetString(16), SalaryPeriod: reader.IsDBNull(17) ? null : reader.GetString(17),
                    SalaryMin: reader.IsDBNull(18) ? null : reader.GetDecimal(18), SalaryMax: reader.IsDBNull(19) ? null : reader.GetDecimal(19),
                    HiringEligibility: reader.IsDBNull(20) ? null : reader.GetFieldValue<string[]>(20),
                    HiringEligibilityExclusive: reader.IsDBNull(21) ? null : reader.GetBoolean(21))));
        return jobs;
    }
}
