using FluentValidation;
using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.JobMatches;
using NSubstitute;
using Xunit;

namespace JobPilot.Application.UnitTests.JobMatches;

public sealed class DismissJobMatchHandlerTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Handle_InvalidVersion_RejectsBeforePersistence(long version)
    {
        var repository = Substitute.For<IJobMatchRepository>();
        var handler = new DismissJobMatchHandler(repository, TimeProvider.System);
        await Assert.ThrowsAsync<ValidationException>(() => handler.HandleAsync(Guid.NewGuid(), Guid.NewGuid(), version, default));
        await repository.DidNotReceiveWithAnyArgs().DismissAsync(default, default, default, default, default);
    }

    [Fact]
    public async Task Handle_ValidRequest_PassesExpectedVersionAndCancellation()
    {
        var repository = Substitute.For<IJobMatchRepository>();
        var owner = Guid.NewGuid();
        var matchId = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        var posting = new JobMatchPostingSummary(Guid.NewGuid(), "Developer", null, null, null, null, null, null, null, null, null, "https://example.test", "greenhouse", "board");
        var expected = new JobMatch(matchId, Guid.NewGuid(), posting.Id, 3, posting, "Eligible", [], true, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, false, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        repository.DismissAsync(owner, matchId, 2, Arg.Any<DateTimeOffset>(), cancellation.Token).Returns(expected);
        var actual = await new DismissJobMatchHandler(repository, TimeProvider.System).HandleAsync(owner, matchId, 2, cancellation.Token);
        Assert.Equal(expected, actual);
        await repository.Received(1).DismissAsync(owner, matchId, 2, Arg.Any<DateTimeOffset>(), cancellation.Token);
    }
}
