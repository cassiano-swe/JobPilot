using FluentValidation;
using JobPilot.Application.Abstractions.Jobs;

namespace JobPilot.Application.UseCases.Jobs;

public sealed class ListJobsHandler(IJobRepository repository, JobPaginationValidator validator)
{
    public async Task<IReadOnlyList<JobPosting>> HandleAsync(Guid owner, int limit, int offset, CancellationToken cancellationToken)
    {
        await validator.ValidateAndThrowAsync(new JobPagination(limit, offset), cancellationToken);
        return await repository.ListAsync(owner, limit, offset, cancellationToken);
    }
}
