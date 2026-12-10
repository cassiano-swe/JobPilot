using FluentValidation;

namespace JobPilot.Application.UseCases.CandidateProfiles;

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
