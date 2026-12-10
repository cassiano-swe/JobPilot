using FluentValidation;

namespace JobPilot.Application.UseCases.CandidateProfiles;

public sealed class CandidateProfileHandler(ICandidateProfileRepository repository, CandidateProfileValidator validator)
{
    public Task<CandidateProfile?> GetAsync(Guid owner, CancellationToken ct) => repository.GetAsync(owner, ct);
    public async Task<CandidateProfile?> CreateAsync(Guid owner, CandidateProfileInput input, CancellationToken ct)
    {
        await validator.ValidateAndThrowAsync(input, ct);
        return await repository.CreateAsync(owner, input, ct);
    }
    public async Task<CandidateProfile?> UpdateAsync(Guid owner, Guid id, long version, CandidateProfileInput input, CancellationToken ct)
    {
        await validator.ValidateAndThrowAsync(input, ct);
        return await repository.UpdateAsync(owner, id, version, input, ct);
    }
    public Task<bool> DeleteAsync(Guid owner, Guid id, long version, CancellationToken ct) => repository.DeleteAsync(owner, id, version, ct);
}
