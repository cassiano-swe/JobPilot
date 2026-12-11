using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.CandidateProfiles;
using NSubstitute;
using Xunit;
using JobPilot.Application.UseCases.CandidateProfiles.Update;
using FluentValidation;

namespace JobPilot.Application.UnitTests.CandidateProfiles;

public sealed class UpdateCandidateProfileHandlerTests
{
    [Fact]
    public async Task HandleAsync_MissingOrDuplicate_DelegatesWithCancellation()
    {
        var repository = Substitute.For<ICandidateProfileRepository>();
        using var cancellation = new CancellationTokenSource();
        var owner = Guid.NewGuid();
        var handler = new UpdateCandidateProfileHandler(repository, new CandidateProfileValidator());
        var id = Guid.NewGuid();
        var input = new CandidateProfileInput("Candidate", null, null, null);

        await Assert.ThrowsAsync<ResourceNotFoundException>(() => handler.HandleAsync(owner, id, 1, input, cancellation.Token));
        await repository.Received(1).UpdateAsync(owner, id, 1, input, cancellation.Token);
    }

    [Fact]
    public async Task HandleAsync_InvalidInput_DoesNotCallRepository()
    {
        var repository = Substitute.For<ICandidateProfileRepository>();
        var handler = new UpdateCandidateProfileHandler(repository, new CandidateProfileValidator());

        await Assert.ThrowsAsync<ValidationException>(() => handler.HandleAsync(Guid.NewGuid(), Guid.NewGuid(), 1, new CandidateProfileInput(" ", null, null, null), default));

        Assert.Empty(repository.ReceivedCalls());
    }
    [Fact]
    public async Task HandleAsync_RepositorySucceeds_ReturnsItsResult()
    {
        var repository = Substitute.For<ICandidateProfileRepository>();
        var owner = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        var input = new CandidateProfileInput("Candidate", null, null, null);
        var id = Guid.NewGuid();
        var profile = new CandidateProfile(Guid.NewGuid(), 1, "Candidate", null, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        repository.UpdateAsync(owner, id, 1, input, cancellation.Token).Returns(profile);
        var handler = new UpdateCandidateProfileHandler(repository, new CandidateProfileValidator());

        var result = await handler.HandleAsync(owner, id, 1, input, cancellation.Token);

        Assert.Same(profile, result);
    }
}
