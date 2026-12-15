namespace JobPilot.Application.UseCases.Resumes;

public sealed record Resume(
    Guid Id,
    long Version,
    string Name,
    bool IsDefault,
    Guid CurrentVersionId,
    long CurrentRevisionNumber,
    string Text,
    string? SourceFileName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset VersionCreatedAt);
