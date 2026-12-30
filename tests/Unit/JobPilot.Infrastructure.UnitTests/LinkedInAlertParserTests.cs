using System.Text;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.Jobs.LinkedInAlerts;
using JobPilot.Application.UseCases.JobMatches;
using JobPilot.Infrastructure.Jobs;
using Xunit;

namespace JobPilot.Infrastructure.UnitTests;

public sealed class LinkedInAlertParserTests
{
    private readonly LinkedInAlertParser parser = new();

    [Fact]
    public async Task MultiJobAlert_LocalAndAmbiguousLabels_DoNotLeakIntoNormalizedEvidence()
    {
        const string body = """
            Developer
            Salary: USD 6000/month; Remote; US residents only
            https://linkedin.com/jobs/view/1234567
            Designer
            Salary: EUR 5000/year; Remote: maybe
            https://linkedin.com/jobs/view/7654321
            Analyst
            https://linkedin.com/jobs/view/7654322
            """;
        var jobs = (await ParseAsync(body)).Jobs;
        Assert.Equal(3, jobs.Count);
        Assert.Equal("LinkedIn job 1234567", jobs.Single(job => job.ExternalId == "1234567").Title);
        Assert.Equal("LinkedIn job 7654321", jobs.Single(job => job.ExternalId == "7654321").Title);
        Assert.Equal("LinkedIn job 7654322", jobs.Single(job => job.ExternalId == "7654322").Title);
        Assert.All(jobs, job =>
        {
            Assert.Null(job.Normalized);
            Assert.Null(job.Salary);
            Assert.Null(job.Remote);
            Assert.Null(job.PublishedAt);
            Assert.False(job.Metadata!.ContainsKey("linkedin.titleEvidence"));
        });
    }

    [Theory]
    [InlineData("<a href=\"https://linkedin.com/jobs/view/1234567\">Company: Developer</a>")]
    [InlineData("<a href=\"https://linkedin.com/jobs/view/1234567\" style=\"display:none\">Developer</a>")]
    [InlineData("<a href=\"https://linkedin.com/jobs/view/1234567\">Developer</a><a href=\"https://linkedin.com/jobs/view/1234567\">Designer</a>")]
    public async Task AmbiguousOrConflictingAnchors_DoNotProvideTitleEvidence(string body)
    {
        var job = Assert.Single((await ParseAsync(body)).Jobs);
        Assert.Equal("LinkedIn job 1234567", job.Title);
        Assert.Equal("untrusted-v2", job.Metadata!["linkedin.titleEvidence"]);
    }

