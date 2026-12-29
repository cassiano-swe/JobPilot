using System.Text.Json;
using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs.LinkedInAlerts;
using Npgsql;
using NpgsqlTypes;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.Jobs;
using JobPilot.Infrastructure.Jobs;

namespace JobPilot.Infrastructure.Persistence.Repositories;

public sealed class LinkedInAlertRepository(NpgsqlDataSource source) : ILinkedInAlertRepository
{
    private const string Provider = "linkedin-alert";
    private const string Board = "manual";

    public async Task<LinkedInAlertImportResult?> ImportAsync(Guid owner, ParsedLinkedInAlert alert, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var ownerLock = new NpgsqlCommand("SELECT id FROM users WHERE id = @owner FOR UPDATE", connection, transaction))
        {
            ownerLock.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
            if (await ownerLock.ExecuteScalarAsync(cancellationToken) is null) return null;
        }

        await ValidateMetadataAsync(connection, transaction, alert.Metadata, cancellationToken);
        foreach (var job in alert.Jobs)
            await ValidateMetadataAsync(connection, transaction, job.Metadata ?? new Dictionary<string, string>(), cancellationToken);

        await using (var existing = new NpgsqlCommand("SELECT job_count FROM linkedin_alert_imports WHERE user_id = @owner AND content_hash = @hash", connection, transaction))
        {
            AddOwnerAndHash(existing, owner, alert.ContentHash);
            if (await existing.ExecuteScalarAsync(cancellationToken) is int jobCount)
            {
                await transaction.CommitAsync(cancellationToken);
                return new(jobCount, true);
            }
        }

