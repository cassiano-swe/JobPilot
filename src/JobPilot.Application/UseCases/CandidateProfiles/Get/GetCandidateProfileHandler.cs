using JobPilot.Application.Abstractions.Persistence;

namespace JobPilot.Application.UseCases.CandidateProfiles.Get;

public sealed class GetCandidateProfileHandler(ICandidateProfileRepository repository)
{
    public Task<CandidateProfile?> HandleAsync(Guid owner, CancellationToken cancellationToken) => repository.GetAsync(owner, cancellationToken);
}
