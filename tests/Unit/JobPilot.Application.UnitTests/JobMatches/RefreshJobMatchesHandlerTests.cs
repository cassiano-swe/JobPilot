using FluentValidation;
using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.JobMatches;
using NSubstitute;
using Xunit;

namespace JobPilot.Application.UnitTests.JobMatches;

public sealed class RefreshJobMatchesHandlerTests
{
    [Fact]
    public async Task Handle_ValidRequest_PropagatesIdentityAndCancellation()
    {
        var repository = Substitute.For<IJobMatchRepository>();
        var owner = Guid.NewGuid();
        var profile = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        var expected = new JobMatchRefreshResult(1, 1, 0, 0, 1, 0, 0);
        repository.RefreshAsync(owner, profile, Arg.Any<DateTimeOffset>(), cancellation.Token).Returns(expected);
        var result = await new RefreshJobMatchesHandler(repository, TimeProvider.System).HandleAsync(owner, profile, cancellation.Token);
        Assert.Equal(expected, result);
        await repository.Received(1).RefreshAsync(owner, profile, Arg.Any<DateTimeOffset>(), cancellation.Token);
    }

    [Fact]
    public async Task Handle_EmptyProfile_RejectsBeforePersistence()
    {
        var repository = Substitute.For<IJobMatchRepository>();
        await Assert.ThrowsAsync<ValidationException>(() => new RefreshJobMatchesHandler(repository, TimeProvider.System).HandleAsync(Guid.NewGuid(), Guid.Empty, default));
        await repository.DidNotReceiveWithAnyArgs().RefreshAsync(default, default, default, default);
    }
}
