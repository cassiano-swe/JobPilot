namespace JobPilot.Application.UseCases.JobMatches;

public sealed record FilterProfile(IReadOnlyList<string> TargetTitles, IReadOnlyList<string> RequiredSkills,
    string? Location, bool RemoteOnly, decimal? MinimumSalary, string? SalaryCurrency,
    string? SalaryPeriod, int MaximumAgeDays);
