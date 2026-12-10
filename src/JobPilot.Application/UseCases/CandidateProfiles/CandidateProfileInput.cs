namespace JobPilot.Application.UseCases.CandidateProfiles;

public sealed record CandidateProfileInput(string? FullName, string? Headline, string? Location, string? Summary);
