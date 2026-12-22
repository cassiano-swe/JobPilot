using JobPilot.Application.UseCases.Jobs;
using JobPilot.Application.UseCases.Jobs.LinkedInAlerts;
using JobPilot.Application.Exceptions;
using FluentValidation;
using FluentValidation.Results;
using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace JobPilot.WebApi.Controllers;

[ApiController]
[Route("api/job-discovery")]
public sealed class JobDiscoveryController(RunJobDiscoveryHandler handler, ImportLinkedInAlertHandler linkedInHandler) : ControllerBase
{
    [HttpPost("run")]
    [ProducesResponseType(typeof(DiscoveryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> Run(CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirst("sub")?.Value, out var owner)) return Unauthorized();
        return Ok(new DiscoveryResponse(await handler.HandleAsync(owner, cancellationToken)));
    }

    [HttpPost("linkedin-alerts")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(LinkedInAlertLimits.MaximumBytes + 65_536)]
    [RequestFormLimits(MultipartBodyLengthLimit = LinkedInAlertLimits.MaximumBytes + 65_536)]
    [ProducesResponseType(typeof(LinkedInAlertImportResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> ImportLinkedInAlert([FromForm] LinkedInAlertImportRequest request, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirst("sub")?.Value, out var owner)) return Unauthorized();
        var form = await Request.ReadFormAsync(cancellationToken);
        var textCount = form.TryGetValue("text", out var values) ? values.Count : 0;
        var fileCount = form.Files.Count;
        if (!((textCount == 1 && fileCount == 0 && !string.IsNullOrWhiteSpace(request.Text)) ||
              (textCount == 0 && fileCount == 1 && request.File is not null && form.Files[0].Name.Equals("file", StringComparison.OrdinalIgnoreCase))))
            throw new ValidationException([new ValidationFailure("input", "Supply exactly one text value or one .txt/.eml file.")]);

        if (request.File is not null)
        {
            ValidateFile(request.File);
            await using var stream = request.File.OpenReadStream();
            var result = await linkedInHandler.HandleAsync(owner, stream, Path.GetFileName(request.File.FileName.Replace('\\', '/')), cancellationToken);
            return Ok(new LinkedInAlertImportResponse(result.Found, result.Duplicate));
        }

        await using var textStream = new MemoryStream(Encoding.UTF8.GetBytes(request.Text!));
        var imported = await linkedInHandler.HandleAsync(owner, textStream, null, cancellationToken);
        return Ok(new LinkedInAlertImportResponse(imported.Found, imported.Duplicate));
    }

    private static void ValidateFile(IFormFile file)
    {
        if (file.Length is <= 0 or > LinkedInAlertLimits.MaximumBytes)
            throw new InvalidLinkedInAlertException($"LinkedIn alert files must contain 1 to {LinkedInAlertLimits.MaximumBytes} bytes.");
        var extension = Path.GetExtension(file.FileName);
        if (!string.Equals(extension, ".eml", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(extension, ".txt", StringComparison.OrdinalIgnoreCase))
            throw new InvalidLinkedInAlertException("Only .txt and .eml LinkedIn alert files are supported.");
        var mediaType = file.ContentType.Split(';', 2)[0].Trim().ToLowerInvariant();
        if (mediaType is not ("text/plain" or "message/rfc822" or "application/octet-stream"))
            throw new InvalidLinkedInAlertException("The uploaded alert content type is not supported.");
    }
}
