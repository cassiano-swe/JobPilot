using System.Globalization;
using FluentValidation;
using FluentValidation.Results;
using JobPilot.Application.UseCases.SearchProfiles;
using JobPilot.Application.UseCases.SearchProfiles.Active;
using JobPilot.Application.UseCases.SearchProfiles.Create;
using JobPilot.Application.UseCases.SearchProfiles.Delete;
using JobPilot.Application.UseCases.SearchProfiles.Get;
using JobPilot.Application.UseCases.SearchProfiles.List;
using JobPilot.Application.UseCases.SearchProfiles.Update;
using Microsoft.AspNetCore.Mvc;

namespace JobPilot.WebApi.Controllers;

[ApiController]
[Route("api/search-profiles")]
public sealed class SearchProfileController(
    ListSearchProfilesHandler listHandler,
    GetSearchProfileHandler getHandler,
    CreateSearchProfileHandler createHandler,
    UpdateSearchProfileHandler updateHandler,
    SetSearchProfileActiveHandler activeHandler,
    DeleteSearchProfileHandler deleteHandler) : ControllerBase
{
    private bool TryOwner(out Guid owner) => Guid.TryParse(User.FindFirst("sub")?.Value, out owner);

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<SearchProfileResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List([FromQuery] int limit = 50, [FromQuery] int offset = 0, CancellationToken cancellationToken = default)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        ValidatePagination(limit, offset);
        return Ok((await listHandler.HandleAsync(owner, limit, offset, cancellationToken)).Select(ToResponse));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(SearchProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        ValidateId(id);
        return Ok(ToResponse(await getHandler.HandleAsync(owner, id, cancellationToken)));
    }

    [HttpPost]
    [ProducesResponseType(typeof(SearchProfileResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Create(CreateSearchProfileRequest request, CancellationToken cancellationToken)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        if (request.IsActive is null)
            throw new ValidationException([new ValidationFailure("isActive", "An explicit boolean active state is required.")]);
        var profile = await createHandler.HandleAsync(owner, ToInput(request), request.IsActive.Value, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = profile.Id }, ToResponse(profile));
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(SearchProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(Guid id, UpdateSearchProfileRequest request, CancellationToken cancellationToken)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        ValidateId(id);
        var profile = await updateHandler.HandleAsync(owner, id, ParseVersion(request.Version), ToInput(request), cancellationToken);
        return Ok(ToResponse(profile));
    }

    [HttpPut("{id:guid}/active")]
    [ProducesResponseType(typeof(SearchProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetActive(Guid id, SetSearchProfileActiveRequest request, CancellationToken cancellationToken)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        ValidateId(id);
        if (request.IsActive is null)
            throw new ValidationException([new ValidationFailure("isActive", "An explicit boolean active state is required.")]);
        var profile = await activeHandler.HandleAsync(owner, id, ParseVersion(request.Version), request.IsActive.Value, cancellationToken);
        return Ok(ToResponse(profile));
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] string? version, CancellationToken cancellationToken)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        ValidateId(id);
        await deleteHandler.HandleAsync(owner, id, ParseVersion(version), cancellationToken);
        return NoContent();
    }

    private static SearchProfileInput ToInput(CreateSearchProfileRequest request) => new(
        request.ResumeId, request.TargetTitles, request.RequiredSkills, request.Location, RequireRemoteOnly(request.RemoteOnly),
        request.MinimumSalary, request.SalaryCurrency, request.SalaryPeriod, RequireMinimumScore(request.MinimumScore), request.MaximumAgeDays);

    private static SearchProfileInput ToInput(UpdateSearchProfileRequest request) => new(
        request.ResumeId, request.TargetTitles, request.RequiredSkills, request.Location, RequireRemoteOnly(request.RemoteOnly),
        request.MinimumSalary, request.SalaryCurrency, request.SalaryPeriod, RequireMinimumScore(request.MinimumScore), request.MaximumAgeDays);

    private static bool RequireRemoteOnly(bool? value) => value
        ?? throw new ValidationException([new ValidationFailure("remoteOnly", "An explicit remote-only value is required.")]);

    private static int RequireMinimumScore(int? value) => value
        ?? throw new ValidationException([new ValidationFailure("minimumScore", "An explicit minimum score is required.")]);

    private static SearchProfileResponse ToResponse(SearchProfile profile) => new(
        profile.Id, profile.Version.ToString(CultureInfo.InvariantCulture), profile.ResumeId, profile.TargetTitles,
        profile.RequiredSkills, profile.Location, profile.RemoteOnly, profile.MinimumSalary, profile.SalaryCurrency,
        profile.SalaryPeriod, profile.MinimumScore, profile.MaximumAgeDays, profile.IsActive, profile.CreatedAt, profile.UpdatedAt);

    private static void ValidateId(Guid id)
    {
        if (id == Guid.Empty)
            throw new ValidationException([new ValidationFailure("id", "A nonempty search profile id is required.")]);
    }

    private static void ValidatePagination(int limit, int offset)
    {
        if (limit is < 1 or > 100 || offset < 0)
            throw new ValidationException([new ValidationFailure("pagination", "Limit must be between 1 and 100 and offset must be nonnegative.")]);
    }

    private static long ParseVersion(string? version)
    {
        if (!long.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed < 1)
            throw new ValidationException([new ValidationFailure("version", "A positive Int64 version string is required.")]);
        return parsed;
    }
}
