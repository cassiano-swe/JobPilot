using FluentValidation;

namespace JobPilot.Application.UseCases.JobMatches;

public sealed class JobMatchListQueryValidator : AbstractValidator<JobMatchListQuery>
{
    public JobMatchListQueryValidator()
    {
        RuleFor(query => query.Limit).InclusiveBetween(1, 100);
        RuleFor(query => query.Offset).GreaterThanOrEqualTo(0);
        RuleFor(query => query.Status).Must(status => status is null or "Eligible" or "Reviewable" or "Excluded");
    }
}
