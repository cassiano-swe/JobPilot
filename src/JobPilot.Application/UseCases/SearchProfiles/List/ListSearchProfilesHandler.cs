using JobPilot.Application.Abstractions.Persistence;

namespace JobPilot.Application.UseCases.SearchProfiles.List;

public sealed class ListSearchProfilesHandler(ISearchProfileRepository repository)
{
    public Task<IReadOnlyList<SearchProfile>> HandleAsync(Guid owner, int limit, int offset, CancellationToken cancellationToken) =>
        repository.ListAsync(owner, limit, offset, cancellationToken);
}
