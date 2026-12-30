using JobPilot.Application.UseCases.JobMatches;
using Xunit;

namespace JobPilot.Application.UnitTests.JobMatches;

public sealed class DeterministicJobFilterTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly FilterProfile Profile = new(["Senior .NET Developer"], ["C#"], null, false, 5000, "USD", "month", 30);
    private static readonly FilterPosting Posting = new("Senior .NET Developer - Remote", "C#", true, Now.AddDays(-30), 6000, null, null, "USD", "month", null);
    private readonly DeterministicJobFilter filter = new();

    [Fact]
    public void Evaluate_MatchingEvidence_ReturnsEligible()
    {
        var result = filter.Evaluate(Profile, Posting, Now);
        Assert.Equal("Eligible", result.Status);
        Assert.Equal(6, result.Restrictions.Count);
    }

    [Theory]
    [InlineData("EUR", "month", 7000, "Failed", "SALARY_CURRENCY_MISMATCH")]
    [InlineData("USD", "hour", 60, "Unknown", "SALARY_PERIOD_UNKNOWN_OR_DIFFERENT")]
    [InlineData("USD", "month", 4999.99, "Failed", "SALARY_BELOW_MINIMUM")]
    [InlineData(null, "month", 6000, "Unknown", "SALARY_UNKNOWN")]
    public void Evaluate_SalaryEvidence_UsesExplicitComparisons(string? currency, string period, double amount, string outcome, string code)
    {
        var result = filter.Evaluate(Profile, Posting with { SalaryCurrency = currency, SalaryPeriod = period, Salary = (decimal)amount }, Now);
        Assert.Contains(result.Restrictions, r => r.Criterion == "MinimumSalary" && r.Outcome == outcome && r.Code == code);
    }

    [Theory]
    [InlineData(4500, 7000, "Unknown", "SALARY_RANGE_OVERLAP")]
    [InlineData(5000, 7000, "Passed", "SALARY_MATCH")]
    [InlineData(3000, 4999, "Failed", "SALARY_BELOW_MINIMUM")]
    public void Evaluate_ClosedRange_UsesBothBounds(int min, int max, string outcome, string code)
    {
        var result = filter.Evaluate(Profile, Posting with { Salary = null, SalaryMin = min, SalaryMax = max }, Now);
        Assert.Contains(result.Restrictions, r => r.Criterion == "MinimumSalary" && r.Outcome == outcome && r.Code == code);
    }

    [Theory]
    [InlineData("Java", "JavaScript")]
    [InlineData("SQL", "PostgreSQL")]
    [InlineData("C", "C#")]
    public void Evaluate_Substrings_DoNotConfirmSkills(string skill, string description)
    {
        var result = filter.Evaluate(Profile with { RequiredSkills = [skill] }, Posting with { ReliableDescription = description }, Now);
        Assert.Contains(result.Restrictions, r => r.Code == "SKILLS_UNCONFIRMED");
    }

    [Fact]
    public void Evaluate_FailureAndUnknown_FailureWinsAndAllResultsRemain()
    {
        var result = filter.Evaluate(Profile, Posting with { Title = "Other", SalaryCurrency = "EUR", PublishedAt = Now.AddDays(1) }, Now);
        Assert.Equal("Excluded", result.Status);
        Assert.Contains(result.Restrictions, r => r.Code == "TITLE_UNCONFIRMED");
        Assert.Contains(result.Restrictions, r => r.Code == "AGE_UNKNOWN");
        Assert.Equal(6, result.Restrictions.Count);
    }
    [Theory]
    [InlineData("Brazil", "BR", "LOCATION_MATCH")]
    [InlineData("Brazil", "LATAM", "LOCATION_MATCH")]
    [InlineData("Brazil", "Worldwide", "LOCATION_MATCH")]
    [InlineData("Brazil", "Remote — Brazil", "LOCATION_MATCH")]
    [InlineData("Brazil", "Remote — LATAM", "LOCATION_MATCH")]
    [InlineData("Brazil", "Remote - Worldwide", "LOCATION_MATCH")]
    [InlineData("Brazil", "US", "LOCATION_MISMATCH")]
    [InlineData("Paris", "US", "LOCATION_UNKNOWN")]
    public void Evaluate_ExplicitGeography_UsesConservativeMapping(string location, string eligibility, string code)
    {
        var result = filter.Evaluate(Profile with { Location = location }, Posting with { HiringEligibility = [eligibility], IsHiringEligibilityExclusive = true }, Now);
        Assert.Contains(result.Restrictions, r => r.Code == code);
    }

    [Fact]
    public void Evaluate_ConflictingGeography_IsUnknown()
    {
        var result = filter.Evaluate(Profile with { Location = "Brazil" }, Posting with { HiringEligibility = ["BR", "US"] }, Now);
        Assert.Contains(result.Restrictions, r => r.Code == "LOCATION_UNKNOWN");
    }

    [Fact]
    public void Evaluate_AgeBoundary_IsInclusive()
    {
        var boundary = filter.Evaluate(Profile, Posting, Now);
        var older = filter.Evaluate(Profile, Posting with { PublishedAt = Now.AddDays(-30).AddTicks(-1) }, Now);
        Assert.Contains(boundary.Restrictions, r => r.Code == "AGE_MATCH");
        Assert.Contains(older.Restrictions, r => r.Code == "AGE_EXCEEDED");
    }

    [Theory]
    [InlineData(".NET", ".NET")]
    [InlineData("C#", "C#")]
    [InlineData("C++", "C++")]
    [InlineData("Node.js", "Node.js")]
    public void Evaluate_SpecialSkillTokens_ConfirmExactEvidence(string skill, string description)
    {
        var result = filter.Evaluate(Profile with { RequiredSkills = [skill] }, Posting with { ReliableDescription = description }, Now);
        Assert.Contains(result.Restrictions, r => r.Code == "SKILLS_MATCH");
    }
    [Theory]
    [InlineData(true, "LOCATION_MISMATCH")]
    [InlineData(false, "LOCATION_UNKNOWN")]
    public void Evaluate_LocationMismatchRequiresExclusiveEvidence(bool exclusive, string code)
    {
        var result = filter.Evaluate(Profile with { Location = "Brazil" }, Posting with { HiringEligibility = ["US"], IsHiringEligibilityExclusive = exclusive }, Now);
        Assert.Contains(result.Restrictions, r => r.Code == code);
    }

    [Fact]
    public void Evaluate_OfficeLocationWithoutHiringEvidence_IsUnknown()
    {
        var result = filter.Evaluate(Profile with { Location = "Brazil" }, Posting with { HiringEligibility = null }, Now);
        Assert.Contains(result.Restrictions, r => r.Code == "LOCATION_UNKNOWN");
    }

    [Theory]
    [InlineData("???", "Worldwide", "LOCATION_UNKNOWN")]
    [InlineData("Brazil", "Worldwide", "LOCATION_MATCH")]
    [InlineData("Brazil", "Remote — Brazil", "LOCATION_MATCH")]
    [InlineData("Brazil", "Remote — LATAM", "LOCATION_MATCH")]
    [InlineData("Brazil", "Remote - Worldwide", "LOCATION_MATCH")]
    [InlineData("Paris", "Paris", "LOCATION_MATCH")]
    [InlineData("Paris", "Remote — Paris", "LOCATION_MATCH")]
    public void Evaluate_WorldwideRequiresKnownLocationOrExactLabel(string location, string evidence, string code)
    {
        var result = filter.Evaluate(Profile with { Location = location }, Posting with { HiringEligibility = [evidence] }, Now);
        Assert.Contains(result.Restrictions, r => r.Code == code);
    }

    [Theory]
    [InlineData("EUR", "SALARY_CURRENCY_MISMATCH")]
    [InlineData("BRL", "SALARY_CURRENCY_MISMATCH")]
    [InlineData("XCG", "SALARY_CURRENCY_MISMATCH")]
    [InlineData("ANG", "SALARY_UNKNOWN")]
    [InlineData("BGN", "SALARY_UNKNOWN")]
    [InlineData("XXX", "SALARY_UNKNOWN")]
    [InlineData("ZZZ", "SALARY_UNKNOWN")]
    [InlineData("$", "SALARY_UNKNOWN")]
    public void Evaluate_OnlyRecognizedCurrenciesCanExclude(string currency, string code)
    {
        var result = filter.Evaluate(Profile, Posting with { SalaryCurrency = currency }, Now);
        Assert.Contains(result.Restrictions, r => r.Code == code);
    }

    [Theory]
    [InlineData(true, true, "REMOTE_MATCH")]
    [InlineData(true, false, "REMOTE_REQUIRED")]
    [InlineData(true, null, "REMOTE_UNKNOWN")]
    [InlineData(false, false, "NOT_APPLICABLE")]
    public void Evaluate_RemoteOnly_UsesExplicitEvidence(bool required, bool? remote, string code)
    {
        var result = filter.Evaluate(Profile with { RemoteOnly = required }, Posting with { Remote = remote }, Now);
        Assert.Contains(result.Restrictions, r => r.Criterion == "RemoteOnly" && r.Code == code);
    }

    [Theory]
    [InlineData(5000.0, null, null, "SALARY_MATCH")]
    [InlineData(null, 1000.0, null, "SALARY_UNKNOWN")]
    [InlineData(null, null, 6000.0, "SALARY_UNKNOWN")]
    [InlineData(null, 7000.0, 6000.0, "SALARY_UNKNOWN")]
    public void Evaluate_SalaryBoundaryAndInvalidRanges(double? salary, double? min, double? max, string code)
    {
        var result = filter.Evaluate(Profile, Posting with { Salary = (decimal?)salary, SalaryMin = (decimal?)min, SalaryMax = (decimal?)max }, Now);
        Assert.Contains(result.Restrictions, r => r.Code == code);
    }

    [Fact]
    public void Evaluate_OptionalCriteriaAndUnknownAge_AreReviewable()
    {
        var result = filter.Evaluate(Profile with { RequiredSkills = [], MinimumSalary = null }, Posting with { PublishedAt = null }, Now);
        Assert.Equal("Reviewable", result.Status);
        Assert.Contains(result.Restrictions, r => r.Code == "AGE_UNKNOWN");
        Assert.Contains(result.Restrictions, r => r.Criterion == "RequiredSkills" && r.Code == "NOT_APPLICABLE");
        Assert.Contains(result.Restrictions, r => r.Criterion == "MinimumSalary" && r.Code == "NOT_APPLICABLE");
    }

    [Fact]
    public void Evaluate_MultipleCriteriaAndUnicode_MatchNormalizedTokens()
    {
        var profile = Profile with { TargetTitles = ["Other", "SÉNIOR .net developer"], RequiredSkills = ["C#", "SQL"] };
        var posting = Posting with { Title = "Se\u0301nior   .NET Developer - Remote", ReliableDescription = "C# and SQL" };
        Assert.Equal("Eligible", filter.Evaluate(profile, posting, Now).Status);
    }

    [Fact]
    public void Evaluate_RepresentativeLongDescriptionAndPreparedCriteria_RemainsCorrect()
    {
        var profile = Profile with { RequiredSkills = Enumerable.Range(0, 50).Select(i => $"skill{i}").ToArray() };
        var description = string.Concat(Enumerable.Repeat("unrelated ", 19000)) + string.Join(" ", profile.RequiredSkills);
        var prepared = filter.Prepare(profile);
        Assert.Equal("Eligible", filter.Evaluate(prepared, Posting with { ReliableDescription = description }, Now).Status);
    }

    [Fact]
    public void Evaluate_CancelledOperation_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => filter.Evaluate(Profile, Posting, Now, cancellation.Token));
    }
    [Fact]
    public void Evaluate_UnrecognizedProfileCurrency_IsUnknown()
    {
        var result = filter.Evaluate(Profile with { SalaryCurrency = "ZZZ" }, Posting, Now);
        Assert.Contains(result.Restrictions, r => r.Code == "SALARY_UNKNOWN");
    }

}
