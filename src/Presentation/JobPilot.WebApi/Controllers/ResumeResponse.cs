namespace JobPilot.WebApi.Controllers;

public sealed record ResumeResponse(Guid Id, string Version, string Name, bool IsDefault, Guid CurrentVersionId, string CurrentRevisionNumber, string Text, string? SourceFileName, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset VersionCreatedAt);
