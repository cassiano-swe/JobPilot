using JobPilot.Application.UseCases.Jobs;
using Microsoft.AspNetCore.Mvc;

namespace JobPilot.WebApi.Controllers;

[ApiController]
[Route("api/job-discovery")]
public sealed class JobDiscoveryController(RunJobDiscoveryHandler handler) : ControllerBase
{
    [HttpPost("run")]
    [ProducesResponseType(typeof(DiscoveryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> Run(CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirst("sub")?.Value, out var owner)) return Unauthorized();
        return Ok(new DiscoveryResponse(await handler.HandleAsync(owner, cancellationToken)));
    }
}
