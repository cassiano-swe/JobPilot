namespace JobPilot.Application.UseCases.Resumes;

public sealed record Resume(
    Guid Id,
    long Version,
    string Name,
    Guid CurrentVersionId,
    string Text,
    string? SourceFileName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset VersionCreatedAt);
