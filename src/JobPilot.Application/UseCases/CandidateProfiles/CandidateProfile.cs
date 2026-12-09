using FluentValidation;

namespace JobPilot.Application.UseCases.CandidateProfiles;

public sealed record CandidateProfile(Guid Id, string FullName, string? Headline, string? Location, string? Summary, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
public sealed record CandidateProfileInput(string? FullName, string? Headline, string? Location, string? Summary);

public sealed class CandidateProfileValidator : AbstractValidator<CandidateProfileInput>
{
    public CandidateProfileValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().Must(x => !string.IsNullOrWhiteSpace(x)).MaximumLength(200);
        RuleFor(x => x.Headline).MaximumLength(200);
        RuleFor(x => x.Location).MaximumLength(200);
        RuleFor(x => x.Summary).MaximumLength(4000);
    }
}

public interface ICandidateProfileRepository
{
    Task<CandidateProfile?> GetAsync(Guid owner, CancellationToken cancellationToken);
    Task<CandidateProfile?> CreateAsync(Guid owner, CandidateProfileInput input, CancellationToken cancellationToken);
    Task<CandidateProfile?> UpdateAsync(Guid owner, CandidateProfileInput input, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid owner, CancellationToken cancellationToken);
}

public sealed class CandidateProfileHandler(ICandidateProfileRepository repository, CandidateProfileValidator validator)
{
    public Task<CandidateProfile?> GetAsync(Guid owner, CancellationToken ct) => repository.GetAsync(owner, ct);
    public async Task<CandidateProfile?> CreateAsync(Guid owner, CandidateProfileInput input, CancellationToken ct)
    {
        await validator.ValidateAndThrowAsync(input, ct);
        return await repository.CreateAsync(owner, input, ct);
    }
    public async Task<CandidateProfile?> UpdateAsync(Guid owner, CandidateProfileInput input, CancellationToken ct)
    {
        await validator.ValidateAndThrowAsync(input, ct);
        return await repository.UpdateAsync(owner, input, ct);
    }
    public Task<bool> DeleteAsync(Guid owner, CancellationToken ct) => repository.DeleteAsync(owner, ct);
}
