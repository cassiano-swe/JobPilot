namespace JobPilot.WebApi.Controllers;

public sealed record SetSearchProfileActiveRequest(string? Version, bool? IsActive);
