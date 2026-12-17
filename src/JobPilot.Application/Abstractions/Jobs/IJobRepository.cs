using JobPilot.Application.UseCases.Jobs;

namespace JobPilot.Application.Abstractions.Jobs;

public interface IJobRepository
{
    Task ImportAsync(Guid owner, string board, IReadOnlyList<ProviderJob> jobs, CancellationToken cancellationToken);
    Task<IReadOnlyList<JobPosting>> ListAsync(Guid owner, int limit, int offset, CancellationToken cancellationToken);
}
