using FluentValidation;

namespace JobPilot.Application.UseCases.Jobs;

public sealed class JobPaginationValidator : AbstractValidator<JobPagination>
{
    public JobPaginationValidator()
    {
        RuleFor(x => x.Limit).InclusiveBetween(1, 100);
        RuleFor(x => x.Offset).GreaterThanOrEqualTo(0);
    }
}
