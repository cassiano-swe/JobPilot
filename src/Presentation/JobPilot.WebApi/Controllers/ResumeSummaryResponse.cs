namespace JobPilot.WebApi.Controllers;

public sealed record ResumeSummaryResponse(Guid Id, string Version, string Name, bool IsDefault, Guid CurrentVersionId, string CurrentRevisionNumber, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
