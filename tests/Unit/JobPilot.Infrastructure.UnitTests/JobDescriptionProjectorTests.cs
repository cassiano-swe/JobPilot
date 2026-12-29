using JobPilot.Infrastructure.Jobs;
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