    [Theory]
    [InlineData("<!-- <a href=\"https://linkedin.com/jobs/view/1234567\">Developer</a> -->")]
    [InlineData("<div hidden><a href=\"https://linkedin.com/jobs/view/1234567\">Developer</a></div>")]
    [InlineData("<script><a href=\"https://linkedin.com/jobs/view/1234567\">Developer</a></script>")]
    [InlineData("<template><a href=\"https://linkedin.com/jobs/view/1234567\">Developer</a></template>")]
    public async Task AnchorInUnverifiedContext_IsNotTitleEvidence(string body)
    {
        var job = Assert.Single((await ParseAsync(body)).Jobs);
        Assert.Equal("untrusted-v2", job.Metadata!["linkedin.titleEvidence"]);
        Assert.Equal("TITLE_UNCONFIRMED", EvaluateTitle(job));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Multipart_TitleEvidenceIsIndependentOfPartOrder_AndConflictCannotBeReversed(bool htmlFirst, bool conflict)
    {
        const string url = "https://linkedin.com/jobs/view/1234567";
        var plain = $"Content-Type: text/plain\n\n{url}?trk=plain";
        var html = $"Content-Type: text/html\n\n<a href=\"{url}?trk=html\">Developer</a>";
        var parts = htmlFirst ? new[] { html, plain } : new[] { plain, html };
        var sections = conflict ? parts.Concat([$"Content-Type: text/html\n\n<a href=\"{url}\">Designer</a>", html]) : parts;
        var body = "MIME-Version: 1.0\nContent-Type: multipart/alternative; boundary=jobs\n\n--jobs\n" +
            string.Join("\n--jobs\n", sections) + "\n--jobs--";
        var job = Assert.Single((await ParseAsync(body, "alert.eml")).Jobs);
        Assert.Equal(conflict ? "LinkedIn job 1234567" : "Developer", job.Title);
        Assert.Equal(conflict ? "untrusted-v2" : "anchor-text-v2", job.Metadata!["linkedin.titleEvidence"]);
        Assert.Equal(conflict ? "TITLE_UNCONFIRMED" : "TITLE_MATCH", EvaluateTitle(job));
        var reversed = htmlFirst ? new[] { plain, html } : new[] { html, plain };
        var reversedSections = conflict ? reversed.Concat([$"Content-Type: text/html\n\n<a href=\"{url}\">Designer</a>", html]) : reversed;
        var reversedBody = "MIME-Version: 1.0\nContent-Type: multipart/alternative; boundary=jobs\n\n--jobs\n" +
            string.Join("\n--jobs\n", reversedSections) + "\n--jobs--";
        var sameEvidence = Assert.Single((await ParseAsync(reversedBody, "alert.eml")).Jobs);
        Assert.Equal(job.ContentHash, sameEvidence.ContentHash);
    }

    private static string EvaluateTitle(JobPilot.Application.UseCases.Jobs.ProviderJob job)
    {
        var now = DateTimeOffset.UtcNow;
        var title = job.Metadata?.GetValueOrDefault("linkedin.titleEvidence") == "anchor-text-v2" ? job.Title : null;
        var result = new DeterministicJobFilter().Evaluate(new FilterProfile(["Developer"], [], null, false, null, null, null, 30),
            new FilterPosting(title, null, null, null, null, null, null, null, null, null), now);
        return result.Restrictions.Single(r => r.Criterion == "TargetTitles").Code;
    }

    [Fact]
    public async Task PlainText_ExtractsCanonicalJobWithoutFetching()
    {
        var alert = await ParseAsync("Senior Engineer\nhttps://www.linkedin.com/jobs/view/senior-engineer-1234567890?trackingId=secret");
        var job = Assert.Single(alert.Jobs);
        Assert.Equal("1234567890", job.ExternalId);
        Assert.Equal("LinkedIn job 1234567890", job.Title);
        Assert.Equal("https://www.linkedin.com/jobs/view/1234567890", job.Url);
        Assert.Equal(64, job.ContentHash.Length);
        Assert.Contains("trackingId=secret", job.Metadata!["linkedin.originalUrl"]);
    }

    [Fact]
    public async Task PlainText_BlankLinesBetweenJobs_RetainsBoth()
    {
        var alert = await ParseAsync("Senior .NET Developer\nhttps://www.linkedin.com/jobs/view/1234567890\n\nSoftware Architect\nhttps://www.linkedin.com/jobs/view/9876543210");
        Assert.Equal(2, alert.Jobs.Count);
        Assert.Contains(alert.Jobs, j => j.ExternalId == "1234567890");
        Assert.Contains(alert.Jobs, j => j.ExternalId == "9876543210");
    }

    [Fact]
    public async Task PlainTextHeaderLikeParagraph_RemainsPlainText()
    {
        var alert = await ParseAsync("Experience: ten years\nInvalid header-like text\n\nSenior Engineer\nhttps://www.linkedin.com/jobs/view/1234567890");

        Assert.Equal("1234567890", Assert.Single(alert.Jobs).ExternalId);
    }

    [Fact]
    public async Task PlainTextWithGenericDateHeader_RetainsBothJobs()
    {
        const string alert = """
            Senior .NET Developer
            Date: December 22, 2026
            https://www.linkedin.com/jobs/view/1234567890

            Software Architect
            https://www.linkedin.com/jobs/view/9876543210
            """;

        var parsed = await ParseAsync(alert);

        Assert.Equal(2, parsed.Jobs.Count);
        Assert.Contains(parsed.Jobs, job => job.ExternalId == "1234567890");
        Assert.Contains(parsed.Jobs, job => job.ExternalId == "9876543210");
    }

    [Theory]
    [InlineData("https://www.linkedin.com/example/jobs/view/1234567890")]
    [InlineData("https://www.linkedin.com/jobs/view/1234567890/extra")]
    public async Task NonDirectJobPaths_AreIgnored(string url)
    {
        Assert.Empty((await ParseAsync(url)).Jobs);
    }

    [Theory]
    [InlineData("https://www.linkedin.com/jobs/view/1234567890/")]
    [InlineData("https://www.linkedin.com/jobs/view/developer-1234567890?trk=test")]
    public async Task DirectJobPaths_AreCanonicalized(string url)
    {
        Assert.Equal("https://www.linkedin.com/jobs/view/1234567890", Assert.Single((await ParseAsync(url)).Jobs).Url);
    }

    [Theory]
    [InlineData("Content-Transfer-Encoding: gzip\nContent-Type: text/plain; charset=utf-8\n\nhello")]
    [InlineData("Content-Type: text/plain; charset=unsupported\n\nhello")]
    [InlineData("Content-Transfer-Encoding: quoted-printable\n\ninvalid=GG")]
    [InlineData("Content-Transfer-Encoding: quoted-printable\n\ninvalid=")]
    public async Task UnsupportedOrInvalidMimeEncoding_IsRejected(string text)
    {
        await Assert.ThrowsAsync<InvalidLinkedInAlertException>(() => ParseAsync(text));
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
        Assert.Equal("anchor-text-v2", job.Metadata!["linkedin.titleEvidence"]);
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
    public async Task TechnicalHeaderAfterMetadataLimit_IsStillValidated()
    {
        var headers = string.Join("\r\n", Enumerable.Range(0, LinkedInAlertLimits.MaximumHeaders)
            .Select(i => $"X-Test-{i}: value-{i}"));
        var eml = $"Subject: alert\r\n{headers}\r\nContent-Transfer-Encoding: gzip\r\n\r\nhttps://www.linkedin.com/jobs/view/1234567";

        await Assert.ThrowsAsync<InvalidLinkedInAlertException>(() => ParseAsync(eml, "alert.eml"));
    }

    [Fact]
    public async Task MultipartBoundarySequenceInsideContent_IsNotTreatedAsDelimiter()
    {
        const string eml = """
            MIME-Version: 1.0
            Content-Type: multipart/alternative; boundary="jobs"

            --jobs
            Content-Type: text/plain; charset=utf-8

            Engineer prefix--jobs suffix
            https://www.linkedin.com/jobs/view/1234567
            --jobs--
            epilogue
            """;

        var job = Assert.Single((await ParseAsync(eml, "alert.eml")).Jobs);

        Assert.Equal("1234567", job.ExternalId);
        Assert.Equal("LinkedIn job 1234567", job.Title);
    }

    [Theory]
    [InlineData("https://www.linkedin.com/jobs/view/1234567")]
    [InlineData("--jobs\nContent-Type: text/plain\n\nhttps://www.linkedin.com/jobs/view/1234567")]
    [InlineData("--jobs--")]
    public async Task MalformedMultipartStructure_IsRejectedWithoutPlainTextFallback(string body)
    {
        var eml = $"MIME-Version: 1.0\nContent-Type: multipart/alternative; boundary=jobs\n\n{body}";

        await Assert.ThrowsAsync<InvalidLinkedInAlertException>(() => ParseAsync(eml, "alert.eml"));
    }

    [Fact]
    public async Task IdentifiedMimeMessageWithMalformedHeader_IsRejectedWithoutPlainTextFallback()
    {
        const string eml = """
            MIME-Version: 1.0
            Content-Type: multipart/alternative; boundary=jobs
            Invalid header

            https://www.linkedin.com/jobs/view/1234567890
            """;

        await Assert.ThrowsAsync<InvalidLinkedInAlertException>(() => ParseAsync(eml, "alert.eml"));
    }

    [Theory]
    [InlineData("bad[boundary]")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task InvalidMultipartBoundary_IsRejected(string boundary)
    {
        var eml = $"MIME-Version: 1.0\nContent-Type: multipart/alternative; boundary=\"{boundary}\"\n\n--{boundary}\n\ntext\n--{boundary}--";

        await Assert.ThrowsAsync<InvalidLinkedInAlertException>(() => ParseAsync(eml, "alert.eml"));
    }

    [Fact]
    public async Task RawIso88591Body_IsDecodedUsingDeclaredCharset()
    {
        var headers = Encoding.ASCII.GetBytes("Content-Type: text/plain; charset=iso-8859-1\r\nContent-Transfer-Encoding: 8bit\r\n\r\n");
        var body = Encoding.Latin1.GetBytes("Engenheiro sênior\r\nhttps://www.linkedin.com/jobs/view/1234567");
        await using var stream = new MemoryStream([.. headers, .. body]);

        var alert = await parser.ParseAsync(stream, "alert.eml", default);

        Assert.Equal("LinkedIn job 1234567", Assert.Single(alert.Jobs).Title);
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

    [Fact]
    public async Task CancellationAfterRead_StopsProcessing()
    {
        using var cancellation = new CancellationTokenSource();
        await using var stream = new CancelAtEndStream(Encoding.UTF8.GetBytes("https://linkedin.com/jobs/view/1234567"), cancellation);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => parser.ParseAsync(stream, null, cancellation.Token));
    }

    private sealed class CancelAtEndStream(byte[] bytes, CancellationTokenSource cancellation) : MemoryStream(bytes)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var count = await base.ReadAsync(buffer, cancellationToken);
            if (count == 0) cancellation.Cancel();
            return count;
        }
    }

    private async Task<JobPilot.Application.UseCases.Jobs.LinkedInAlerts.ParsedLinkedInAlert> ParseAsync(string value, string? fileName = null) =>
        await parser.ParseAsync(new MemoryStream(Encoding.UTF8.GetBytes(value)), fileName, default);
}
