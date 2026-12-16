using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;

namespace JobPilot.Application.UseCases.SearchProfiles.Get;

public sealed class GetSearchProfileHandler(ISearchProfileRepository repository)
{
    public async Task<SearchProfile> HandleAsync(Guid owner, Guid id, CancellationToken cancellationToken) =>
        await repository.GetAsync(owner, id, cancellationToken) ?? throw new ResourceNotFoundException();
}
