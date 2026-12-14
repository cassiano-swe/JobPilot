using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JobPilot.Application.UseCases.Resumes;
using Npgsql;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class ResumeTests
{
    [Fact]
    public async Task AnonymousAndInvalidDocuments_AreRejectedSafely()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await scenario.Anonymous.GetAsync("/api/resumes")).StatusCode);

        using var malformed = ResumeApiScenario.Upload("not a pdf"u8.ToArray());
        var malformedResponse = await scenario.Owner.PostAsync("/api/resumes", malformed);
        await AssertProblemAsync(malformedResponse, HttpStatusCode.BadRequest, "INVALID_RESUME_DOCUMENT");

        using var wrongType = ResumeApiScenario.Upload(TestPdf.Create("text"), "text/plain");
        await AssertProblemAsync(await scenario.Owner.PostAsync("/api/resumes", wrongType), HttpStatusCode.BadRequest, "INVALID_RESUME_DOCUMENT");

        using var noText = ResumeApiScenario.Upload(TestPdf.Create(string.Empty));
        await AssertProblemAsync(await scenario.Owner.PostAsync("/api/resumes", noText), HttpStatusCode.UnprocessableEntity, "RESUME_TEXT_REQUIRED");

        using var oversized = ResumeApiScenario.Upload(new byte[ResumeDocumentLimits.MaximumPdfBytes + 1]);
        var oversizedResponse = await scenario.Owner.PostAsync("/api/resumes", oversized);
        Assert.Contains(oversizedResponse.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.RequestEntityTooLarge });
    }

    [Fact]
    public async Task OwnerCrud_CorrectsTextVersionsSoftDeletesAndRetainsHistory()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        using var upload = ResumeApiScenario.Upload(TestPdf.Create("Original resume text"));
        var created = await scenario.Owner.PostAsync("/api/resumes", upload);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = createdJson.RootElement.GetProperty("id").GetGuid();
        var firstRevision = createdJson.RootElement.GetProperty("currentVersionId").GetGuid();
        Assert.Equal("1", createdJson.RootElement.GetProperty("version").GetString());
        Assert.Contains("Original resume text", createdJson.RootElement.GetProperty("text").GetString());

        var list = await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/resumes?limit=10&offset=0");
        Assert.Single(list.EnumerateArray());
        Assert.False(list[0].TryGetProperty("text", out _));
        Assert.Equal(HttpStatusCode.BadRequest, (await scenario.Owner.GetAsync("/api/resumes?limit=101")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Other.GetAsync($"/api/resumes/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Other.PutAsJsonAsync($"/api/resumes/{id}", new { version = "1", name = "Other", text = "Other" })).StatusCode);
        Assert.Empty((await scenario.Other.GetFromJsonAsync<JsonElement>("/api/resumes")).EnumerateArray());

        var corrected = await scenario.Owner.PutAsJsonAsync($"/api/resumes/{id}", new { version = "1", name = "Corrected resume", text = "Corrected truthful text" });
        Assert.Equal(HttpStatusCode.OK, corrected.StatusCode);
        using var correctedJson = JsonDocument.Parse(await corrected.Content.ReadAsStringAsync());
        Assert.Equal("2", correctedJson.RootElement.GetProperty("version").GetString());
        Assert.Equal("Corrected truthful text", correctedJson.RootElement.GetProperty("text").GetString());
        Assert.NotEqual(firstRevision, correctedJson.RootElement.GetProperty("currentVersionId").GetGuid());
        Assert.Equal("resume.pdf", correctedJson.RootElement.GetProperty("sourceFileName").GetString());

        await AssertProblemAsync(await scenario.Owner.PutAsJsonAsync($"/api/resumes/{id}", new { version = "1", name = "Stale", text = "Stale" }), HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT");
        Assert.Equal(HttpStatusCode.BadRequest, (await scenario.Owner.PutAsJsonAsync($"/api/resumes/{id}", new { version = "2", name = " ", text = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Other.DeleteAsync($"/api/resumes/{id}?version=2")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await scenario.Owner.DeleteAsync($"/api/resumes/{id}?version=2")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Owner.GetAsync($"/api/resumes/{id}")).StatusCode);
        Assert.Empty((await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/resumes")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Owner.DeleteAsync($"/api/resumes/{id}?version=2")).StatusCode);

        await using var retained = scenario.Source.CreateCommand("SELECT r.version, r.deleted_at IS NOT NULL, count(rv.id) FROM resumes r JOIN resume_versions rv ON rv.resume_id = r.id WHERE r.id = @id GROUP BY r.version, r.deleted_at");
        retained.Parameters.AddWithValue("id", id);
        await using var reader = await retained.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(3, reader.GetInt64(0));
        Assert.True(reader.GetBoolean(1));
        Assert.Equal(2, reader.GetInt64(2));
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        Assert.Equal(status, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(errorCode, json.RootElement.GetProperty("errorCode").GetString());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("traceId").GetString()));
    }
}
