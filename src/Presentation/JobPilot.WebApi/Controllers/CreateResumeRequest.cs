using Microsoft.AspNetCore.Http;

namespace JobPilot.WebApi.Controllers;

public sealed class CreateResumeRequest
{
    public string? Name { get; init; }
    public IFormFile? File { get; init; }
}
