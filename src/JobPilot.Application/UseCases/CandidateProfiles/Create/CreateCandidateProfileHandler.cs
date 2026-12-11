using FluentValidation;
using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;

namespace JobPilot.Application.UseCases.CandidateProfiles.Create;

public sealed class CreateCandidateProfileHandler(ICandidateProfileRepository repository, CandidateProfileValidator validator)
{
    public async Task<CandidateProfile> HandleAsync(Guid owner, CandidateProfileInput input, CancellationToken cancellationToken)
    {
        await validator.ValidateAndThrowAsync(input, cancellationToken);
        return await repository.CreateAsync(owner, input, cancellationToken) ?? throw new CandidateProfileAlreadyExistsException();
    }
}
