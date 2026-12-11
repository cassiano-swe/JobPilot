using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.CandidateProfiles;
using NSubstitute;
using Xunit;
using JobPilot.Application.UseCases.CandidateProfiles.Delete;

namespace JobPilot.Application.UnitTests.CandidateProfiles;

public sealed class DeleteCandidateProfileHandlerTests
{
    [Fact]
    public async Task HandleAsync_MissingOrDuplicate_DelegatesWithCancellation()
    {
        var repository = Substitute.For<ICandidateProfileRepository>();
        using var cancellation = new CancellationTokenSource();
        var owner = Guid.NewGuid();
        var handler = new DeleteCandidateProfileHandler(repository);
        var id = Guid.NewGuid();

        await Assert.ThrowsAsync<ResourceNotFoundException>(() => handler.HandleAsync(owner, id, 1, cancellation.Token));
        await repository.Received(1).DeleteAsync(owner, id, 1, cancellation.Token);
    }
    [Fact]
    public async Task HandleAsync_RepositorySucceeds_ReturnsItsResult()
    {
        var repository = Substitute.For<ICandidateProfileRepository>();
        var owner = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        var id = Guid.NewGuid();
        repository.DeleteAsync(owner, id, 1, cancellation.Token).Returns(true);
        var handler = new DeleteCandidateProfileHandler(repository);

        await handler.HandleAsync(owner, id, 1, cancellation.Token);

        await repository.Received(1).DeleteAsync(owner, id, 1, cancellation.Token);
    }
}
