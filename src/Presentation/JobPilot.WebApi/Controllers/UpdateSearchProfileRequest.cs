namespace JobPilot.WebApi.Controllers;

public sealed record UpdateSearchProfileRequest(
    string? Version,
    Guid ResumeId,
    IReadOnlyList<string>? TargetTitles,
    IReadOnlyList<string>? RequiredSkills,
    string? Location,
    bool? RemoteOnly,
    decimal? MinimumSalary,
    string? SalaryCurrency,
    string? SalaryPeriod,
    int? MinimumScore,
    int MaximumAgeDays);
