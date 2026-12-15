using System.Globalization;
using FluentValidation;
using FluentValidation.Results;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.Resumes;
using JobPilot.Application.UseCases.Resumes.Create;
using JobPilot.Application.UseCases.Resumes.Delete;
using JobPilot.Application.UseCases.Resumes.Default;
using JobPilot.Application.UseCases.Resumes.Get;
using JobPilot.Application.UseCases.Resumes.List;
using JobPilot.Application.UseCases.Resumes.Update;
using Microsoft.AspNetCore.Mvc;

namespace JobPilot.WebApi.Controllers;

[ApiController]
[Route("api/resumes")]
public sealed class ResumeController(ListResumesHandler listHandler, GetResumeHandler getHandler, CreateResumeHandler createHandler, UpdateResumeHandler updateHandler, SetResumeDefaultHandler defaultHandler, DeleteResumeHandler deleteHandler) : ControllerBase
{
    private bool TryOwner(out Guid owner) => Guid.TryParse(User.FindFirst("sub")?.Value, out owner);

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ResumeSummaryResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List([FromQuery] int limit = 50, [FromQuery] int offset = 0, CancellationToken cancellationToken = default)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        if (limit is < 1 or > 100 || offset < 0)
            throw new ValidationException([new ValidationFailure("pagination", "Limit must be between 1 and 100 and offset must be nonnegative.")]);
        var resumes = await listHandler.HandleAsync(owner, limit, offset, cancellationToken);
        return Ok(resumes.Select(ToSummaryResponse));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ResumeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        ValidateId(id);
        return Ok(ToResponse(await getHandler.HandleAsync(owner, id, cancellationToken)));
    }

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ResumeDocumentLimits.MaximumPdfBytes + 65_536)]
    [RequestFormLimits(MultipartBodyLengthLimit = ResumeDocumentLimits.MaximumPdfBytes + 65_536)]
    [ProducesResponseType(typeof(ResumeResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Create([FromForm] CreateResumeRequest request, CancellationToken cancellationToken)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        if (request.File is null)
            throw new ValidationException([new ValidationFailure("file", "A PDF file is required.")]);
        if (request.File.Length > ResumeDocumentLimits.MaximumPdfBytes)
            throw new InvalidResumeDocumentException($"PDF documents may be at most {ResumeDocumentLimits.MaximumPdfBytes} bytes.");
        if (!string.Equals(request.File.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase))
            throw new InvalidResumeDocumentException();

        await using var content = request.File.OpenReadStream();
        var safeFileName = Path.GetFileName(request.File.FileName.Replace('\\', '/'));
        var resume = await createHandler.HandleAsync(owner, request.Name, safeFileName, content, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = resume.Id }, ToResponse(resume));
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ResumeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(Guid id, UpdateResumeRequest request, CancellationToken cancellationToken)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        ValidateId(id);
        var version = ParseVersion(request.Version);
        var resume = await updateHandler.HandleAsync(owner, id, version, new(request.Name, request.Text), cancellationToken);
        return Ok(ToResponse(resume));
    }

    [HttpPut("{id:guid}/default")]
    [ProducesResponseType(typeof(ResumeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetDefault(Guid id, SetResumeDefaultRequest request, CancellationToken cancellationToken)
    {
        if (!TryOwner(out var owner)) return Unauthorized();
        ValidateId(id);
        if (request.IsDefault is null)
            throw new ValidationException([new ValidationFailure("isDefault", "An explicit boolean default state is required.")]);
        var resume = await defaultHandler.HandleAsync(owner, id, ParseVersion(request.Version), request.IsDefault.Value, cancellationToken);
        return Ok(ToResponse(resume));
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

    private static void ValidateId(Guid id)
    {
        if (id == Guid.Empty) throw new ValidationException([new ValidationFailure("id", "A nonempty resume id is required.")]);
    }

    private static long ParseVersion(string? version)
    {
        if (!long.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed < 1)
            throw new ValidationException([new ValidationFailure("version", "A positive Int64 version string is required.")]);
        return parsed;
    }

    private static ResumeResponse ToResponse(Resume resume) => new(resume.Id, resume.Version.ToString(CultureInfo.InvariantCulture), resume.Name, resume.IsDefault, resume.CurrentVersionId, resume.CurrentRevisionNumber.ToString(CultureInfo.InvariantCulture), resume.Text, resume.SourceFileName, resume.CreatedAt, resume.UpdatedAt, resume.VersionCreatedAt);
    private static ResumeSummaryResponse ToSummaryResponse(ResumeSummary resume) => new(resume.Id, resume.Version.ToString(CultureInfo.InvariantCulture), resume.Name, resume.IsDefault, resume.CurrentVersionId, resume.CurrentRevisionNumber.ToString(CultureInfo.InvariantCulture), resume.CreatedAt, resume.UpdatedAt);
}
