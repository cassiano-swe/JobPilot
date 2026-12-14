using FluentValidation.TestHelper;
using JobPilot.Application.UseCases.Resumes;
using Xunit;

namespace JobPilot.Application.UnitTests.Resumes;

public sealed class ResumeValidatorTests
{
    private readonly ResumeValidator validator = new();

    [Theory]
    [InlineData(null, "text")]
    [InlineData("", "text")]
    [InlineData(" ", "text")]
    [InlineData("Resume", null)]
    [InlineData("Resume", "")]
    [InlineData("Resume", " ")]
    public void Validate_MissingRequiredValue_IsInvalid(string? name, string? text) =>
        Assert.False(validator.TestValidate(new ResumeInput(name, text)).IsValid);

    [Fact]
    public void Validate_MaximumBoundaries_AreAccepted()
    {
        var result = validator.TestValidate(new ResumeInput(new string('n', 200), new string('t', ResumeValidator.MaximumTextLength)));
        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_ValuesAboveMaximum_AreRejected()
    {
        var result = validator.TestValidate(new ResumeInput(new string('n', 201), new string('t', ResumeValidator.MaximumTextLength + 1)));
        result.ShouldHaveValidationErrorFor(input => input.Name);
        result.ShouldHaveValidationErrorFor(input => input.Text);
    }
}
