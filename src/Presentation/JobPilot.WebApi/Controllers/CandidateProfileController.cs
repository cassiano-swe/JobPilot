using JobPilot.Application.UseCases.CandidateProfiles;
using Microsoft.AspNetCore.Mvc;

namespace JobPilot.WebApi.Controllers;

public sealed record CandidateProfileRequest(string? FullName, string? Headline, string? Location, string? Summary);
public sealed record CandidateProfileResponse(Guid Id, string FullName, string? Headline, string? Location, string? Summary, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

[ApiController]
[Route("api/candidate-profile")]
public sealed class CandidateProfileController(CandidateProfileHandler handler) : ControllerBase
{
    private bool TryOwner(out Guid owner) => Guid.TryParse(User.FindFirst("sub")?.Value, out owner);
    private static CandidateProfileInput Input(CandidateProfileRequest request) => new(request.FullName, request.Headline, request.Location, request.Summary);
    private static CandidateProfileResponse ToResponse(CandidateProfile profile) => new(profile.Id, profile.FullName, profile.Headline, profile.Location, profile.Summary, profile.CreatedAt, profile.UpdatedAt);

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        var profile = await handler.GetAsync(owner, ct);
        return profile is null ? NotFound() : Ok(ToResponse(profile));
    }
    [HttpPost]
    public async Task<IActionResult> Create(CandidateProfileRequest request, CancellationToken ct)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        var profile = await handler.CreateAsync(owner, Input(request), ct);
        return profile is null ? Conflict() : CreatedAtAction(nameof(Get), ToResponse(profile));
    }
    [HttpPut]
    public async Task<IActionResult> Update(CandidateProfileRequest request, CancellationToken ct)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        var profile = await handler.UpdateAsync(owner, Input(request), ct);
        return profile is null ? NotFound() : Ok(ToResponse(profile));
    }
    [HttpDelete]
    public async Task<IActionResult> Delete(CancellationToken ct)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        return await handler.DeleteAsync(owner, ct) ? NoContent() : NotFound();
    }
}
