using System.Text;
using JobPilot.Application.Abstractions.Documents;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.Resumes;
using UglyToad.PdfPig;

namespace JobPilot.Infrastructure.Documents;

public sealed class PdfTextExtractor : IPdfTextExtractor
{
    private readonly SemaphoreSlim extractionSlots = new(2, 2);

    public async Task<string> ExtractAsync(Stream content, CancellationToken cancellationToken)
    {
        await extractionSlots.WaitAsync(cancellationToken);
        try
        {
            var bytes = await ReadBoundedAsync(content, cancellationToken);
            if (bytes.Length < 5 || !bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
                throw new InvalidResumeDocumentException();

            try
            {
                using var document = PdfDocument.Open(bytes);
                if (document.NumberOfPages > ResumeDocumentLimits.MaximumPages)
                    throw new InvalidResumeDocumentException($"PDF documents may contain at most {ResumeDocumentLimits.MaximumPages} pages.");

                var result = new StringBuilder();
                foreach (var page in document.GetPages())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var text = page.Text;
                    if (result.Length > 0 && text.Length > 0) result.AppendLine();
                    if (result.Length + text.Length > ResumeValidator.MaximumTextLength)
                        throw new InvalidResumeDocumentException($"Extracted text may contain at most {ResumeValidator.MaximumTextLength} characters.");
                    result.Append(text);
                }

                return result.ToString().Trim();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (InvalidResumeDocumentException)
            {
                throw;
            }
            catch (Exception)
            {
                throw new InvalidResumeDocumentException();
            }
        }
        finally
        {
            extractionSlots.Release();
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream content, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var read = await content.ReadAsync(chunk, cancellationToken);
            if (read == 0) break;
            if (buffer.Length + read > ResumeDocumentLimits.MaximumPdfBytes)
                throw new InvalidResumeDocumentException($"PDF documents may be at most {ResumeDocumentLimits.MaximumPdfBytes} bytes.");
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }
        return buffer.ToArray();
    }
}
