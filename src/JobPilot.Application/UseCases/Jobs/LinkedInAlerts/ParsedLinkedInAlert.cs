namespace JobPilot.Application.UseCases.Jobs.LinkedInAlerts;

public sealed record ParsedLinkedInAlert(
    string ContentHash,
    string? MessageId,
    string? Subject,
    string? SourceFileName,
    IReadOnlyDictionary<string, string> Metadata,
    IReadOnlyList<ProviderJob> Jobs);
