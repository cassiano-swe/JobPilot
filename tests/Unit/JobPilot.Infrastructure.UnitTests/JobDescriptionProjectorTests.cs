using JobPilot.Infrastructure.Jobs;
using JobPilot.Application.UseCases.JobMatches;
using Xunit;

namespace JobPilot.Infrastructure.UnitTests;

public sealed class JobDescriptionProjectorTests
{
    private readonly JobDescriptionProjector projector = new();

    [Fact]
    public void Project_JobSpecificSafeMarkup_ReturnsVisibleText()
    {
        var text = projector.Project("greenhouse", "<p>Build with <strong>C#</strong> and SQL.</p>", default);
        Assert.NotNull(text);
        Assert.Contains("C#", text);
        Assert.Contains("SQL", text);
    }

    [Theory]
    [InlineData("<p>Postgre<strong>SQL</strong></p>", "SQL", "SKILLS_UNCONFIRMED")]
    [InlineData("<p>Java<b>Script</b></p>", "Java", "SKILLS_UNCONFIRMED")]
    [InlineData("<p>Java <b>SQL</b></p>", "SQL", "SKILLS_MATCH")]
    [InlineData("<div>Java</div><div>SQL</div>", "SQL", "SKILLS_MATCH")]
    public void Project_InlineAndBlockBoundaries_PreserveVisibleTokens(string html, string skill, string expected)
    {
        var description = projector.Project("greenhouse", html, default);
        var now = DateTimeOffset.UtcNow;
        var result = new DeterministicJobFilter().Evaluate(
            new FilterProfile(["Developer"], [skill], null, false, null, null, null, 30),
            new FilterPosting("Developer", description, null, now, null, null, null, null, null, null), now);
        Assert.Contains(result.Restrictions, r => r.Code == expected);
    }

    [Theory]
    [InlineData("<p style='display:none'>C#</p>")]
    [InlineData("<script>C#</script>")]
    [InlineData("<span hidden='hidden'>SQL</span>")]
    [InlineData("<a href='https://example.test/C#'>developer</a>")]
    [InlineData("<!DOCTYPE x [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><p>&x;</p>")]
    [InlineData("<p>broken")]
    public void Project_UntrustedOrAmbiguousMarkup_ReturnsUnknown(string description)
    {
        Assert.Null(projector.Project("greenhouse", description, default));
    }

    [Fact]
    public void Project_LinkedInSyntheticDescription_IsNeverEvidence()
    {
        Assert.Null(projector.Project("linkedin-alert", "C# job alert", default));
    }

    [Fact]
    public void Project_Cancelled_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => projector.Project("greenhouse", "text", cancellation.Token));
    }
}
