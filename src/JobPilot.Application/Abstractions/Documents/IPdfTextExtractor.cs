namespace JobPilot.Application.Abstractions.Documents;

public interface IPdfTextExtractor
{
    Task<string> ExtractAsync(Stream content, CancellationToken cancellationToken);
}
