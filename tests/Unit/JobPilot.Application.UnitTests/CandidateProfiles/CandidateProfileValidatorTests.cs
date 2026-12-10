using JobPilot.Application.UseCases.CandidateProfiles;
using Xunit;

namespace JobPilot.Application.UnitTests.CandidateProfiles;

public sealed class CandidateProfileValidatorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingName_IsInvalid(string? name)
    {
        var result = new CandidateProfileValidator().Validate(new CandidateProfileInput(name, null, null, null));
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_MaximumLengths_AreAccepted()
    {
        var result = new CandidateProfileValidator().Validate(new CandidateProfileInput(new string('n', 200), new string('h', 200), new string('l', 200), new string('s', 4000)));
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Validate_OverlongField_IsInvalid(int field)
    {
        var input = new CandidateProfileInput(field == 0 ? new string('n', 201) : "Name", field == 1 ? new string('h', 201) : null, field == 2 ? new string('l', 201) : null, field == 3 ? new string('s', 4001) : null);
        var result = new CandidateProfileValidator().Validate(input);
        Assert.False(result.IsValid);
    }
}
