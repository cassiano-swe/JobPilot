using System.Text;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.Resumes;
using JobPilot.Infrastructure.Documents;
using Xunit;

namespace JobPilot.Infrastructure.UnitTests;

public sealed class PdfTextExtractorTests
{
    [Fact]
    public async Task ExtractAsync_ValidPdf_ReturnsText()
    {
        var text = await new PdfTextExtractor().ExtractAsync(new MemoryStream(CreatePdf("Resume text")), default);
        Assert.Contains("Resume text", text);
    }

    [Fact]
    public async Task ExtractAsync_MalformedOrOversizedPdf_IsRejected()
    {
        var extractor = new PdfTextExtractor();
        await Assert.ThrowsAsync<InvalidResumeDocumentException>(() => extractor.ExtractAsync(new MemoryStream("not pdf"u8.ToArray()), default));
        await Assert.ThrowsAsync<InvalidResumeDocumentException>(() => extractor.ExtractAsync(new MemoryStream(new byte[ResumeDocumentLimits.MaximumPdfBytes + 1]), default));
    }

    [Fact]
    public async Task ExtractAsync_PreCancelled_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PdfTextExtractor().ExtractAsync(new MemoryStream(CreatePdf("text")), cancellation.Token));
    }

    private static byte[] CreatePdf(string text)
    {
        var escaped = text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal);
        var stream = $"BT /F1 12 Tf 72 720 Td ({escaped}) Tj ET";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            $"<< /Length {Encoding.ASCII.GetByteCount(stream)} >>\nstream\n{stream}\nendstream"
        };
        var builder = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int> { 0 };
        for (var index = 0; index < objects.Length; index++)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(builder.ToString()));
            builder.Append(index + 1).Append(" 0 obj\n").Append(objects[index]).Append("\nendobj\n");
        }
        var xref = Encoding.ASCII.GetByteCount(builder.ToString());
        builder.Append("xref\n0 ").Append(objects.Length + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets.Skip(1)) builder.Append(offset.ToString("D10")).Append(" 00000 n \n");
        builder.Append("trailer\n<< /Size ").Append(objects.Length + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(builder.ToString());
    }
}
