using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using JobPilot.Application.UseCases.Jobs;
using Npgsql;
using NpgsqlTypes;

namespace JobPilot.Infrastructure.Persistence.Repositories;

internal static class JobMetadataMerger
{
    public static async Task<MergedJobMetadata> MergeAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid owner, Guid source, ProviderJob job, CancellationToken cancellationToken)
    {
        string? company = null, location = null, currency = null, period = null;
        bool? remote = null, exclusive = null;
        DateTimeOffset? published = null;
        decimal? salary = null, min = null, max = null;
        string[]? eligibility = null;
        const string sql = """
            SELECT location, remote, published_at, salary, salary_currency, salary_period, salary_min, salary_max,
                   hiring_eligibility, hiring_eligibility_exclusive, company
            FROM job_postings WHERE user_id = @owner AND source_id = @source AND external_id = @external
            """;
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            command.Parameters.AddWithValue("owner", owner); command.Parameters.AddWithValue("source", source);
            command.Parameters.AddWithValue("external", job.ExternalId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                location = reader.IsDBNull(0) ? null : reader.GetString(0);
                remote = reader.IsDBNull(1) ? null : reader.GetBoolean(1);
                published = reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2);
                salary = reader.IsDBNull(3) ? null : reader.GetDecimal(3);
                currency = reader.IsDBNull(4) ? null : reader.GetString(4);
                period = reader.IsDBNull(5) ? null : reader.GetString(5);
                min = reader.IsDBNull(6) ? null : reader.GetDecimal(6);
                max = reader.IsDBNull(7) ? null : reader.GetDecimal(7);
                eligibility = reader.IsDBNull(8) ? null : reader.GetFieldValue<string[]>(8);
                exclusive = reader.IsDBNull(9) ? null : reader.GetBoolean(9);
                company = reader.IsDBNull(10) ? null : reader.GetString(10);
            }
        }
        var normalized = job.Normalized;
        if (normalized?.CompanyObserved == true || job.Company is not null) company = job.Company;
        if (normalized?.LocationObserved == true) location = normalized.Location;
        if (normalized?.RemoteObserved == true || job.Remote is not null) remote = job.Remote;
        if (normalized?.PublishedAtObserved == true || job.PublishedAt is not null) published = job.PublishedAt;
        // Components may only be compared when supplied together by the same observation.
        if (normalized?.SalaryObserved == true || normalized?.SalaryCurrencyObserved == true ||
            normalized?.SalaryPeriodObserved == true || job.Salary is not null)
        {
            salary = job.Salary; min = normalized?.SalaryMin; max = normalized?.SalaryMax;
            currency = normalized?.SalaryCurrencyObserved == true ? normalized.SalaryCurrency : null;
            period = normalized?.SalaryPeriodObserved == true ? normalized.SalaryPeriod : null;
        }
        if (normalized?.EligibilityObserved == true)
        {
            eligibility = normalized.HiringEligibility?.OrderBy(x => x, StringComparer.Ordinal).ToArray();
            exclusive = normalized.HiringEligibilityExclusive;
        }
        if (published is { } value)
        {
            var utc = value.ToUniversalTime();
            published = new DateTimeOffset(utc.Ticks - utc.Ticks % 10, TimeSpan.Zero);
        }
        var metadata = (job.Metadata ?? new Dictionary<string, string>()).OrderBy(x => x.Key, StringComparer.Ordinal).ToArray();
        var canonical = JsonSerializer.Serialize(new
        {
            job.ExternalId,
            job.Title,
            company,
            job.Description,
            job.Url,
            Metadata = metadata,
            location,
            remote,
            published,
            salary = Fixed(salary),
            currency,
            period,
            min = Fixed(min),
            max = Fixed(max),
            eligibility,
            exclusive
        });
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        return new(company, location, remote, published, salary, currency, period, min, max, eligibility, exclusive, hash);
    }

    private static string? Fixed(decimal? value) => value?.ToString("0.00", CultureInfo.InvariantCulture);
    public static void AddParameters(NpgsqlCommand command, MergedJobMetadata value)
    {
        command.Parameters.AddWithValue("location", NpgsqlDbType.Varchar, (object?)value.Location ?? DBNull.Value);
        command.Parameters.AddWithValue("currency", NpgsqlDbType.Varchar, (object?)value.Currency ?? DBNull.Value);
        command.Parameters.AddWithValue("period", NpgsqlDbType.Varchar, (object?)value.Period ?? DBNull.Value);
        command.Parameters.AddWithValue("min", NpgsqlDbType.Numeric, (object?)value.SalaryMin ?? DBNull.Value);
        command.Parameters.AddWithValue("max", NpgsqlDbType.Numeric, (object?)value.SalaryMax ?? DBNull.Value);
        command.Parameters.AddWithValue("eligibility", NpgsqlDbType.Array | NpgsqlDbType.Varchar, (object?)value.Eligibility ?? DBNull.Value);
        command.Parameters.AddWithValue("exclusive", NpgsqlDbType.Boolean, (object?)value.EligibilityExclusive ?? DBNull.Value);
    }

}
