namespace JobPilot.Application.UseCases.Jobs;

public sealed record JobPosting(Guid Id, long Version, string Board, string ExternalId, string Title,
    string? Company, string Description, bool? Remote, DateTimeOffset? PublishedAt, decimal? Salary,
    string Url, string ContentHash, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    IReadOnlyDictionary<string, string> Metadata, NormalizedJobMetadata? Normalized = null);
