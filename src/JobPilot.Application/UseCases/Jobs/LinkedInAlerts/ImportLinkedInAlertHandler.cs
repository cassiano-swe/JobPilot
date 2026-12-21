using FluentValidation;
using FluentValidation.Results;
using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.Exceptions;

namespace JobPilot.Application.UseCases.Jobs.LinkedInAlerts;

public sealed class ImportLinkedInAlertHandler(ILinkedInAlertParser parser, ILinkedInAlertRepository repository)
{
    public async Task<LinkedInAlertImportResult> HandleAsync(Guid owner, Stream content, string? sourceFileName, CancellationToken cancellationToken)
    {
        if (sourceFileName is { Length: > 255 })
            throw new ValidationException([new ValidationFailure("file", "The source file name must be at most 255 characters.")]);

        var alert = await parser.ParseAsync(content, sourceFileName, cancellationToken);
        if (alert.Jobs.Count == 0) throw new LinkedInAlertNoJobsException();
        return await repository.ImportAsync(owner, alert, cancellationToken)
            ?? throw new ResourceNotFoundException();
    }
}
