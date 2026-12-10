namespace JobPilot.Application.UseCases.CandidateProfiles;

public sealed record CandidateProfile(Guid Id, long Version, string FullName, string? Headline, string? Location, string? Summary, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
