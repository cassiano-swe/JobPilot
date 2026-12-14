using FluentValidation;
using FluentValidation.Results;
using JobPilot.Application.Abstractions.Documents;
using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;

namespace JobPilot.Application.UseCases.Resumes.Create;

public sealed class CreateResumeHandler(IPdfTextExtractor extractor, IResumeRepository repository, ResumeValidator validator)
{
    public async Task<Resume> HandleAsync(Guid owner, string? name, string? sourceFileName, Stream content, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sourceFileName) || sourceFileName.Length > 255)
            throw new ValidationException([new ValidationFailure("file", "A source file name of at most 255 characters is required.")]);

        await validator.ValidateMetadataAndThrowAsync(name, cancellationToken);

        var text = await extractor.ExtractAsync(content, cancellationToken);
        if (string.IsNullOrWhiteSpace(text)) throw new ResumeTextRequiredException();

        var input = new ResumeInput(ResumeNormalizer.NormalizeName(name!), ResumeNormalizer.NormalizeText(text));
        await validator.ValidateAndThrowAsync(input, cancellationToken);
        return await repository.CreateAsync(owner, input, sourceFileName, cancellationToken);
    }
}
