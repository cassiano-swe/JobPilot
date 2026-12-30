namespace JobPilot.Infrastructure.Persistence.Repositories;

internal sealed record MergedJobMetadata(string? Company, string? Location, bool? Remote, DateTimeOffset? PublishedAt,
    decimal? Salary, string? Currency, string? Period, decimal? SalaryMin, decimal? SalaryMax,
    string[]? Eligibility, bool? EligibilityExclusive, string ContentHash);
