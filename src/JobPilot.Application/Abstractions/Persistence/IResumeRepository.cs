using JobPilot.Application.UseCases.Resumes;

namespace JobPilot.Application.Abstractions.Persistence;

public interface IResumeRepository
{
    Task<IReadOnlyList<ResumeSummary>> ListAsync(Guid owner, int limit, int offset, CancellationToken cancellationToken);
    Task<Resume?> GetAsync(Guid owner, Guid id, CancellationToken cancellationToken);
    Task<Resume> CreateAsync(Guid owner, ResumeInput input, string sourceFileName, CancellationToken cancellationToken);
    Task<Resume?> UpdateAsync(Guid owner, Guid id, long version, ResumeInput input, CancellationToken cancellationToken);
    Task<Resume?> SetDefaultAsync(Guid owner, Guid id, long version, bool isDefault, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid owner, Guid id, long version, CancellationToken cancellationToken);
}
