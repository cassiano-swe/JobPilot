namespace JobPilot.Application.UseCases.JobMatches;

public sealed record JobMatchPostingSummary(Guid Id, string Title, string? Company, string? Location,
    bool? Remote, DateTimeOffset? PublishedAt, decimal? Salary, decimal? SalaryMin, decimal? SalaryMax,
    string? SalaryCurrency, string? SalaryPeriod, string Url, string Provider, string Board);
