namespace JobPilot.Application.UseCases.Resumes;

public sealed record ResumeSummary(Guid Id, long Version, string Name, bool IsDefault, Guid CurrentVersionId, long CurrentRevisionNumber, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
