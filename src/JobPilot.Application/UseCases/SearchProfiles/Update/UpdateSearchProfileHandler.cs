using FluentValidation;
using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;

namespace JobPilot.Application.UseCases.SearchProfiles.Update;

public sealed class UpdateSearchProfileHandler(ISearchProfileRepository repository, SearchProfileValidator validator)
{
    public async Task<SearchProfile> HandleAsync(Guid owner, Guid id, long version, SearchProfileInput input, CancellationToken cancellationToken)
    {
        var normalized = SearchProfileNormalizer.Normalize(input);
        await validator.ValidateAndThrowAsync(normalized, cancellationToken);
        return await repository.UpdateAsync(owner, id, version, normalized, cancellationToken)
            ?? throw new ResourceNotFoundException();
    }
}
