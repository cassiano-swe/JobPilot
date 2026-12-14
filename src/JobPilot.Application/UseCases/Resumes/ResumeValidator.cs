using FluentValidation;

namespace JobPilot.Application.UseCases.Resumes;

public sealed class ResumeValidator : AbstractValidator<ResumeInput>
{
    public const int MaximumTextLength = 200_000;

    public ResumeValidator()
    {
        RuleFor(input => input.Name).NotEmpty().Must(value => !string.IsNullOrWhiteSpace(value)).MaximumLength(200);
        RuleFor(input => input.Text).NotEmpty().Must(value => !string.IsNullOrWhiteSpace(value)).MaximumLength(MaximumTextLength);
    }
}
