namespace JobPilot.WebApi.Controllers;

public sealed record JobResponse(Guid Id, string Version, string Board, string ExternalId, string Title,
    string? Company, string Description, bool? Remote, DateTimeOffset? PublishedAt, decimal? Salary,
    string Url, string ContentHash, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    IReadOnlyDictionary<string, string> Metadata);
