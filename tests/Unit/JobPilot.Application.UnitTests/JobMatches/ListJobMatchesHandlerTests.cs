using FluentValidation;
using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.JobMatches;
using NSubstitute;
using Xunit;

namespace JobPilot.Application.UnitTests.JobMatches;

public sealed class ListJobMatchesHandlerTests
{
    [Theory]
    [InlineData(0, 0, null)]
    [InlineData(101, 0, null)]
    [InlineData(50, -1, null)]
    [InlineData(50, 0, "invalid")]
    public async Task Handle_InvalidQuery_RejectsBeforePersistence(int limit, int offset, string? status)
    {
        var repository = Substitute.For<IJobMatchRepository>();
        var handler = new ListJobMatchesHandler(repository, new JobMatchListQueryValidator(), TimeProvider.System);
        await Assert.ThrowsAsync<ValidationException>(() => handler.HandleAsync(Guid.NewGuid(), Guid.NewGuid(), new(limit, offset, status), default));
        await repository.DidNotReceiveWithAnyArgs().ListAsync(default, default, default!, default, default);
    }

    [Fact]
    public async Task Handle_ValidQuery_PropagatesScopeAndCancellation()
    {
        var repository = Substitute.For<IJobMatchRepository>();
        var owner = Guid.NewGuid();
        var profile = Guid.NewGuid();
        var query = new JobMatchListQuery(20, 10, "Excluded", true);
        using var cancellation = new CancellationTokenSource();
        repository.ListAsync(owner, profile, query, Arg.Any<DateTimeOffset>(), cancellation.Token).Returns(Array.Empty<JobMatch>());
        var result = await new ListJobMatchesHandler(repository, new JobMatchListQueryValidator(), TimeProvider.System).HandleAsync(owner, profile, query, cancellation.Token);
        Assert.Empty(result);
        await repository.Received(1).ListAsync(owner, profile, query, Arg.Any<DateTimeOffset>(), cancellation.Token);
    }
}
