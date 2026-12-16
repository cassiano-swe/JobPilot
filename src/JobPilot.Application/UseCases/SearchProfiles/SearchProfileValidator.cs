using FluentValidation;

namespace JobPilot.Application.UseCases.SearchProfiles;

public sealed class SearchProfileValidator : AbstractValidator<SearchProfileInput>
{
    public SearchProfileValidator()
    {
        RuleFor(input => input.ResumeId).NotEmpty();
        RuleFor(input => input.TargetTitles)
            .NotNull()
            .Must(items => items is { Count: >= 1 and <= 20 })
            .WithMessage("Between 1 and 20 target titles are required.");
        RuleForEach(input => input.TargetTitles)
            .NotEmpty()
            .Must(value => !string.IsNullOrWhiteSpace(value))
            .MaximumLength(200);
        RuleFor(input => input.RequiredSkills)
            .NotNull()
            .Must(items => items is { Count: <= 50 })
            .WithMessage("At most 50 required skills are allowed.");
        RuleForEach(input => input.RequiredSkills)
            .NotEmpty()
            .Must(value => !string.IsNullOrWhiteSpace(value))
            .MaximumLength(100);
        RuleFor(input => input.Location)
            .Must(value => value is null || !string.IsNullOrWhiteSpace(value))
            .MaximumLength(200);
        RuleFor(input => input.MinimumScore).InclusiveBetween(0, 100);
        RuleFor(input => input.MaximumAgeDays).InclusiveBetween(1, 365);
        RuleFor(input => input.MinimumSalary)
            .InclusiveBetween(0.01m, 999_999_999_999.99m)
            .When(input => input.MinimumSalary is not null);
        RuleFor(input => input.SalaryCurrency)
            .NotEmpty()
            .Matches("^[A-Z]{3}$")
            .When(input => input.MinimumSalary is not null);
        RuleFor(input => input.SalaryPeriod)
            .NotEmpty()
            .Must(value => value is "hour" or "month" or "year")
            .When(input => input.MinimumSalary is not null)
            .WithMessage("Salary period must be hour, month, or year.");
        RuleFor(input => input)
            .Must(input => input.MinimumSalary is not null ||
                (input.SalaryCurrency is null && input.SalaryPeriod is null))
            .WithMessage("Currency and period require a minimum salary.");
    }
}
