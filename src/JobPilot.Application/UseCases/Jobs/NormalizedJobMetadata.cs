namespace JobPilot.Application.UseCases.Jobs;

/// <summary>Explicitly observed source fields; absent observations must not erase prior evidence.</summary>
public sealed record NormalizedJobMetadata(
    string? Location = null, bool LocationObserved = false,
    string? SalaryCurrency = null, string? SalaryPeriod = null, decimal? SalaryMin = null,
    decimal? SalaryMax = null, bool SalaryObserved = false,
    IReadOnlyList<string>? HiringEligibility = null, bool? HiringEligibilityExclusive = null,
    bool EligibilityObserved = false, bool RemoteObserved = false, bool PublishedAtObserved = false,
    bool SalaryCurrencyObserved = false, bool SalaryPeriodObserved = false, bool CompanyObserved = false);
