using JobPilot.Application.UseCases.Jobs;

namespace JobPilot.Application.Abstractions.Jobs;

public interface IJobRepository
{
    Task<long?> BeginDiscoveryAsync(Guid owner, string board, CancellationToken cancellationToken);
    Task<bool> ImportAsync(Guid owner, string board, long attempt, IReadOnlyList<ProviderJob> jobs, CancellationToken cancellationToken);
    Task<IReadOnlyList<JobPosting>> ListAsync(Guid owner, int limit, int offset, CancellationToken cancellationToken);
}
