using FluentValidation.TestHelper;
using JobPilot.Application.UseCases.SearchProfiles;
using Xunit;

namespace JobPilot.Application.UnitTests.SearchProfiles;

public sealed class SearchProfileValidatorTests
{
    private readonly SearchProfileValidator validator = new();

    [Fact]
    public void ValidInput_Passes()
    {
        var result = validator.TestValidate(Valid());
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void TitlesScoreAgeAndResume_AreBounded()
    {
        var input = Valid() with { ResumeId = Guid.Empty, TargetTitles = [], MinimumScore = 101, MaximumAgeDays = 0 };
        var result = validator.TestValidate(input);
        result.ShouldHaveValidationErrorFor(value => value.ResumeId);
        result.ShouldHaveValidationErrorFor(value => value.TargetTitles);
        result.ShouldHaveValidationErrorFor(value => value.MinimumScore);
        result.ShouldHaveValidationErrorFor(value => value.MaximumAgeDays);
    }

    [Theory]
    [InlineData(null, "USD", "year")]
    [InlineData(100, null, "year")]
    [InlineData(100, "US", "year")]
    [InlineData(100, "USD", "week")]
    public void SalaryFields_MustBeCompleteAndValid(int? salary, string? currency, string? period)
    {
        decimal? amount = salary;
        var result = validator.TestValidate(Valid() with { MinimumSalary = amount, SalaryCurrency = currency, SalaryPeriod = period });
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Normalizer_TrimsDeduplicatesAndCanonicalizes()
    {
        var normalized = SearchProfileNormalizer.Normalize(Valid() with
        {
            TargetTitles = [" Engineer ", "engineer"],
            RequiredSkills = [" C# ", "c#"],
            Location = " Brazil ",
            SalaryCurrency = " usd ",
            SalaryPeriod = " YEAR "
        });
        Assert.Equal(["Engineer"], normalized.TargetTitles);
        Assert.Equal(["C#"], normalized.RequiredSkills);
        Assert.Equal("Brazil", normalized.Location);
        Assert.Equal("USD", normalized.SalaryCurrency);
        Assert.Equal("year", normalized.SalaryPeriod);
    }

    private static SearchProfileInput Valid() => new(Guid.NewGuid(), ["Engineer"], ["C#"], "Brazil", true, 100_000, "USD", "year", 70, 30);
}