        await using (var createSource = new NpgsqlCommand("INSERT INTO job_sources (id, user_id, provider, board) VALUES (@id, @owner, @provider, @board) ON CONFLICT (user_id, provider, board) DO NOTHING", connection, transaction))
        {
            createSource.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, Guid.NewGuid());
            AddSource(createSource, owner);
            await createSource.ExecuteNonQueryAsync(cancellationToken);
        }

        Guid sourceId;
        await using (var sourceLock = new NpgsqlCommand("SELECT id FROM job_sources WHERE user_id = @owner AND provider = @provider AND board = @board AND deleted_at IS NULL FOR UPDATE", connection, transaction))
        {
            AddSource(sourceLock, owner);
            if (await sourceLock.ExecuteScalarAsync(cancellationToken) is not Guid id) return null;
            sourceId = id;
        }

        foreach (var job in alert.Jobs)
            await UpsertJobAsync(connection, transaction, owner, sourceId, job, cancellationToken);

        const string insertImportSql = """
            INSERT INTO linkedin_alert_imports
                (id, user_id, source_id, content_hash, message_id, subject, source_file_name, metadata, job_count)
            VALUES
                (@id, @owner, @source, @hash, @message, @subject, @file, @metadata, @count)
            """;
        await using (var import = new NpgsqlCommand(insertImportSql, connection, transaction))
        {
            import.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, Guid.NewGuid());
            import.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
            import.Parameters.AddWithValue("source", NpgsqlDbType.Uuid, sourceId);
            import.Parameters.AddWithValue("hash", NpgsqlDbType.Varchar, alert.ContentHash);
            import.Parameters.AddWithValue("message", NpgsqlDbType.Varchar, (object?)alert.MessageId ?? DBNull.Value);
            import.Parameters.AddWithValue("subject", NpgsqlDbType.Varchar, (object?)alert.Subject ?? DBNull.Value);
            import.Parameters.AddWithValue("file", NpgsqlDbType.Varchar, (object?)alert.SourceFileName ?? DBNull.Value);
            import.Parameters.AddWithValue("metadata", NpgsqlDbType.Jsonb, Serialize(alert.Metadata));
            import.Parameters.AddWithValue("count", NpgsqlDbType.Integer, alert.Jobs.Count);
            if (await import.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("LinkedIn alert import history was not created.");
        }

        await transaction.CommitAsync(cancellationToken);
        return new(alert.Jobs.Count, false);
    }

    private static async Task UpsertJobAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid owner, Guid sourceId, ProviderJob job, CancellationToken cancellationToken)
    {
        job = await PreserveKnownTitleAsync(connection, transaction, owner, sourceId, job, cancellationToken);
        var merged = await JobMetadataMerger.MergeAsync(connection, transaction, owner, sourceId, job, cancellationToken);
        const string sql = """
            INSERT INTO job_postings
                (id, user_id, source_id, external_id, title, company, description, remote,
                 published_at, salary, url, content_hash, metadata, location, salary_currency, salary_period, salary_min, salary_max, hiring_eligibility, hiring_eligibility_exclusive)
            VALUES
                (@id, @owner, @source, @external, @title, @company, @description, @remote,
                 @published, @salary, @url, @hash, @metadata, @location, @currency, @period, @min, @max, @eligibility, @exclusive)
            ON CONFLICT (source_id, external_id) DO UPDATE SET
                title = EXCLUDED.title, company = EXCLUDED.company, description = EXCLUDED.description,
                remote = EXCLUDED.remote, published_at = EXCLUDED.published_at, salary = EXCLUDED.salary,
                url = EXCLUDED.url, content_hash = EXCLUDED.content_hash, metadata = EXCLUDED.metadata,
                location = EXCLUDED.location, salary_currency = EXCLUDED.salary_currency, salary_period = EXCLUDED.salary_period,
                salary_min = EXCLUDED.salary_min, salary_max = EXCLUDED.salary_max, hiring_eligibility = EXCLUDED.hiring_eligibility,
                hiring_eligibility_exclusive = EXCLUDED.hiring_eligibility_exclusive,
                version = job_postings.version + 1, updated_at = now()
            WHERE job_postings.user_id = @owner AND job_postings.deleted_at IS NULL
                AND job_postings.content_hash <> EXCLUDED.content_hash
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, Guid.NewGuid());
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        command.Parameters.AddWithValue("source", NpgsqlDbType.Uuid, sourceId);
        command.Parameters.AddWithValue("external", NpgsqlDbType.Varchar, job.ExternalId);
        command.Parameters.AddWithValue("title", NpgsqlDbType.Varchar, job.Title);
        command.Parameters.AddWithValue("company", NpgsqlDbType.Varchar, (object?)merged.Company ?? DBNull.Value);
        command.Parameters.AddWithValue("description", NpgsqlDbType.Text, job.Description);
        command.Parameters.AddWithValue("remote", NpgsqlDbType.Boolean, (object?)merged.Remote ?? DBNull.Value);
        command.Parameters.AddWithValue("published", NpgsqlDbType.TimestampTz, (object?)merged.PublishedAt ?? DBNull.Value);
        command.Parameters.AddWithValue("salary", NpgsqlDbType.Numeric, (object?)merged.Salary ?? DBNull.Value);
        command.Parameters.AddWithValue("url", NpgsqlDbType.Varchar, job.Url);
        command.Parameters.AddWithValue("hash", NpgsqlDbType.Varchar, merged.ContentHash);
        JobMetadataMerger.AddParameters(command, merged);
        command.Parameters.AddWithValue("metadata", NpgsqlDbType.Jsonb, Serialize(job.Metadata ?? new Dictionary<string, string>()));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<ProviderJob> PreserveKnownTitleAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid owner, Guid sourceId, ProviderJob job, CancellationToken cancellationToken)
    {
        if (job.Metadata?.ContainsKey(LinkedInTitleEvidence.Key) == true) return job;
        const string sql = """
            SELECT title FROM job_postings WHERE user_id = @owner AND source_id = @source AND external_id = @external
              AND deleted_at IS NULL AND metadata->>'linkedin.titleEvidence' = @trusted FOR UPDATE
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("owner", owner); command.Parameters.AddWithValue("source", sourceId);
        command.Parameters.AddWithValue("external", job.ExternalId); command.Parameters.AddWithValue("trusted", LinkedInTitleEvidence.Trusted);
        if (await command.ExecuteScalarAsync(cancellationToken) is not string title) return job;
        var metadata = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (job.Metadata is not null) foreach (var entry in job.Metadata) metadata.Add(entry.Key, entry.Value);
        metadata[LinkedInTitleEvidence.Key] = LinkedInTitleEvidence.Trusted;
        await ValidateMetadataAsync(connection, transaction, metadata, cancellationToken);
        return job with { Title = title, Metadata = metadata };
    }

    private static void AddSource(NpgsqlCommand command, Guid owner)
    {
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        command.Parameters.AddWithValue("provider", NpgsqlDbType.Varchar, Provider);
        command.Parameters.AddWithValue("board", NpgsqlDbType.Varchar, Board);
    }

    private static void AddOwnerAndHash(NpgsqlCommand command, Guid owner, string hash)
    {
        command.Parameters.AddWithValue("owner", NpgsqlDbType.Uuid, owner);
        command.Parameters.AddWithValue("hash", NpgsqlDbType.Varchar, hash);
    }

    private static string Serialize(IReadOnlyDictionary<string, string> metadata) => JsonSerializer.Serialize(metadata);

    private static async Task ValidateMetadataAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, IReadOnlyDictionary<string, string> metadata, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT octet_length(CAST(@metadata AS jsonb)::text)", connection, transaction);
        command.Parameters.AddWithValue("metadata", NpgsqlDbType.Jsonb, Serialize(metadata));
        try
        {
            if ((int)(await command.ExecuteScalarAsync(cancellationToken))! > 100000)
                throw new InvalidLinkedInAlertException("The alert metadata exceeds the allowed limit.");
        }
        catch (PostgresException exception) when (exception.SqlState is PostgresErrorCodes.InvalidTextRepresentation or PostgresErrorCodes.UntranslatableCharacter)
        {
            throw new InvalidLinkedInAlertException("The alert metadata is invalid.");
        }
    }
}
