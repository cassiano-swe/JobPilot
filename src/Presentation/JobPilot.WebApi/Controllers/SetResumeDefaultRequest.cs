using System.ComponentModel.DataAnnotations;

namespace JobPilot.WebApi.Controllers;

public sealed record SetResumeDefaultRequest(string? Version, [Required] bool? IsDefault);
