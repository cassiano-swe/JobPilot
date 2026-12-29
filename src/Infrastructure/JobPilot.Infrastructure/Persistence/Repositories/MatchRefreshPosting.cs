namespace JobPilot.Infrastructure.Persistence.Repositories;

internal sealed record MatchRefreshPosting(Guid Id, long Version, string? Title, string Description, bool? Remote,
    DateTimeOffset? PublishedAt, decimal? Salary, decimal? SalaryMin, decimal? SalaryMax, string? Currency,
    string? Period, string[]? Eligibility, bool Exclusive, string Provider, Guid SourceId);
