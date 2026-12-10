using JobPilot.Application.Abstractions.Persistence;

namespace JobPilot.Application.UseCases.CandidateProfiles.Delete;

public sealed class DeleteCandidateProfileHandler(ICandidateProfileRepository repository)
{
    public Task<bool> HandleAsync(Guid owner, Guid id, long version, CancellationToken cancellationToken) => repository.DeleteAsync(owner, id, version, cancellationToken);
}
