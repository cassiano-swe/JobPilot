using FluentValidation;
using FluentValidation.Results;
using JobPilot.Application.Abstractions.Jobs;

namespace JobPilot.Application.UseCases.JobMatches;

public sealed class ListJobMatchesHandler(IJobMatchRepository repository, JobMatchListQueryValidator validator, TimeProvider clock)
{
    public async Task<IReadOnlyList<JobMatch>> HandleAsync(Guid owner, Guid profileId, JobMatchListQuery query, CancellationToken cancellationToken)
    {
        if (profileId == Guid.Empty) throw new ValidationException([new ValidationFailure("id", "A nonempty profile id is required.")]);
        await validator.ValidateAndThrowAsync(query, cancellationToken);
        return await repository.ListAsync(owner, profileId, query, clock.GetUtcNow(), cancellationToken);
    }
}
