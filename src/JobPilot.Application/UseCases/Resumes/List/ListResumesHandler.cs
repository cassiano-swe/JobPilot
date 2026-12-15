using JobPilot.Application.Abstractions.Persistence;

namespace JobPilot.Application.UseCases.Resumes.List;

public sealed class ListResumesHandler(IResumeRepository repository)
{
    public Task<IReadOnlyList<ResumeSummary>> HandleAsync(Guid owner, int limit, int offset, CancellationToken cancellationToken) =>
        repository.ListAsync(owner, limit, offset, cancellationToken);
}
