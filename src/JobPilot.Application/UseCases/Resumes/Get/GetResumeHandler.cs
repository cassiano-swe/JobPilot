using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;

namespace JobPilot.Application.UseCases.Resumes.Get;

public sealed class GetResumeHandler(IResumeRepository repository)
{
    public async Task<Resume> HandleAsync(Guid owner, Guid id, CancellationToken cancellationToken) =>
        await repository.GetAsync(owner, id, cancellationToken) ?? throw new ResourceNotFoundException();
}
