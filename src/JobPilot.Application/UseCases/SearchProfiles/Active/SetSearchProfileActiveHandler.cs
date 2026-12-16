using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;

namespace JobPilot.Application.UseCases.SearchProfiles.Active;

public sealed class SetSearchProfileActiveHandler(ISearchProfileRepository repository)
{
    public async Task<SearchProfile> HandleAsync(Guid owner, Guid id, long version, bool isActive, CancellationToken cancellationToken) =>
        await repository.SetActiveAsync(owner, id, version, isActive, cancellationToken)
            ?? throw new ResourceNotFoundException();
}
