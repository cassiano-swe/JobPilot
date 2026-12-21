using System.Text;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.Jobs.LinkedInAlerts;
using JobPilot.Infrastructure.Jobs;
using Xunit;

namespace JobPilot.Infrastructure.UnitTests;

public sealed class LinkedInAlertParserTests
{
    private readonly LinkedInAlertParser parser = new();

    [Fact]
    public async Task PlainText_ExtractsCanonicalJobWithoutFetching()
    {
        var alert = await ParseAsync("Senior Engineer\nhttps://www.linkedin.com/jobs/view/senior-engineer-1234567890?trackingId=secret");
        var job = Assert.Single(alert.Jobs);
        Assert.Equal("1234567890", job.ExternalId);
        Assert.Equal("Senior Engineer", job.Title);
        Assert.Equal("https://www.linkedin.com/jobs/view/1234567890", job.Url);
        Assert.Equal(64, job.ContentHash.Length);
        Assert.Contains("trackingId=secret", job.Metadata!["linkedin.originalUrl"]);
    }

    [Fact]
    public async Task MultipartEml_DecodesMimeAndRetainsUnknownHeaders()
    {
        const string eml = """
            Message-ID: <alert-1@example.test>
            Subject: New engineering roles
            X-Campaign: weekly-remote
            MIME-Version: 1.0
            Content-Type: multipart/alternative; boundary="jobs"

            --jobs
            Content-Type: text/plain; charset=utf-8

            See the HTML version.
            --jobs
            Content-Type: text/html; charset=utf-8
            Content-Transfer-Encoding: quoted-printable

            <a href=3D"https://www.linkedin.com/jobs/view/platform-engineer-9876543210?trk=3Dalert">Engenheiro 🚀</a>
            --jobs--
            """;
        var alert = await ParseAsync(eml, "alert.eml");
        Assert.Equal("<alert-1@example.test>", alert.MessageId);
        Assert.Equal("New engineering roles", alert.Subject);
        Assert.Equal("weekly-remote", alert.Metadata["header.x-campaign"]);
        Assert.Equal("alert.eml", alert.Metadata["alert.sourceFileName"]);
        var job = Assert.Single(alert.Jobs);
        Assert.Equal("9876543210", job.ExternalId);
        Assert.Equal("Engenheiro 🚀", job.Title);
        Assert.Equal("New engineering roles", job.Description);
    }

    [Fact]
    public async Task Base64Eml_DecodesTextPart()
    {
        var body = Convert.ToBase64String(Encoding.UTF8.GetBytes("Designer\nhttps://linkedin.com/jobs/view/1234567"));
        var alert = await ParseAsync($"Content-Type: text/plain; charset=utf-8\nContent-Transfer-Encoding: base64\n\n{body}");
        Assert.Equal("1234567", Assert.Single(alert.Jobs).ExternalId);
    }

    [Fact]
    public async Task HeaderLimit_FoldedDiscardedHeader_DoesNotFailOrAlterPreviousHeader()
    {
        var headers = string.Join("\r\n", Enumerable.Range(0, LinkedInAlertLimits.MaximumHeaders - 1)
            .Select(i => $"X-Test-{i}: value-{i}"));
        var eml = $"Subject: preserved\r\n{headers}\r\nX-Discarded: ignored\r\n continuation\r\n fake-header: discarded\r\n\r\nEngineer\r\nhttps://www.linkedin.com/jobs/view/1234567";

        var alert = await ParseAsync(eml, "alert.eml");

        Assert.Equal("preserved", alert.Subject);
        Assert.Equal("value-48", alert.Metadata["header.x-test-48"]);
        Assert.DoesNotContain("header.x-discarded", alert.Metadata.Keys);
        Assert.Equal("1234567", Assert.Single(alert.Jobs).ExternalId);
    }

    [Fact]
    public async Task NonLinkedInAndRedirectLinks_AreIgnored()
    {
        var alert = await ParseAsync("https://example.test/jobs/view/1234567\nhttps://lnkd.in/example");
        Assert.Empty(alert.Jobs);
    }

    [Fact]
    public async Task InvalidEncodingAndOversizedInput_AreRejected()
    {
        await Assert.ThrowsAsync<InvalidLinkedInAlertException>(() => parser.ParseAsync(new MemoryStream([0xff, 0xfe]), null, default));
        await Assert.ThrowsAsync<InvalidLinkedInAlertException>(() => parser.ParseAsync(new MemoryStream(new byte[LinkedInAlertLimits.MaximumBytes + 1]), null, default));
        await Assert.ThrowsAsync<InvalidLinkedInAlertException>(() => ParseAsync("Content-Type: text/plain\nContent-Transfer-Encoding: base64\n\nnot-base64!"));
    }

    [Fact]
    public async Task MoreThanMaximumDistinctJobs_IsRejected()
    {
        var links = string.Join('\n', Enumerable.Range(100000, LinkedInAlertLimits.MaximumJobs + 1)
            .Select(id => $"https://linkedin.com/jobs/view/{id}"));
        await Assert.ThrowsAsync<InvalidLinkedInAlertException>(() => ParseAsync(links));
    }

    [Fact]
    public async Task PreCancelledRead_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => parser.ParseAsync(new MemoryStream(Encoding.UTF8.GetBytes("text")), null, cancellation.Token));
    }

    private async Task<JobPilot.Application.UseCases.Jobs.LinkedInAlerts.ParsedLinkedInAlert> ParseAsync(string value, string? fileName = null) =>
        await parser.ParseAsync(new MemoryStream(Encoding.UTF8.GetBytes(value)), fileName, default);
}
