using System.Globalization;
using FluentValidation;
using FluentValidation.Results;
using JobPilot.Application.UseCases.CandidateProfiles;
using Microsoft.AspNetCore.Mvc;

namespace JobPilot.WebApi.Controllers;

[ApiController]
[Route("api/candidate-profile")]
public sealed class CandidateProfileController(CandidateProfileHandler handler) : ControllerBase
{
    private bool TryOwner(out Guid owner) => Guid.TryParse(User.FindFirst("sub")?.Value, out owner);
    private static CandidateProfileResponse ToResponse(CandidateProfile profile) => new(profile.Id, profile.Version.ToString(CultureInfo.InvariantCulture), profile.FullName, profile.Headline, profile.Location, profile.Summary, profile.CreatedAt, profile.UpdatedAt);

    private static (Guid Id, long Version) Identity(string? id, string? version)
    {
        var failures = new List<ValidationFailure>();
        if (!Guid.TryParse(id, out var parsedId) || parsedId == Guid.Empty) failures.Add(new("id", "A nonempty profile id is required."));
        if (!long.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedVersion) || parsedVersion < 1) failures.Add(new("version", "A positive Int64 version string is required."));
        if (failures.Count > 0) throw new ValidationException(failures);
        return (parsedId, parsedVersion);
    }

    private ObjectResult Error(int status, string title, string code)
    {
        var problem = new ProblemDetails { Status = status, Title = title, Instance = HttpContext.Request.Path };
        problem.Extensions["errorCode"] = code;
        problem.Extensions["traceId"] = HttpContext.TraceIdentifier;
        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    [HttpGet]
    [ProducesResponseType(typeof(CandidateProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        var profile = await handler.GetAsync(owner, ct);
        return profile is null ? Error(404, "Resource not found", "RESOURCE_NOT_FOUND") : Ok(ToResponse(profile));
    }
    [HttpPost]
    [ProducesResponseType(typeof(CandidateProfileResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CandidateProfileRequest request, CancellationToken ct)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        var profile = await handler.CreateAsync(owner, new(request.FullName, request.Headline, request.Location, request.Summary), ct);
        return profile is null ? Error(409, "Candidate profile already exists", "CANDIDATE_PROFILE_ALREADY_EXISTS") : CreatedAtAction(nameof(Get), ToResponse(profile));
    }
    [HttpPut]
    [ProducesResponseType(typeof(CandidateProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(UpdateCandidateProfileRequest request, CancellationToken ct)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        var (id, version) = Identity(request.Id, request.Version);
        var profile = await handler.UpdateAsync(owner, id, version, new(request.FullName, request.Headline, request.Location, request.Summary), ct);
        return profile is null ? Error(404, "Resource not found", "RESOURCE_NOT_FOUND") : Ok(ToResponse(profile));
    }
    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete([FromQuery] string? id, [FromQuery] string? version, CancellationToken ct)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        var identity = Identity(id, version);
        return await handler.DeleteAsync(owner, identity.Id, identity.Version, ct) ? NoContent() : Error(404, "Resource not found", "RESOURCE_NOT_FOUND");
    }
}
