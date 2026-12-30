namespace JobPilot.Application.UseCases.Jobs;

public sealed record ProviderJob(string ExternalId, string Title, string? Company, string Description,
    bool? Remote, DateTimeOffset? PublishedAt, decimal? Salary, string Url, string ContentHash,
    IReadOnlyDictionary<string, string>? Metadata = null, NormalizedJobMetadata? Normalized = null);
