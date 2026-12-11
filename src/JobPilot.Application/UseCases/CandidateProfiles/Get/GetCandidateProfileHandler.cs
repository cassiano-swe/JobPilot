using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;

namespace JobPilot.Application.UseCases.CandidateProfiles.Get;

public sealed class GetCandidateProfileHandler(ICandidateProfileRepository repository)
{
    public async Task<CandidateProfile> HandleAsync(Guid owner, CancellationToken cancellationToken) =>
        await repository.GetAsync(owner, cancellationToken) ?? throw new ResourceNotFoundException();
}
