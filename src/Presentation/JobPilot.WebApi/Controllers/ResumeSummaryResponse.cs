namespace JobPilot.WebApi.Controllers;

public sealed record ResumeSummaryResponse(Guid Id, string Version, string Name, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
