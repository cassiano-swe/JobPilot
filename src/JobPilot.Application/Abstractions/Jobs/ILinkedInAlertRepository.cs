using JobPilot.Application.UseCases.Jobs.LinkedInAlerts;

namespace JobPilot.Application.Abstractions.Jobs;

public interface ILinkedInAlertRepository
{
    Task<LinkedInAlertImportResult?> ImportAsync(Guid owner, ParsedLinkedInAlert alert, CancellationToken cancellationToken);
}
