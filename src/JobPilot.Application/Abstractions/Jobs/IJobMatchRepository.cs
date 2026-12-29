using JobPilot.Application.UseCases.JobMatches;

namespace JobPilot.Application.Abstractions.Jobs;

public interface IJobMatchRepository
{
    Task<JobMatchRefreshResult> RefreshAsync(Guid owner, Guid profileId, DateTimeOffset now, CancellationToken cancellationToken);
    Task<IReadOnlyList<JobMatch>> ListAsync(Guid owner, Guid profileId, JobMatchListQuery query, DateTimeOffset now, CancellationToken cancellationToken);
    Task<JobMatch> DismissAsync(Guid owner, Guid matchId, long expectedVersion, DateTimeOffset now, CancellationToken cancellationToken);
}
