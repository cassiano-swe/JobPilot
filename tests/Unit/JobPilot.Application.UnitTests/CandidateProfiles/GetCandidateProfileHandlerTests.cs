using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.CandidateProfiles;
using NSubstitute;
using Xunit;
using JobPilot.Application.UseCases.CandidateProfiles.Get;

namespace JobPilot.Application.UnitTests.CandidateProfiles;

public sealed class GetCandidateProfileHandlerTests
{
    [Fact]
    public async Task HandleAsync_MissingOrDuplicate_DelegatesWithCancellation()
    {
        var repository = Substitute.For<ICandidateProfileRepository>();
        using var cancellation = new CancellationTokenSource();
        var owner = Guid.NewGuid();
        var handler = new GetCandidateProfileHandler(repository);

        await Assert.ThrowsAsync<ResourceNotFoundException>(() => handler.HandleAsync(owner, cancellation.Token));
        await repository.Received(1).GetAsync(owner, cancellation.Token);
    }
    [Fact]
    public async Task HandleAsync_RepositorySucceeds_ReturnsItsResult()
    {
        var repository = Substitute.For<ICandidateProfileRepository>();
        var owner = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        var profile = new CandidateProfile(Guid.NewGuid(), 1, "Candidate", null, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        repository.GetAsync(owner, cancellation.Token).Returns(profile);
        var handler = new GetCandidateProfileHandler(repository);

        var result = await handler.HandleAsync(owner, cancellation.Token);

        Assert.Same(profile, result);
    }
}
