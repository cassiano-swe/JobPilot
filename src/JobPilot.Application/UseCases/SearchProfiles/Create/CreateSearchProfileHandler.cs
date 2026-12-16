using FluentValidation;
using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;

namespace JobPilot.Application.UseCases.SearchProfiles.Create;

public sealed class CreateSearchProfileHandler(ISearchProfileRepository repository, SearchProfileValidator validator)
{
    public async Task<SearchProfile> HandleAsync(Guid owner, SearchProfileInput input, bool isActive, CancellationToken cancellationToken)
    {
        var normalized = SearchProfileNormalizer.Normalize(input);
        await validator.ValidateAndThrowAsync(normalized, cancellationToken);
        return await repository.CreateAsync(owner, normalized, isActive, cancellationToken)
            ?? throw new ResourceNotFoundException();
    }
}
