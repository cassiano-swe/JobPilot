namespace JobPilot.WebApi.Controllers;

public sealed record LinkedInAlertImportRequest(string? Text, IFormFile? File);
