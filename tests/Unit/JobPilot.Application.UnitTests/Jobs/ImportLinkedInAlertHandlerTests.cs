using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.Jobs;
using JobPilot.Application.UseCases.Jobs.LinkedInAlerts;
using NSubstitute;
using Xunit;

namespace JobPilot.Application.UnitTests.Jobs;

public sealed class ImportLinkedInAlertHandlerTests
{
    [Fact]
    public async Task ValidAlert_DelegatesOwnerParsedInputAndCancellation()
    {
        var owner = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        var alert = Alert([Job()]);
        var parser = Substitute.For<ILinkedInAlertParser>();
        var repository = Substitute.For<ILinkedInAlertRepository>();
        await using var content = new MemoryStream([1]);
        parser.ParseAsync(content, "alert.eml", cancellation.Token).Returns(alert);
        repository.ImportAsync(owner, alert, cancellation.Token).Returns(new LinkedInAlertImportResult(1, false));

        var result = await new ImportLinkedInAlertHandler(parser, repository).HandleAsync(owner, content, "alert.eml", cancellation.Token);

        Assert.Equal(new LinkedInAlertImportResult(1, false), result);
        await repository.Received(1).ImportAsync(owner, alert, cancellation.Token);
    }

    [Fact]
    public async Task AlertWithoutJobs_IsRejectedBeforePersistence()
    {
        var parser = Substitute.For<ILinkedInAlertParser>();
        var repository = Substitute.For<ILinkedInAlertRepository>();
        await using var content = new MemoryStream([1]);
        parser.ParseAsync(content, null, Arg.Any<CancellationToken>()).Returns(Alert([]));

        await Assert.ThrowsAsync<LinkedInAlertNoJobsException>(() =>
            new ImportLinkedInAlertHandler(parser, repository).HandleAsync(Guid.NewGuid(), content, null, default));
        await repository.DidNotReceiveWithAnyArgs().ImportAsync(default, default!, default);
    }

    [Fact]
    public async Task UnavailableRetainedSource_IsSafeNotFound()
    {
        var parser = Substitute.For<ILinkedInAlertParser>();
        var repository = Substitute.For<ILinkedInAlertRepository>();
        var alert = Alert([Job()]);
        await using var content = new MemoryStream([1]);
        parser.ParseAsync(content, null, Arg.Any<CancellationToken>()).Returns(alert);
        repository.ImportAsync(Arg.Any<Guid>(), alert, Arg.Any<CancellationToken>()).Returns((LinkedInAlertImportResult?)null);

        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            new ImportLinkedInAlertHandler(parser, repository).HandleAsync(Guid.NewGuid(), content, null, default));
    }

    private static ParsedLinkedInAlert Alert(IReadOnlyList<ProviderJob> jobs) =>
        new(new string('a', 64), null, null, null, new Dictionary<string, string>(), jobs);

    private static ProviderJob Job() =>
        new("1234567", "Engineer", null, "Alert", null, null, null,
            "https://www.linkedin.com/jobs/view/1234567", new string('b', 64));
}
