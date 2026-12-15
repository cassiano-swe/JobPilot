namespace JobPilot.WebApi.Controllers;

public sealed record UpdateResumeRequest(string? Version, string? Name, string? Text);
