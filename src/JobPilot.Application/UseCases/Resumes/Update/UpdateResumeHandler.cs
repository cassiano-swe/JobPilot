using FluentValidation;
using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;

namespace JobPilot.Application.UseCases.Resumes.Update;

public sealed class UpdateResumeHandler(IResumeRepository repository, ResumeValidator validator)
{
    public async Task<Resume> HandleAsync(Guid owner, Guid id, long version, ResumeInput input, CancellationToken cancellationToken)
    {
        await validator.ValidateAndThrowAsync(input, cancellationToken);
        return await repository.UpdateAsync(owner, id, version, input, cancellationToken) ?? throw new ResourceNotFoundException();
    }
}
