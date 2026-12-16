namespace JobPilot.Application.UseCases.SearchProfiles;

public sealed record SearchProfile(
    Guid Id,
    long Version,
    Guid ResumeId,
    IReadOnlyList<string> TargetTitles,
    IReadOnlyList<string> RequiredSkills,
    string? Location,
    bool RemoteOnly,
    decimal? MinimumSalary,
    string? SalaryCurrency,
    string? SalaryPeriod,
    int MinimumScore,
    int MaximumAgeDays,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
