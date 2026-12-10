namespace JobPilot.WebApi.Controllers;

/// <summary>Replace a profile using its observed identity and version.</summary>
/// <param name="Id">Nonempty profile UUID.</param>
/// <param name="Version">Positive Int64 decimal string returned by the API.</param>
/// <param name="FullName">Required name, up to 200 characters.</param>
/// <param name="Headline">Optional headline, up to 200 characters.</param>
/// <param name="Location">Optional location, up to 200 characters.</param>
/// <param name="Summary">Optional summary, up to 4000 characters.</param>
public sealed record UpdateCandidateProfileRequest(string? Id, string? Version, string? FullName, string? Headline, string? Location, string? Summary);
