using System.Globalization;
using JobPilot.Application.UseCases.Jobs;
using Microsoft.AspNetCore.Mvc;

namespace JobPilot.WebApi.Controllers;

[ApiController]
[Route("api/jobs")]
public sealed class JobsController(ListJobsHandler handler) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<JobResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List([FromQuery] int limit = 50, [FromQuery] int offset = 0, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(User.FindFirst("sub")?.Value, out var owner)) return Unauthorized();
        var jobs = await handler.HandleAsync(owner, limit, offset, cancellationToken);
        return Ok(jobs.Select(j => new JobResponse(j.Id, j.Version.ToString(CultureInfo.InvariantCulture), j.Board,
            j.ExternalId, j.Title, j.Company, j.Description, j.Remote, j.PublishedAt, j.Salary, j.Url,
            j.ContentHash, j.CreatedAt, j.UpdatedAt, j.Metadata)));
    }
}
