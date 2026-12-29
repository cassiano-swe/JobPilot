using System.Text.Json;
using System.Text.RegularExpressions;
using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.JobMatches;
using Npgsql;
using NpgsqlTypes;

namespace JobPilot.Infrastructure.Persistence.Repositories;

public sealed class JobMatchRepository(NpgsqlDataSource source, DeterministicJobFilter filter, IJobDescriptionProjector projector) : IJobMatchRepository
{
    private const int BatchSize = 100;
    private const int MaximumPostings = 2000;
    private static readonly TimeSpan RefreshTimeout = TimeSpan.FromSeconds(30);

    public async Task<JobMatchRefreshResult> RefreshAsync(Guid owner, Guid profileId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RefreshTimeout);
        try { return await RefreshCoreAsync(owner, profileId, now, timeout.Token); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new JobMatchCapacityException(); }
        catch (RegexMatchTimeoutException) { throw new JobMatchCapacityException(); }
    }

    private async Task<JobMatchRefreshResult> RefreshCoreAsync(Guid owner, Guid profileId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await LockOwnerAsync(connection, transaction, owner, cancellationToken);
        var (profile, profileVersion) = await GetProfileAsync(connection, transaction, owner, profileId, cancellationToken);
        const string capacitySql = """
            SELECT 1 FROM job_sources s
            CROSS JOIN LATERAL (
                SELECT p.id FROM job_postings p
                WHERE p.user_id = s.user_id AND p.source_id = s.id AND p.deleted_at IS NULL
                ORDER BY p.id LIMIT @scan_limit
            ) p
            WHERE s.user_id = @owner AND s.deleted_at IS NULL
            ORDER BY s.id, p.id OFFSET @maximum LIMIT 1
            """;
        await using (var capacity = new NpgsqlCommand(capacitySql, connection, transaction))
        {
            capacity.Parameters.AddWithValue("owner", owner); capacity.Parameters.AddWithValue("maximum", MaximumPostings);
            capacity.Parameters.AddWithValue("scan_limit", MaximumPostings + 1);
            if (await capacity.ExecuteScalarAsync(cancellationToken) is not null) throw new JobMatchCapacityException();
        }
        var prepared = filter.Prepare(profile, cancellationToken);
        var evaluated = 0; var created = 0; var updated = 0; var unchanged = 0;
        var eligible = 0; var reviewable = 0; var excluded = 0;
        Guid? after = null; Guid? afterSource = null;
        while (true)
        {
            var jobs = new List<MatchRefreshPosting>();
            const string sql = """
                SELECT p.id, p.version, CASE WHEN s.provider = 'linkedin-alert' AND
                           p.metadata->>'linkedin.titleEvidence' IS DISTINCT FROM 'anchor-text-v1' THEN NULL ELSE p.title END,
                       p.description, p.remote, p.published_at, p.salary,
                       p.salary_min, p.salary_max, p.salary_currency, p.salary_period, p.hiring_eligibility,
                       p.hiring_eligibility_exclusive, s.provider, s.id
                FROM job_postings p JOIN job_sources s ON s.id = p.source_id AND s.user_id = p.user_id
                WHERE p.user_id = @owner AND p.deleted_at IS NULL AND s.deleted_at IS NULL
                  AND (@after IS NULL OR (s.id, p.id) > (@after_source, @after))
                ORDER BY s.id, p.id LIMIT @limit FOR UPDATE OF p, s
                """;
            await using (var command = new NpgsqlCommand(sql, connection, transaction))
            {
                command.Parameters.AddWithValue("owner", owner);
                command.Parameters.AddWithValue("after", NpgsqlDbType.Uuid, (object?)after ?? DBNull.Value);
                command.Parameters.AddWithValue("after_source", NpgsqlDbType.Uuid, (object?)afterSource ?? DBNull.Value);
                command.Parameters.AddWithValue("limit", BatchSize);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                    jobs.Add(new(reader.GetGuid(0), reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetString(3),
                        reader.IsDBNull(4) ? null : reader.GetBoolean(4), reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
                        reader.IsDBNull(6) ? null : reader.GetDecimal(6), reader.IsDBNull(7) ? null : reader.GetDecimal(7),
                        reader.IsDBNull(8) ? null : reader.GetDecimal(8), reader.IsDBNull(9) ? null : reader.GetString(9),
                        reader.IsDBNull(10) ? null : reader.GetString(10), reader.IsDBNull(11) ? null : reader.GetFieldValue<string[]>(11),
                        !reader.IsDBNull(12) && reader.GetBoolean(12), reader.GetString(13), reader.GetGuid(14)));
            }
            if (jobs.Count == 0) break;
            foreach (var job in jobs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++evaluated > MaximumPostings) throw new JobMatchCapacityException();
                var description = profile.RequiredSkills.Count == 0 ? null : projector.Project(job.Provider, job.Description, cancellationToken);
                var posting = new FilterPosting(job.Title, description, job.Remote, job.PublishedAt, job.Salary,
                    job.SalaryMin, job.SalaryMax, job.Currency, job.Period, job.Eligibility, job.Exclusive);
                var result = filter.Evaluate(prepared, posting, now, cancellationToken);
                if (result.Status == "Eligible") eligible++; else if (result.Status == "Reviewable") reviewable++; else excluded++;
                var outcome = await SaveResultAsync(connection, transaction, owner, profileId, profileVersion, job, result, now, cancellationToken);
                if (outcome == 1) created++; else if (outcome == 2) updated++; else unchanged++;
                after = job.Id;
                afterSource = job.SourceId;
            }
        }
        await transaction.CommitAsync(cancellationToken);
        return new(evaluated, created, updated, unchanged, eligible, reviewable, excluded);
    }

    private static async Task<int> SaveResultAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid owner, Guid profileId,
        long profileVersion, MatchRefreshPosting posting, FilterResult result, DateTimeOffset now, CancellationToken cancellationToken)
    {
        const string select = "SELECT id, deleted_at, version FROM job_matches WHERE user_id = @owner AND search_profile_id = @profile AND job_posting_id = @posting ORDER BY deleted_at NULLS FIRST LIMIT 1 FOR UPDATE";
        Guid? id = null; bool deleted = false; long existingVersion = 0;
        await using (var command = new NpgsqlCommand(select, connection, transaction))
        {
            command.Parameters.AddWithValue("owner", owner); command.Parameters.AddWithValue("profile", profileId); command.Parameters.AddWithValue("posting", posting.Id);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken)) { id = reader.GetGuid(0); deleted = !reader.IsDBNull(1); existingVersion = reader.GetInt64(2); }
        }
        if (deleted) return 0;
        const string insert = """
            INSERT INTO job_matches (id, user_id, search_profile_id, job_posting_id, filtering_status, restrictions,
                evaluated_search_profile_version, evaluated_job_posting_version, evaluated_at, created_at, updated_at)
            VALUES (@id, @owner, @profile, @posting, @status, @restrictions, @profile_version, @posting_version, @now, @now, @now)
            """;
        const string update = """
            UPDATE job_matches SET filtering_status = @status, restrictions = @restrictions,
                evaluated_search_profile_version = @profile_version, evaluated_job_posting_version = @posting_version,
                evaluated_at = @now, updated_at = @now, version = version + 1
            WHERE id = @id AND user_id = @owner AND version = @expected_version AND deleted_at IS NULL AND
                (filtering_status <> @status OR restrictions <> @restrictions OR
                 evaluated_search_profile_version <> @profile_version OR evaluated_job_posting_version <> @posting_version)
            """;
        await using var write = new NpgsqlCommand(id is null ? insert : update, connection, transaction);
        write.Parameters.AddWithValue("id", id ?? Guid.NewGuid()); write.Parameters.AddWithValue("owner", owner);
        if (id is null) { write.Parameters.AddWithValue("profile", profileId); write.Parameters.AddWithValue("posting", posting.Id); }
        else write.Parameters.AddWithValue("expected_version", existingVersion);
        write.Parameters.AddWithValue("status", result.Status);
        write.Parameters.AddWithValue("restrictions", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(result.Restrictions));
        write.Parameters.AddWithValue("profile_version", profileVersion); write.Parameters.AddWithValue("posting_version", posting.Version);
        write.Parameters.AddWithValue("now", now);
        var affected = await write.ExecuteNonQueryAsync(cancellationToken);
        return affected == 0 ? 0 : id is null ? 1 : 2;
    }

    private static async Task LockOwnerAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid owner, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT id FROM users WHERE id = @owner AND active FOR UPDATE", connection, transaction);
        command.Parameters.AddWithValue("owner", owner);
        if (await command.ExecuteScalarAsync(cancellationToken) is null) throw new ResourceNotFoundException();
    }

    private static async Task<(FilterProfile Profile, long Version)> GetProfileAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid owner, Guid profileId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT p.target_titles, p.required_skills, p.location, p.remote_only, p.minimum_salary,
                   p.salary_currency, p.salary_period, p.maximum_age_days, p.version
            FROM search_profiles p JOIN resumes r ON r.id = p.resume_id AND r.user_id = p.user_id
            JOIN users u ON u.id = p.user_id
            WHERE p.id = @profile AND p.user_id = @owner AND p.deleted_at IS NULL AND p.is_active
              AND r.deleted_at IS NULL AND u.active
            """;
        await using var command = new NpgsqlCommand(sql + (transaction is null ? "" : " FOR UPDATE OF p, r"), connection, transaction);
        command.Parameters.AddWithValue("profile", profileId); command.Parameters.AddWithValue("owner", owner);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) throw new ResourceNotFoundException();
        return (new(reader.GetFieldValue<string[]>(0), reader.GetFieldValue<string[]>(1), reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.GetBoolean(3), reader.IsDBNull(4) ? null : reader.GetDecimal(4), reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetInt16(7)), reader.GetInt64(8));
    }

    public async Task<IReadOnlyList<JobMatch>> ListAsync(Guid owner, Guid profileId, JobMatchListQuery query, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await GetProfileAsync(connection, null, owner, profileId, cancellationToken);
        return await ReadMatchesAsync(connection, null, owner, profileId, null, query, now, cancellationToken);
    }

    public async Task<JobMatch> DismissAsync(Guid owner, Guid matchId, long expectedVersion, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var utc = now.ToUniversalTime();
        now = new DateTimeOffset(utc.Ticks - utc.Ticks % 10, TimeSpan.Zero);
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await LockOwnerAsync(connection, transaction, owner, cancellationToken);
        var matches = await ReadMatchesAsync(connection, transaction, owner, null, matchId, new(1, 0, null, true), now, cancellationToken);
        if (matches.Count == 0) throw new ResourceNotFoundException();
        var match = matches[0];
        if (match.Version != expectedVersion) throw new OptimisticConcurrencyException();
        if (!match.IsDismissed)
        {
            const string sql = "UPDATE job_matches SET is_dismissed = true, dismissed_at = @now, updated_at = @now, version = version + 1 WHERE id = @id AND user_id = @owner AND version = @version AND deleted_at IS NULL";
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            command.Parameters.AddWithValue("id", matchId); command.Parameters.AddWithValue("owner", owner);
            command.Parameters.AddWithValue("version", expectedVersion); command.Parameters.AddWithValue("now", now);
            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1) throw new OptimisticConcurrencyException();
            match = match with { IsDismissed = true, DismissedAt = now, UpdatedAt = now, Version = match.Version + 1 };
        }
        await transaction.CommitAsync(cancellationToken);
        return match;
    }

    private static async Task<IReadOnlyList<JobMatch>> ReadMatchesAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction,
        Guid owner, Guid? profileId, Guid? matchId, JobMatchListQuery query, DateTimeOffset now, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT m.id, m.search_profile_id, m.job_posting_id, m.version, p.title, p.company, p.location,
                   p.remote, p.published_at, p.salary, p.salary_min, p.salary_max, p.salary_currency,
                   p.salary_period, p.url, s.provider, s.board, m.filtering_status, m.restrictions::text,
                   m.is_dismissed, m.dismissed_at, m.evaluated_at, m.evaluated_search_profile_version,
                   m.evaluated_job_posting_version, m.created_at, m.updated_at, sp.version, p.version, sp.maximum_age_days
            FROM job_matches m
            JOIN search_profiles sp ON sp.id = m.search_profile_id AND sp.user_id = m.user_id
            JOIN resumes r ON r.id = sp.resume_id AND r.user_id = sp.user_id
            JOIN job_postings p ON p.id = m.job_posting_id AND p.user_id = m.user_id
            JOIN job_sources s ON s.id = p.source_id AND s.user_id = p.user_id
            JOIN users u ON u.id = m.user_id
            WHERE m.user_id = @owner AND m.deleted_at IS NULL AND u.active AND sp.deleted_at IS NULL AND sp.is_active
              AND r.deleted_at IS NULL AND p.deleted_at IS NULL AND s.deleted_at IS NULL
              AND (@profile IS NULL OR m.search_profile_id = @profile) AND (@id IS NULL OR m.id = @id)
              AND (@id IS NOT NULL OR (@include_dismissed OR NOT m.is_dismissed))
              AND (@id IS NOT NULL OR ((@status IS NULL AND m.filtering_status IN ('Eligible','Reviewable')) OR m.filtering_status = @status))
            ORDER BY p.created_at DESC, m.id ASC LIMIT @limit OFFSET @offset
            """;
        await using var command = new NpgsqlCommand(sql + (transaction is null ? "" : " FOR UPDATE OF m, sp, r, p, s"), connection, transaction);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("profile", NpgsqlDbType.Uuid, (object?)profileId ?? DBNull.Value);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, (object?)matchId ?? DBNull.Value);
        command.Parameters.AddWithValue("include_dismissed", query.IncludeDismissed);
        command.Parameters.AddWithValue("status", NpgsqlDbType.Varchar, (object?)query.Status ?? DBNull.Value);
        command.Parameters.AddWithValue("limit", query.Limit); command.Parameters.AddWithValue("offset", query.Offset);
        var result = new List<JobMatch>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var published = reader.IsDBNull(8) ? (DateTimeOffset?)null : reader.GetFieldValue<DateTimeOffset>(8);
            var restrictions = JsonSerializer.Deserialize<RestrictionResult[]>(reader.GetString(18)) ?? [];
            var ageOutcome = published is null || published > now ? "Unknown" :
                now - published <= TimeSpan.FromDays(reader.GetInt16(28)) ? "Passed" : "Failed";
            var stale = reader.GetInt64(22) != reader.GetInt64(26) || reader.GetInt64(23) != reader.GetInt64(27) ||
                restrictions.SingleOrDefault(r => r.Criterion == "MaximumAgeDays")?.Outcome != ageOutcome;
            var posting = new JobMatchPostingSummary(reader.GetGuid(2), reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6), reader.IsDBNull(7) ? null : reader.GetBoolean(7), published,
                reader.IsDBNull(9) ? null : reader.GetDecimal(9), reader.IsDBNull(10) ? null : reader.GetDecimal(10),
                reader.IsDBNull(11) ? null : reader.GetDecimal(11), reader.IsDBNull(12) ? null : reader.GetString(12),
                reader.IsDBNull(13) ? null : reader.GetString(13), reader.GetString(14), reader.GetString(15), reader.GetString(16));
            result.Add(new(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetInt64(3), posting,
                reader.GetString(17), restrictions, reader.GetBoolean(19), reader.IsDBNull(20) ? null : reader.GetFieldValue<DateTimeOffset>(20),
                reader.GetFieldValue<DateTimeOffset>(21), reader.GetInt64(22), reader.GetInt64(23), stale,
                reader.GetFieldValue<DateTimeOffset>(24), reader.GetFieldValue<DateTimeOffset>(25)));
        }
        return result;
    }
}
