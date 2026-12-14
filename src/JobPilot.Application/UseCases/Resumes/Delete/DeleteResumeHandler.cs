using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;

namespace JobPilot.Application.UseCases.Resumes.Delete;

public sealed class DeleteResumeHandler(IResumeRepository repository)
{
    public async Task HandleAsync(Guid owner, Guid id, long version, CancellationToken cancellationToken)
    {
        if (!await repository.DeleteAsync(owner, id, version, cancellationToken)) throw new ResourceNotFoundException();
    }
}
