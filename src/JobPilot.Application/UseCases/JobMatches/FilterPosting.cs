namespace JobPilot.Application.UseCases.JobMatches;

public sealed record FilterPosting(string? Title, string? ReliableDescription, bool? Remote,
    DateTimeOffset? PublishedAt, decimal? Salary, decimal? SalaryMin, decimal? SalaryMax,
    string? SalaryCurrency, string? SalaryPeriod, IReadOnlyList<string>? HiringEligibility, bool IsHiringEligibilityExclusive = false);
