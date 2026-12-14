namespace JobPilot.WebApi.Controllers;

public sealed record ResumeResponse(Guid Id, string Version, string Name, Guid CurrentVersionId, string Text, string? SourceFileName, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset VersionCreatedAt);
