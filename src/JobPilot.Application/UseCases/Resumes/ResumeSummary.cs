namespace JobPilot.Application.UseCases.Resumes;

public sealed record ResumeSummary(Guid Id, long Version, string Name, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
