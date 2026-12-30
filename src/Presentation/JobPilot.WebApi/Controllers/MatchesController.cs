using System.Globalization;
using FluentValidation;
using FluentValidation.Results;
using JobPilot.Application.UseCases.JobMatches;
using Microsoft.AspNetCore.Mvc;

namespace JobPilot.WebApi.Controllers;

[ApiController]
[Route("api")]
public sealed class MatchesController(RefreshJobMatchesHandler refresh, ListJobMatchesHandler list, DismissJobMatchHandler dismiss) : ControllerBase
{
    [HttpPost("search-profiles/{id}/matches/refresh")]
    [ProducesResponseType(typeof(RefreshMatchesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Refresh(string id, CancellationToken cancellationToken)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        var result = await refresh.HandleAsync(owner, ParseId(id), cancellationToken);
        return Ok(new RefreshMatchesResponse(result.Evaluated, result.Created, result.Updated, result.Unchanged,
            result.Eligible, result.Reviewable, result.Excluded));
    }

    [HttpGet("search-profiles/{id}/matches")]
    [ProducesResponseType(typeof(IReadOnlyList<JobMatchResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> List(string id, [FromQuery] int limit = 50, [FromQuery] int offset = 0,
        [FromQuery] string? status = null, [FromQuery] bool includeDismissed = false, CancellationToken cancellationToken = default)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        var result = await list.HandleAsync(owner, ParseId(id), new(limit, offset, status, includeDismissed), cancellationToken);
        return Ok(result.Select(ToResponse).ToArray());
    }

    [HttpPost("matches/{id}/dismiss")]
    [ProducesResponseType(typeof(JobMatchResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Dismiss(string id, DismissMatchRequest request, CancellationToken cancellationToken)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        if (!long.TryParse(request.Version, NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version < 1)
            throw new ValidationException([new ValidationFailure("version", "A positive Int64 decimal version string is required.")]);
        return Ok(ToResponse(await dismiss.HandleAsync(owner, ParseId(id), version, cancellationToken)));
    }

    private bool TryOwner(out Guid owner) => Guid.TryParse(User.FindFirst("sub")?.Value, out owner);
    private static Guid ParseId(string id) => Guid.TryParse(id, out var parsed) && parsed != Guid.Empty
        ? parsed : throw new ValidationException([new ValidationFailure("id", "A nonempty id is required.")]);

    private static JobMatchResponse ToResponse(JobMatch match)
    {
        var p = match.Posting;
        return new(match.Id, match.ProfileId, match.JobPostingId, match.Version.ToString(CultureInfo.InvariantCulture),
            new(p.Id, p.Title, p.Company, p.Location, p.Remote, p.PublishedAt, p.Salary, p.SalaryMin, p.SalaryMax,
                p.SalaryCurrency, p.SalaryPeriod, p.Url, p.Provider, p.Board),
            match.Status, match.Restrictions.Select(r => new MatchRestrictionResponse(r.Criterion, r.Outcome, r.Code)).ToArray(),
            match.IsDismissed, match.DismissedAt, match.EvaluatedAt,
            match.EvaluatedSearchProfileVersion.ToString(CultureInfo.InvariantCulture),
            match.EvaluatedJobPostingVersion.ToString(CultureInfo.InvariantCulture), match.IsStale, match.CreatedAt, match.UpdatedAt);
    }
}
