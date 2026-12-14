using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;

namespace JobPilot.Application.UseCases.Resumes.Default;

public sealed class SetResumeDefaultHandler(IResumeRepository repository)
{
    public async Task<Resume> HandleAsync(Guid owner, Guid id, long version, bool isDefault, CancellationToken cancellationToken) =>
        await repository.SetDefaultAsync(owner, id, version, isDefault, cancellationToken) ?? throw new ResourceNotFoundException();
}
