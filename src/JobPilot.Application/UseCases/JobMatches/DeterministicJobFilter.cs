using System.Text;
using System.Text.RegularExpressions;

namespace JobPilot.Application.UseCases.JobMatches;

public sealed partial class DeterministicJobFilter
{
    public PreparedFilterProfile Prepare(FilterProfile profile, CancellationToken cancellationToken = default) =>
        new(profile, profile.TargetTitles.Select(value => Tokens(value, cancellationToken)).ToArray(),
            profile.RequiredSkills.Select(value => Tokens(value, cancellationToken)).ToArray());

    public FilterResult Evaluate(FilterProfile profile, FilterPosting posting, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        Evaluate(Prepare(profile, cancellationToken), posting, now, cancellationToken);

    public FilterResult Evaluate(PreparedFilterProfile prepared, FilterPosting posting, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var profile = prepared.Profile;
        var title = Tokens(posting.Title, cancellationToken);
        var description = posting.ReliableDescription is null || prepared.Skills.Length == 0
            ? [] : Tokens(posting.ReliableDescription, cancellationToken);
        RestrictionResult[] results =
        [
            Titles(prepared, title, cancellationToken), Skills(prepared, description, cancellationToken), Location(profile, posting),
            Remote(profile, posting), Salary(profile, posting), Age(profile, posting, now)
        ];
        var status = results.Any(r => r.Outcome == "Failed") ? "Excluded" :
            results.Any(r => r.Outcome == "Unknown") ? "Reviewable" : "Eligible";
        return new(status, results);
    }

    private static RestrictionResult Titles(PreparedFilterProfile profile, string[] title, CancellationToken cancellationToken) =>
        profile.Titles.Any(criterion => ContainsPhrase(title, criterion, cancellationToken))
            ? Result("TargetTitles", "Passed", "TITLE_MATCH") : Result("TargetTitles", "Unknown", "TITLE_UNCONFIRMED");

    private static RestrictionResult Skills(PreparedFilterProfile profile, string[] description, CancellationToken cancellationToken)
    {
        if (profile.Skills.Length == 0) return NotApplicable("RequiredSkills");
        return profile.Skills.All(skill => ContainsPhrase(description, skill, cancellationToken))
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
        if (profileLocation is null) return Result("Location", "Unknown", "LOCATION_UNKNOWN");
        if (mapped.Contains("world") || mapped.Contains(profileLocation) || (profileLocation == "br" && mapped.Contains("latam")))
            return Result("Location", "Passed", "LOCATION_MATCH");
        if (posting.IsHiringEligibilityExclusive && (profileLocation is "br" or "us") && mapped.All(x => x is "br" or "us") && mapped.Distinct().Count() == 1)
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
        if (!SupportedCurrencies.Contains(profile.SalaryCurrency ?? "") || !SupportedCurrencies.Contains(posting.SalaryCurrency ?? "")) return Result(criterion, "Unknown", "SALARY_UNKNOWN");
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

    private static bool ContainsPhrase(string[] source, string[] target, CancellationToken cancellationToken)
    {
        if (target.Length == 0 || target.Length > source.Length) return false;
        for (var i = 0; i <= source.Length - target.Length; i++)
        {
            if ((i & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
            var index = 0;
            while (index < target.Length && string.Equals(target[index], source[i + index], StringComparison.OrdinalIgnoreCase)) index++;
            if (index == target.Length) return true;
        }
        return false;
    }

    private static string[] Tokens(string value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tokens = new List<string>();
        foreach (Match match in TokenPattern().Matches(value.Normalize(NormalizationForm.FormC)))
        {
            if ((tokens.Count & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
            tokens.Add(match.Value);
        }
        return tokens.ToArray();
    }

    // Explicit ISO 4217 currency codes; unknown/ambiguous symbols never establish a mismatch.
    private static readonly HashSet<string> SupportedCurrencies = new(
        ("AED AFN ALL AMD ANG AOA ARS AUD AWG AZN BAM BBD BDT BGN BHD BIF BMD BND BOB BOV BRL BSD BTN BWP BYN BZD CAD CDF CHE CHF CHW CLF CLP CNY COP COU CRC CUC CUP CVE CZK DJF DKK DOP DZD EGP ERN ETB EUR FJD FKP GBP GEL GHS GIP GMD GNF GTQ GYD HKD HNL HTG HUF IDR ILS INR IQD IRR ISK JMD JOD JPY KES KGS KHR KMF KPW KRW KWD KYD KZT LAK LBP LKR LRD LSL LYD MAD MDL MGA MKD MMK MNT MOP MRU MUR MVR MWK MXN MXV MYR MZN NAD NGN NIO NOK NPR NZD OMR PAB PEN PGK PHP PKR PLN PYG QAR RON RSD RUB RWF SAR SBD SCR SDG SEK SGD SHP SLE SLL SOS SRD SSP STN SVC SYP SZL THB TJS TMT TND TOP TRY TTD TWD TZS UAH UGX USD USN UYI UYU UYW UZS VED VES VND VUV WST XAF XCD XOF XPF YER ZAR ZMW ZWL").Split(' '), StringComparer.Ordinal);

    private static RestrictionResult Result(string criterion, string outcome, string code) => new(criterion, outcome, code);
    private static RestrictionResult NotApplicable(string criterion) => Result(criterion, "Passed", "NOT_APPLICABLE");

    [GeneratedRegex(@"\.?[\p{L}\p{N}_+#]+(?:\.[\p{L}\p{N}_+#]+)*", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TokenPattern();
}
