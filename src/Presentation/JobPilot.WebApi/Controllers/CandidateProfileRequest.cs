namespace JobPilot.WebApi.Controllers;

public sealed record CandidateProfileRequest(string? FullName, string? Headline, string? Location, string? Summary);
