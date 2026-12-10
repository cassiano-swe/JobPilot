using JobPilot.Application.UseCases.CandidateProfiles;

namespace JobPilot.Application.Abstractions.Persistence;

public interface ICandidateProfileRepository
{
    Task<CandidateProfile?> GetAsync(Guid owner, CancellationToken cancellationToken);
    Task<CandidateProfile?> CreateAsync(Guid owner, CandidateProfileInput input, CancellationToken cancellationToken);
    Task<CandidateProfile?> UpdateAsync(Guid owner, Guid id, long version, CandidateProfileInput input, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid owner, Guid id, long version, CancellationToken cancellationToken);
}
