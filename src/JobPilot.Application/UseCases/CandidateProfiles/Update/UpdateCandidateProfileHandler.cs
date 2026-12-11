using FluentValidation;
using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;

namespace JobPilot.Application.UseCases.CandidateProfiles.Update;

public sealed class UpdateCandidateProfileHandler(ICandidateProfileRepository repository, CandidateProfileValidator validator)
{
    public async Task<CandidateProfile> HandleAsync(Guid owner, Guid id, long version, CandidateProfileInput input, CancellationToken cancellationToken)
    {
        await validator.ValidateAndThrowAsync(input, cancellationToken);
        return await repository.UpdateAsync(owner, id, version, input, cancellationToken) ?? throw new ResourceNotFoundException();
    }
}
