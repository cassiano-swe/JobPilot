namespace JobPilot.WebApi.Controllers;

public sealed record CandidateProfileResponse(Guid Id, string Version, string FullName, string? Headline, string? Location, string? Summary, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
