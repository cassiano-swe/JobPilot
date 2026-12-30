using FluentValidation;
using FluentValidation.Results;
using JobPilot.Application.Abstractions.Jobs;

namespace JobPilot.Application.UseCases.JobMatches;

public sealed class DismissJobMatchHandler(IJobMatchRepository repository, TimeProvider clock)
{
    public Task<JobMatch> HandleAsync(Guid owner, Guid matchId, long version, CancellationToken cancellationToken)
    {
        if (matchId == Guid.Empty || version < 1)
            throw new ValidationException([new ValidationFailure("match", "A nonempty id and positive version are required.")]);
        return repository.DismissAsync(owner, matchId, version, clock.GetUtcNow(), cancellationToken);
    }
}
