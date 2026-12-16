namespace JobPilot.Application.UseCases.SearchProfiles;

public static class SearchProfileNormalizer
{
    public static SearchProfileInput Normalize(SearchProfileInput input) => input with
    {
        TargetTitles = NormalizeItems(input.TargetTitles),
        RequiredSkills = NormalizeItems(input.RequiredSkills),
        Location = string.IsNullOrWhiteSpace(input.Location) ? null : input.Location.Trim(),
        SalaryCurrency = input.SalaryCurrency?.Trim().ToUpperInvariant(),
        SalaryPeriod = input.SalaryPeriod?.Trim().ToLowerInvariant()
    };

    private static IReadOnlyList<string> NormalizeItems(IReadOnlyList<string>? items) =>
        items is null
            ? []
            : items.Select(item => item?.Trim() ?? string.Empty)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
}
