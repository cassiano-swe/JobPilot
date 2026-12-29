using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using JobPilot.Infrastructure.Jobs;
using JobPilot.Infrastructure.Persistence.Repositories;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.Jobs;
using JobPilot.Application.UseCases.Jobs.LinkedInAlerts;
using Npgsql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class LinkedInAlertTests
{
    private const string Alert = "Engineer\nhttps://www.linkedin.com/jobs/view/software-engineer-1234567890?trk=alert";

    [Fact]
    public async Task Reimport_AbsentTitlePreservesEvidence_AndHiddenAnchorInvalidatesIt()
    {
        const string url = "https://linkedin.com/jobs/view/1234567";
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var profile = Guid.NewGuid(); var resume = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], false, 0, 30, true);
            """))
        {
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("profile", profile);
            seed.Parameters.AddWithValue("owner", TestJwt.UserId); await seed.ExecuteNonQueryAsync();
        }
        using (var first = TextInput($"<a href=\"{url}\">Developer</a>"))
            Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", first)).StatusCode);
        string hash;
        await using (var query = scenario.Source.CreateCommand("SELECT content_hash FROM job_postings WHERE external_id = '1234567'"))
            hash = (string)(await query.ExecuteScalarAsync())!;
        using (var plain = TextInput(url))
            Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", plain)).StatusCode);
        await using (var query = scenario.Source.CreateCommand("SELECT title, content_hash, version, metadata->>'linkedin.titleEvidence' FROM job_postings WHERE external_id = '1234567'"))
        await using (var row = await query.ExecuteReaderAsync())
        {
            Assert.True(await row.ReadAsync()); Assert.Equal("Developer", row.GetString(0)); Assert.Equal(hash, row.GetString(1));
            Assert.Equal(1, row.GetInt64(2)); Assert.Equal("anchor-text-v2", row.GetString(3));
        }
        var path = $"/api/search-profiles/{profile}/matches";
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync(path + "/refresh", null)).StatusCode);
        var match = Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>(path)).EnumerateArray());
        Assert.Contains(match.GetProperty("restrictions").EnumerateArray(), r => r.GetProperty("code").GetString() == "TITLE_MATCH");
        using (var hidden = TextInput($"<div hidden><a href=\"{url}\">Developer</a></div>"))
            Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", hidden)).StatusCode);
        await using (var query = scenario.Source.CreateCommand("SELECT title, content_hash, version, metadata->>'linkedin.titleEvidence' FROM job_postings WHERE external_id = '1234567'"))
        await using (var row = await query.ExecuteReaderAsync())
        {
            Assert.True(await row.ReadAsync()); Assert.Equal("LinkedIn job 1234567", row.GetString(0)); Assert.NotEqual(hash, row.GetString(1));
            Assert.Equal(2, row.GetInt64(2)); Assert.Equal("untrusted-v2", row.GetString(3));
        }
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync(path + "/refresh", null)).StatusCode);
        match = Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>(path)).EnumerateArray());
        Assert.Contains(match.GetProperty("restrictions").EnumerateArray(), r => r.GetProperty("code").GetString() == "TITLE_UNCONFIRMED");
    }

    [Fact]
    public async Task Refresh_AmbiguousLabelAndExplicitAnchor_OnlyAnchorConfirmsTitle()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var resume = Guid.NewGuid(); var profile = Guid.NewGuid();
        await using (var seed = scenario.Source.CreateCommand("""
            INSERT INTO resumes (id, user_id, name) VALUES (@resume, @owner, 'Resume');
            INSERT INTO search_profiles (id, user_id, resume_id, target_titles, remote_only, minimum_score, maximum_age_days, is_active)
                VALUES (@profile, @owner, @resume, ARRAY['Developer'], false, 0, 30, true);
            """))
        {
            seed.Parameters.AddWithValue("resume", resume); seed.Parameters.AddWithValue("profile", profile);
            seed.Parameters.AddWithValue("owner", TestJwt.UserId); await seed.ExecuteNonQueryAsync();
        }
        using (var input = TextInput("Company: Developer\nhttps://linkedin.com/jobs/view/1234567"))
            Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", input)).StatusCode);
        using (var input = TextInput("<a href=\"https://linkedin.com/jobs/view/7654321\">Developer</a>"))
            Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", input)).StatusCode);
        await using (var legacy = scenario.Source.CreateCommand("""
            INSERT INTO job_postings (id, user_id, source_id, external_id, title, description, url, content_hash)
            SELECT gen_random_uuid(), user_id, id, '8888888', 'Developer', '', 'https://www.linkedin.com/jobs/view/8888888', repeat('a',64)
            FROM job_sources WHERE user_id = @owner AND provider = 'linkedin-alert';
            """))
        {
            legacy.Parameters.AddWithValue("owner", TestJwt.UserId); await legacy.ExecuteNonQueryAsync();
        }
        var path = $"/api/search-profiles/{profile}/matches";
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync(path + "/refresh", null)).StatusCode);
        var matches = (await scenario.Owner.GetFromJsonAsync<JsonElement>(path)).EnumerateArray().ToArray();
        Assert.Equal(3, matches.Length);
        foreach (var match in matches)
        {
            var url = match.GetProperty("posting").GetProperty("url").GetString();
            var title = match.GetProperty("restrictions").EnumerateArray().Single(x => x.GetProperty("criterion").GetString() == "TargetTitles");
            Assert.Equal(url!.EndsWith("7654321", StringComparison.Ordinal) ? "TITLE_MATCH" : "TITLE_UNCONFIRMED", title.GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task MultiJobLabels_RemainUnknown_ReimportKeepsHashAndDoesNotRevive()
    {
        const string alert = """
            Developer
            Salary: USD 6000/month; Remote; US residents only
            https://linkedin.com/jobs/view/1234567
            Designer
            Salary: EUR 5000/year; Remote: maybe
            https://linkedin.com/jobs/view/7654321
            Analyst
            https://linkedin.com/jobs/view/7654322
            """;
        await using var scenario = await ResumeApiScenario.CreateAsync();
        using (var input = TextInput(alert))
            Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", input)).StatusCode);
        var hashes = new Dictionary<string, string>();
        await using (var command = scenario.Source.CreateCommand("SELECT external_id, content_hash, salary, salary_currency, remote, hiring_eligibility FROM job_postings ORDER BY external_id"))
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
            {
                hashes.Add(reader.GetString(0), reader.GetString(1));
                for (var i = 2; i < 6; i++) Assert.True(reader.IsDBNull(i));
            }
        Assert.Equal(3, hashes.Count);
        await using (var delete = scenario.Source.CreateCommand("UPDATE job_postings SET deleted_at = now(), version = version + 1 WHERE external_id = '1234567'"))
            await delete.ExecuteNonQueryAsync();
        using (var later = TextInput(alert + "\nUnrelated footer"))
            Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", later)).StatusCode);
        await using var verify = scenario.Source.CreateCommand("SELECT external_id, content_hash, version, deleted_at IS NOT NULL FROM job_postings ORDER BY external_id");
        await using var rows = await verify.ExecuteReaderAsync();
        var count = 0;
        while (await rows.ReadAsync())
        {
            count++;
            var id = rows.GetString(0);
            Assert.Equal(hashes[id], rows.GetString(1));
            Assert.Equal(id == "1234567" ? 2 : 1, rows.GetInt64(2));
            Assert.Equal(id == "1234567", rows.GetBoolean(3));
        }
        Assert.Equal(3, count);
    }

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
    public async Task EmlImport_RejectsMalformedMultipartAndAcceptsRawIso88591Body()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        const string malformedHeaders = """
            MIME-Version: 1.0
            Content-Type: multipart/alternative; boundary=jobs
            Invalid header

            https://www.linkedin.com/jobs/view/1234567890
            """;
        using (var input = FileInput(Encoding.ASCII.GetBytes(malformedHeaders), "malformed-headers.eml", "message/rfc822"))
            await AssertProblemAsync(await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", input), HttpStatusCode.BadRequest, "INVALID_LINKEDIN_ALERT");

        const string malformed = """
            MIME-Version: 1.0
            Content-Type: multipart/alternative; boundary=jobs

            --jobs
            Content-Type: text/plain

            https://www.linkedin.com/jobs/view/1234567
            """;
        using (var input = FileInput(Encoding.ASCII.GetBytes(malformed), "malformed.eml", "message/rfc822"))
            await AssertProblemAsync(await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", input), HttpStatusCode.BadRequest, "INVALID_LINKEDIN_ALERT");

        var headers = Encoding.ASCII.GetBytes("Content-Type: text/plain; charset=iso-8859-1\r\nContent-Transfer-Encoding: 8bit\r\n\r\n");
        var body = Encoding.Latin1.GetBytes("Engenheiro sênior\r\nhttps://www.linkedin.com/jobs/view/7654321");
        using (var input = FileInput([.. headers, .. body], "latin1.eml", "message/rfc822"))
            Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", input)).StatusCode);

        var job = Assert.Single((await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs")).EnumerateArray());
        Assert.Equal("LinkedIn job 7654321", job.GetProperty("title").GetString());
    }

    [Fact]
    public async Task MultiJobPlainText_ImportsBothJobs()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        using var input = TextInput("Senior .NET Developer\nDate: December 22, 2026\nhttps://www.linkedin.com/jobs/view/1234567890\n\nSoftware Architect\nhttps://www.linkedin.com/jobs/view/9876543210");
        var response = await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", input);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("found").GetInt32());
        Assert.Equal(2, (await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/jobs")).GetArrayLength());
    }

    [Fact]
    public async Task MultipartCardinality_RejectsDuplicatesAndEmptyTextWithFileWithoutPersistence()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        using (var duplicateText = TextInput(Alert))
        {
            duplicateText.Add(new StringContent(Alert), "text");
            await AssertProblemAsync(await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", duplicateText), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        }
        using (var duplicateFile = FileInput(Encoding.UTF8.GetBytes(Alert), "one.txt", "text/plain"))
        {
            duplicateFile.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(Alert)), "file", "two.txt");
            await AssertProblemAsync(await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", duplicateFile), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        }
        using (var emptyTextAndFile = FileInput(Encoding.UTF8.GetBytes(Alert), "one.txt", "text/plain"))
        {
            emptyTextAndFile.Add(new StringContent(""), "text");
            await AssertProblemAsync(await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", emptyTextAndFile), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        }
        await using var counts = scenario.Source.CreateCommand("SELECT (SELECT count(*) FROM linkedin_alert_imports), (SELECT count(*) FROM job_postings)");
        await using var reader = await counts.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(0, reader.GetInt64(0));
        Assert.Equal(0, reader.GetInt64(1));
    }

    [Fact]
    public async Task MetadataByteLimit_RejectsOversizedUnicodeWithoutPartialWrites()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var headers = string.Join("\n", Enumerable.Range(0, 48).Select(i => $"X-Field-{i}: {new string('é', 1200)}"));
        using var input = TextInput($"Subject: roles\n{headers}\n\n{Alert}");
        await AssertProblemAsync(await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", input), HttpStatusCode.BadRequest, "INVALID_LINKEDIN_ALERT");
        await using var counts = scenario.Source.CreateCommand("SELECT (SELECT count(*) FROM linkedin_alert_imports), (SELECT count(*) FROM job_postings), (SELECT count(*) FROM job_sources WHERE provider = 'linkedin-alert')");
        await using var reader = await counts.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(0, reader.GetInt64(0));
        Assert.Equal(0, reader.GetInt64(1));
        Assert.Equal(0, reader.GetInt64(2));
    }

    [Theory]
    [InlineData("Content-Transfer-Encoding: gzip\n\nignored")]
    [InlineData("Content-Transfer-Encoding: quoted-printable\n\ninvalid=XX")]
    [InlineData("Content-Type: text/plain; charset=unsupported\n\nignored")]
    public async Task InvalidMimeEncoding_ReturnsSafe400(string input)
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        using var form = TextInput(input);
        await AssertProblemAsync(await scenario.Owner.PostAsync("/api/job-discovery/linkedin-alerts", form), HttpStatusCode.BadRequest, "INVALID_LINKEDIN_ALERT");
    }

    [Fact]
    public async Task MetadataBound_UsesPostgresJsonbBytesForAlertAndPosting()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var repository = new LinkedInAlertRepository(scenario.Source);
        async Task<Dictionary<string, string>> BuildMetadata(int targetBytes)
        {
            var prefix = "é\\\"";
            await using var size = scenario.Source.CreateCommand("SELECT octet_length(CAST(@value AS jsonb)::text)");
            size.Parameters.AddWithValue("value", NpgsqlTypes.NpgsqlDbType.Jsonb, JsonSerializer.Serialize(new Dictionary<string, string> { ["x"] = prefix }));
            var initial = (int)(await size.ExecuteScalarAsync())!;
            return new() { ["x"] = prefix + new string('a', targetBytes - initial) };
        }
        var near = await BuildMetadata(100000);
        var tooLarge = await BuildMetadata(100001);
        var job = new ProviderJob("1234567", "Engineer", null, "", null, null, null, "https://linkedin.com/jobs/view/1234567", new string('a', 64), new Dictionary<string, string>());
        var valid = new ParsedLinkedInAlert(new string('b', 64), null, null, null, near, [job]);
        Assert.NotNull(await repository.ImportAsync(TestJwt.UserId, valid, default));
        var badAlert = valid with { ContentHash = new string('c', 64), Metadata = tooLarge };
        await Assert.ThrowsAsync<InvalidLinkedInAlertException>(() => repository.ImportAsync(TestJwt.UserId, badAlert, default));
        var badJob = valid with { ContentHash = new string('d', 64), Metadata = new Dictionary<string, string>(), Jobs = [job with { Metadata = tooLarge }] };
        await Assert.ThrowsAsync<InvalidLinkedInAlertException>(() => repository.ImportAsync(TestJwt.UserId, badJob, default));
        await using var count = scenario.Source.CreateCommand("SELECT count(*) FROM linkedin_alert_imports");
        Assert.Equal(1L, (long)(await count.ExecuteScalarAsync())!);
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
            Assert.Equal("LinkedIn job 1234567890", reader.GetString(0));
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
