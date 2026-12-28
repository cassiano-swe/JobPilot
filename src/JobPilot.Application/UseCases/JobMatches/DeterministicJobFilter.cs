using System.Text;
using System.Text.RegularExpressions;

namespace JobPilot.Application.UseCases.JobMatches;

public sealed partial class DeterministicJobFilter
{
    public FilterResult Evaluate(FilterProfile profile, FilterPosting posting, DateTimeOffset now)
    {
        RestrictionResult[] results =
        [
            Titles(profile, posting), Skills(profile, posting), Location(profile, posting),
            Remote(profile, posting), Salary(profile, posting), Age(profile, posting, now)
        ];
        var status = results.Any(r => r.Outcome == "Failed") ? "Excluded" :
            results.Any(r => r.Outcome == "Unknown") ? "Reviewable" : "Eligible";
        return new(status, results);
    }

    private static RestrictionResult Titles(FilterProfile profile, FilterPosting posting) =>
        profile.TargetTitles.Any(title => ContainsPhrase(posting.Title, title))
            ? Result("TargetTitles", "Passed", "TITLE_MATCH") : Result("TargetTitles", "Unknown", "TITLE_UNCONFIRMED");

    private static RestrictionResult Skills(FilterProfile profile, FilterPosting posting)
    {
        if (profile.RequiredSkills.Count == 0) return NotApplicable("RequiredSkills");
        return posting.ReliableDescription is not null && profile.RequiredSkills.All(skill => ContainsPhrase(posting.ReliableDescription, skill))
            ? Result("RequiredSkills", "Passed", "SKILLS_MATCH") : Result("RequiredSkills", "Unknown", "SKILLS_UNCONFIRMED");
    }

    private static RestrictionResult Location(FilterProfile profile, FilterPosting posting)
    {
        if (string.IsNullOrWhiteSpace(profile.Location)) return NotApplicable("Location");
        if (posting.HiringEligibility is not { Count: > 0 } labels) return Result("Location", "Unknown", "LOCATION_UNKNOWN");
        if (labels.Count == 1 && string.Equals(labels[0].Trim().Normalize(NormalizationForm.FormC), profile.Location.Trim().Normalize(NormalizationForm.FormC), StringComparison.OrdinalIgnoreCase))
            return Result("Location", "Passed", "LOCATION_MATCH");
        var profileLocation = Geography(profile.Location);
        var mapped = labels.Select(Geography).ToArray();
        if (mapped.Any(x => x is null)) return Result("Location", "Unknown", "LOCATION_UNKNOWN");
        if (mapped.Distinct().Count() > 1) return Result("Location", "Unknown", "LOCATION_UNKNOWN");
        if (mapped.Contains("world") || (profileLocation is not null && mapped.Contains(profileLocation)) || (profileLocation == "br" && mapped.Contains("latam")))
            return Result("Location", "Passed", "LOCATION_MATCH");
        if (profileLocation is "br" or "us" && mapped.All(x => x is "br" or "us") && mapped.Distinct().Count() == 1)
            return Result("Location", "Failed", "LOCATION_MISMATCH");
        return Result("Location", "Unknown", "LOCATION_UNKNOWN");
    }

    private static string? Geography(string value) => value.Trim().Normalize(NormalizationForm.FormC).ToUpperInvariant() switch
    {
        "BRAZIL" or "BRASIL" or "BR" => "br",
        "UNITED STATES" or "USA" or "US" => "us",
        "LATIN AMERICA" or "LATAM" => "latam",
        "WORLDWIDE" or "GLOBAL" or "ANYWHERE" => "world",
        _ => null
    };

    private static RestrictionResult Remote(FilterProfile profile, FilterPosting posting)
    {
        if (!profile.RemoteOnly) return NotApplicable("RemoteOnly");
        return posting.Remote switch
        {
            true => Result("RemoteOnly", "Passed", "REMOTE_MATCH"),
            false => Result("RemoteOnly", "Failed", "REMOTE_REQUIRED"),
            null => Result("RemoteOnly", "Unknown", "REMOTE_UNKNOWN")
        };
    }

    private static RestrictionResult Salary(FilterProfile profile, FilterPosting posting)
    {
        const string criterion = "MinimumSalary";
        if (profile.MinimumSalary is not decimal minimum) return NotApplicable(criterion);
        if (string.IsNullOrEmpty(posting.SalaryCurrency)) return Result(criterion, "Unknown", "SALARY_UNKNOWN");
        if (!string.Equals(profile.SalaryCurrency, posting.SalaryCurrency, StringComparison.Ordinal))
            return Result(criterion, "Failed", "SALARY_CURRENCY_MISMATCH");
        if (string.IsNullOrEmpty(posting.SalaryPeriod) || !string.Equals(profile.SalaryPeriod, posting.SalaryPeriod, StringComparison.Ordinal))
            return Result(criterion, "Unknown", "SALARY_PERIOD_UNKNOWN_OR_DIFFERENT");
        if (posting.Salary is > 0 && posting.SalaryMin is null && posting.SalaryMax is null)
            return posting.Salary >= minimum ? Result(criterion, "Passed", "SALARY_MATCH") : Result(criterion, "Failed", "SALARY_BELOW_MINIMUM");
        if (posting.Salary is null && posting.SalaryMin is > 0 && posting.SalaryMax >= posting.SalaryMin)
        {
            if (posting.SalaryMin >= minimum) return Result(criterion, "Passed", "SALARY_MATCH");
            if (posting.SalaryMax < minimum) return Result(criterion, "Failed", "SALARY_BELOW_MINIMUM");
            return Result(criterion, "Unknown", "SALARY_RANGE_OVERLAP");
        }
        return Result(criterion, "Unknown", "SALARY_UNKNOWN");
    }

    private static RestrictionResult Age(FilterProfile profile, FilterPosting posting, DateTimeOffset now)
    {
        const string criterion = "MaximumAgeDays";
        if (posting.PublishedAt is not { } published || published > now) return Result(criterion, "Unknown", "AGE_UNKNOWN");
        return now - published <= TimeSpan.FromDays(profile.MaximumAgeDays)
            ? Result(criterion, "Passed", "AGE_MATCH") : Result(criterion, "Failed", "AGE_EXCEEDED");
    }

    private static bool ContainsPhrase(string text, string phrase)
    {
        var source = Tokens(text);
        var target = Tokens(phrase);
        if (target.Length == 0 || target.Length > source.Length) return false;
        for (var i = 0; i <= source.Length - target.Length; i++)
            if (target.Select((token, index) => string.Equals(token, source[i + index], StringComparison.OrdinalIgnoreCase)).All(equal => equal)) return true;
        return false;
    }

    private static string[] Tokens(string value) => TokenPattern().Matches(value.Normalize(NormalizationForm.FormC))
        .Select(match => match.Value).ToArray();

    private static RestrictionResult Result(string criterion, string outcome, string code) => new(criterion, outcome, code);
    private static RestrictionResult NotApplicable(string criterion) => Result(criterion, "Passed", "NOT_APPLICABLE");

    [GeneratedRegex(@"\.?[\p{L}\p{N}_+#]+(?:\.[\p{L}\p{N}_+#]+)*", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TokenPattern();
}
