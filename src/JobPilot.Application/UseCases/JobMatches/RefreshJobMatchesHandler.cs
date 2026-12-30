using FluentValidation;
using FluentValidation.Results;
using JobPilot.Application.Abstractions.Jobs;

namespace JobPilot.Application.UseCases.JobMatches;

public sealed class RefreshJobMatchesHandler(IJobMatchRepository repository, TimeProvider clock)
{
    public Task<JobMatchRefreshResult> HandleAsync(Guid owner, Guid profileId, CancellationToken cancellationToken)
    {
        if (profileId == Guid.Empty) throw new ValidationException([new ValidationFailure("id", "A nonempty profile id is required.")]);
        return repository.RefreshAsync(owner, profileId, clock.GetUtcNow(), cancellationToken);
    }
}
