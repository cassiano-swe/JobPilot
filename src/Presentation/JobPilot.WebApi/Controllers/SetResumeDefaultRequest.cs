namespace JobPilot.WebApi.Controllers;

public sealed record SetResumeDefaultRequest(string? Version, bool IsDefault);
