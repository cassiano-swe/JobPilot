using JobPilot.Application.UseCases.Jobs.LinkedInAlerts;

namespace JobPilot.Application.Abstractions.Jobs;

public interface ILinkedInAlertParser
{
    Task<ParsedLinkedInAlert> ParseAsync(Stream content, string? sourceFileName, CancellationToken cancellationToken);
}
