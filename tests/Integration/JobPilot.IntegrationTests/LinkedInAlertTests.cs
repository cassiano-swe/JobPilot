using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using JobPilot.Infrastructure.Jobs;
using JobPilot.Infrastructure.Persistence.Repositories;
using Npgsql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class LinkedInAlertTests
{
    private const string Alert = "Engineer\nhttps://www.linkedin.com/jobs/view/software-engineer-1234567890?trk=alert";

    [Fact]
    public async Task ManualTextImport_IsAuthenticatedIdempotentOwnerScopedAndReviewable()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        using (var anonymous = TextInput(Alert))
            Assert.Equal(HttpStatusCode.Unauthorized, (await scenario.Anonymous.PostAsync("/api/job-discovery/linkedin-alerts", anonymous)).StatusCode);

        using var firstInput = TextInput(Alert);
        var first = await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", firstInput);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstResult = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, firstResult.GetProperty("found").GetInt32());
        Assert.False(firstResult.GetProperty("duplicate").GetBoolean());

        using var repeatInput = TextInput(Alert);
        var repeat = await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", repeatInput);
        var repeatResult = await repeat.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(repeatResult.GetProperty("duplicate").GetBoolean());

        var jobs = await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs");
        var job = Assert.Single(jobs.EnumerateArray());
        Assert.Equal("manual", job.GetProperty("board").GetString());
        Assert.Equal("1234567890", job.GetProperty("externalId").GetString());
        Assert.Equal("1", job.GetProperty("version").GetString());
        Assert.Contains("trk=alert", job.GetProperty("metadata").GetProperty("linkedin.originalUrl").GetString());
        Assert.Empty((await scenario.Other.GetFromJsonAsync<JsonElement>("/api/jobs")).EnumerateArray());

        using var otherInput = TextInput(Alert);
        var other = await scenario.Other.PostAsync("/api/job-discovery/linkedin-alerts", otherInput);
        Assert.False((await other.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("duplicate").GetBoolean());
        Assert.Single((await scenario.Other.GetFromJsonAsync<JsonElement>("/api/jobs")).EnumerateArray());

        await using var imports = scenario.Source.CreateCommand("SELECT count(*), count(DISTINCT user_id) FROM linkedin_alert_imports");
        await using var reader = await imports.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(2, reader.GetInt64(0));
        Assert.Equal(2, reader.GetInt64(1));
    }

    [Fact]
    public async Task EmlImport_DecodesMetadataAndRejectsMalformedInputsSafely()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        using (var empty = new MultipartFormDataContent())
            await AssertProblemAsync(await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", empty), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        using (var noJobs = TextInput("No supported links"))
            await AssertProblemAsync(await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", noJobs), HttpStatusCode.UnprocessableEntity, "LINKEDIN_ALERT_NO_JOBS");
        using (var wrongFile = FileInput(Encoding.UTF8.GetBytes(Alert), "alert.pdf", "application/pdf"))
            await AssertProblemAsync(await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", wrongFile), HttpStatusCode.BadRequest, "INVALID_LINKEDIN_ALERT");
        using (var both = TextInput(Alert))
        {
            var file = new ByteArrayContent(Encoding.UTF8.GetBytes(Alert));
            file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
            both.Add(file, "file", "alert.txt");
            await AssertProblemAsync(await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", both), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        }

        const string eml = """
            Message-ID: <weekly@example.test>
            Subject: Weekly remote roles
            X-Unmapped-Field: preserve-me
            Content-Type: text/html; charset=utf-8

            <a href="https://www.linkedin.com/jobs/view/platform-engineer-9876543210?trk=email">Platform Engineer</a>
            """;
        using var valid = FileInput(Encoding.UTF8.GetBytes(eml), "weekly.eml", "message/rfc822; charset=utf-8");
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", valid)).StatusCode);
        var job = Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs")).EnumerateArray());
        Assert.Equal("Platform Engineer", job.GetProperty("title").GetString());
        Assert.Equal("Weekly remote roles", job.GetProperty("description").GetString());
        Assert.Equal("preserve-me", job.GetProperty("metadata").GetProperty("header.x-unmapped-field").GetString());
        Assert.Equal("weekly.eml", job.GetProperty("metadata").GetProperty("alert.sourceFileName").GetString());
    }

    [Fact]
    public async Task ConcurrentSameAlert_CreatesOneImportAndOnePosting()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var parser = new LinkedInAlertParser();
        var parsed = await parser.ParseAsync(new MemoryStream(Encoding.UTF8.GetBytes(Alert)), null, default);
        var repository = new LinkedInAlertRepository(scenario.Source);

        var results = await Task.WhenAll(
            repository.ImportAsync(TestJwt.UserId, parsed, default),
            repository.ImportAsync(TestJwt.UserId, parsed, default));

        Assert.Single(results, result => result is { Duplicate: false });
        Assert.Single(results, result => result is { Duplicate: true });
        await using var counts = scenario.Source.CreateCommand("SELECT (SELECT count(*) FROM linkedin_alert_imports), (SELECT count(*) FROM job_postings)");
        await using var reader = await counts.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(1, reader.GetInt64(0));
        Assert.Equal(1, reader.GetInt64(1));
    }

    [Fact]
    public async Task ImportFailure_RollsBackSourcePostingAndHistory()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        await using (var trigger = scenario.Source.CreateCommand("CREATE FUNCTION reject_alert_import() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'test rollback'; END $$; CREATE TRIGGER reject_alert_import AFTER INSERT ON linkedin_alert_imports FOR EACH ROW EXECUTE FUNCTION reject_alert_import();"))
            await trigger.ExecuteNonQueryAsync();
        var parsed = await new LinkedInAlertParser().ParseAsync(new MemoryStream(Encoding.UTF8.GetBytes(Alert)), null, default);

        await Assert.ThrowsAsync<PostgresException>(() => new LinkedInAlertRepository(scenario.Source).ImportAsync(TestJwt.UserId, parsed, default));

        await using var counts = scenario.Source.CreateCommand("SELECT (SELECT count(*) FROM linkedin_alert_imports), (SELECT count(*) FROM job_postings), (SELECT count(*) FROM job_sources WHERE provider = 'linkedin-alert')");
        await using var reader = await counts.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(0, reader.GetInt64(0));
        Assert.Equal(0, reader.GetInt64(1));
        Assert.Equal(0, reader.GetInt64(2));
    }

    [Fact]
    public async Task LaterAlert_NeverRevivesDeletedPostingOrSource()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        using (var first = TextInput(Alert))
            Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", first)).StatusCode);
        var job = Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs")).EnumerateArray());
        await using (var deletePosting = scenario.Source.CreateCommand("UPDATE job_postings SET deleted_at = now(), version = version + 1 WHERE id = @id"))
        {
            deletePosting.Parameters.AddWithValue("id", job.GetProperty("id").GetGuid());
            await deletePosting.ExecuteNonQueryAsync();
        }
        using (var later = TextInput("Changed title\nhttps://www.linkedin.com/jobs/view/1234567890"))
            Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", later)).StatusCode);
        Assert.Empty((await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs")).EnumerateArray());
        await using var retained = scenario.Source.CreateCommand("SELECT title, version, deleted_at IS NOT NULL FROM job_postings WHERE id = @id");
        retained.Parameters.AddWithValue("id", job.GetProperty("id").GetGuid());
        await using (var reader = await retained.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal("Engineer", reader.GetString(0));
            Assert.Equal(2, reader.GetInt64(1));
            Assert.True(reader.GetBoolean(2));
        }

        await using (var deleteSource = scenario.Source.CreateCommand("UPDATE job_sources SET deleted_at = now(), version = version + 1 WHERE user_id = @owner AND provider = 'linkedin-alert'"))
        {
            deleteSource.Parameters.AddWithValue("owner", TestJwt.UserId);
            await deleteSource.ExecuteNonQueryAsync();
        }
        using var afterSourceDeletion = TextInput("Another\nhttps://linkedin.com/jobs/view/7654321");
        await AssertProblemAsync(await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", afterSourceDeletion), HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND");
        await using var sourceCount = scenario.Source.CreateCommand("SELECT count(*) FROM job_sources WHERE user_id = @owner AND provider = 'linkedin-alert'");
        sourceCount.Parameters.AddWithValue("owner", TestJwt.UserId);
        Assert.Equal(1L, (long)(await sourceCount.ExecuteScalarAsync())!);
    }

    private static MultipartFormDataContent TextInput(string value)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(value, Encoding.UTF8), "text");
        return content;
    }

    private static MultipartFormDataContent FileInput(byte[] value, string fileName, string contentType)
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(value);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        content.Add(file, "file", fileName);
        return content;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(errorCode, problem.GetProperty("errorCode").GetString());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
    }
}
