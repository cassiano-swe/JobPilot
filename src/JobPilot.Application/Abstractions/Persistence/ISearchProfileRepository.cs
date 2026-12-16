using JobPilot.Application.UseCases.SearchProfiles;

namespace JobPilot.Application.Abstractions.Persistence;

public interface ISearchProfileRepository
{
    Task<IReadOnlyList<SearchProfile>> ListAsync(Guid owner, int limit, int offset, CancellationToken cancellationToken);
    Task<SearchProfile?> GetAsync(Guid owner, Guid id, CancellationToken cancellationToken);
    Task<SearchProfile?> CreateAsync(Guid owner, SearchProfileInput input, bool isActive, CancellationToken cancellationToken);
    Task<SearchProfile?> UpdateAsync(Guid owner, Guid id, long version, SearchProfileInput input, CancellationToken cancellationToken);
    Task<SearchProfile?> SetActiveAsync(Guid owner, Guid id, long version, bool isActive, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid owner, Guid id, long version, CancellationToken cancellationToken);
}
