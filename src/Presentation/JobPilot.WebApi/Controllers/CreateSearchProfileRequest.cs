namespace JobPilot.WebApi.Controllers;

public sealed record CreateSearchProfileRequest(
    Guid ResumeId,
    IReadOnlyList<string>? TargetTitles,
    IReadOnlyList<string>? RequiredSkills,
    string? Location,
    bool? RemoteOnly,
    decimal? MinimumSalary,
    string? SalaryCurrency,
    string? SalaryPeriod,
    int? MinimumScore,
    int MaximumAgeDays,
    bool? IsActive);
