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
        Assert.Equal("1", createdJson.RootElement.GetProperty("currentRevisionNumber").GetString());
        Assert.False(createdJson.RootElement.GetProperty("isDefault").GetBoolean());
        Assert.Contains("Original resume text", createdJson.RootElement.GetProperty("text").GetString());

        var list = await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/resumes?limit=10&offset=0");
        Assert.Single(list.EnumerateArray());
        Assert.False(list[0].TryGetProperty("text", out _));
        Assert.Equal(HttpStatusCode.BadRequest, (await scenario.Owner.GetAsync("/api/resumes?limit=101")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Other.GetAsync($"/api/resumes/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Other.PutAsJsonAsync($"/api/resumes/{id}", new { version = "1", name = "Other", text = "Other" })).StatusCode);
        Assert.Empty((await scenario.Other.GetFromJsonAsync<JsonElement>("/api/resumes")).EnumerateArray());

        var metadata = await scenario.Owner.PutAsJsonAsync($"/api/resumes/{id}", new { version = "1", name = "Renamed resume", text = "Original resume text" });
        Assert.Equal(HttpStatusCode.OK, metadata.StatusCode);
        using var metadataJson = JsonDocument.Parse(await metadata.Content.ReadAsStringAsync());
        Assert.Equal("2", metadataJson.RootElement.GetProperty("version").GetString());
        Assert.Equal("1", metadataJson.RootElement.GetProperty("currentRevisionNumber").GetString());
        Assert.Equal(firstRevision, metadataJson.RootElement.GetProperty("currentVersionId").GetGuid());

        var noOp = await scenario.Owner.PutAsJsonAsync($"/api/resumes/{id}", new { version = "2", name = "  Renamed resume  ", text = "\r\nOriginal resume text\r\n" });
        Assert.Equal(HttpStatusCode.OK, noOp.StatusCode);
        using var noOpJson = JsonDocument.Parse(await noOp.Content.ReadAsStringAsync());
        Assert.Equal("2", noOpJson.RootElement.GetProperty("version").GetString());
        Assert.Equal(firstRevision, noOpJson.RootElement.GetProperty("currentVersionId").GetGuid());

        var corrected = await scenario.Owner.PutAsJsonAsync($"/api/resumes/{id}", new { version = "2", name = "Corrected resume", text = "Corrected truthful text" });
        Assert.Equal(HttpStatusCode.OK, corrected.StatusCode);
        using var correctedJson = JsonDocument.Parse(await corrected.Content.ReadAsStringAsync());
        Assert.Equal("3", correctedJson.RootElement.GetProperty("version").GetString());
        Assert.Equal("2", correctedJson.RootElement.GetProperty("currentRevisionNumber").GetString());
        Assert.Equal("Corrected truthful text", correctedJson.RootElement.GetProperty("text").GetString());
        Assert.NotEqual(firstRevision, correctedJson.RootElement.GetProperty("currentVersionId").GetGuid());
        Assert.Equal("resume.pdf", correctedJson.RootElement.GetProperty("sourceFileName").GetString());

        await AssertProblemAsync(await scenario.Owner.PutAsJsonAsync($"/api/resumes/{id}", new { version = "2", name = "Stale", text = "Stale" }), HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT");
        Assert.Equal(HttpStatusCode.BadRequest, (await scenario.Owner.PutAsJsonAsync($"/api/resumes/{id}", new { version = "3", name = " ", text = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Other.DeleteAsync($"/api/resumes/{id}?version=3")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await scenario.Owner.DeleteAsync($"/api/resumes/{id}?version=3")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Owner.GetAsync($"/api/resumes/{id}")).StatusCode);
        Assert.Empty((await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/resumes")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Owner.DeleteAsync($"/api/resumes/{id}?version=3")).StatusCode);

        await using var retained = scenario.Source.CreateCommand("SELECT r.version, r.deleted_at IS NOT NULL, array_agg(rv.version_number ORDER BY rv.version_number), array_agg(rv.extracted_text ORDER BY rv.version_number) FROM resumes r JOIN resume_versions rv ON rv.resume_id = r.id WHERE r.id = @id GROUP BY r.version, r.deleted_at");
        retained.Parameters.AddWithValue("id", id);
        await using var reader = await retained.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(4, reader.GetInt64(0));
        Assert.True(reader.GetBoolean(1));
        Assert.Equal([1L, 2L], reader.GetFieldValue<long[]>(2));
        Assert.Equal(["Original resume text", "Corrected truthful text"], reader.GetFieldValue<string[]>(3));
    }

    [Fact]
    public async Task MultipleOwners_PaginationAndIndependentMutationRemainIsolated()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var first = await CreateAsync(scenario.Owner, "First", "first text");
        var second = await CreateAsync(scenario.Owner, "Second", "second text");
        var other = await CreateAsync(scenario.Other, "Other", "other text");

        var firstPage = await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/resumes?limit=1&offset=0");
        var secondPage = await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/resumes?limit=1&offset=1");
        Assert.Equal(second.Id, firstPage[0].GetProperty("id").GetGuid());
        Assert.Equal(first.Id, secondPage[0].GetProperty("id").GetGuid());
        var otherList = await scenario.Other.GetFromJsonAsync<JsonElement>("/api/resumes");
        Assert.Single(otherList.EnumerateArray());
        Assert.Equal(other.Id, otherList[0].GetProperty("id").GetGuid());

        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PutAsJsonAsync($"/api/resumes/{first.Id}", new { version = "1", name = "First updated", text = "first updated" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await scenario.Owner.DeleteAsync($"/api/resumes/{second.Id}?version=1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Other.GetAsync($"/api/resumes/{first.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scenario.Other.GetAsync($"/api/resumes/{other.Id}")).StatusCode);
    }

    [Fact]
    public async Task DefaultSelection_SwitchClearOwnershipStaleAndDeletionAreVersioned()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var first = await CreateAsync(scenario.Owner, "First", "first");
        var second = await CreateAsync(scenario.Owner, "Second", "second");

        var selected = await scenario.Owner.PutAsJsonAsync($"/api/resumes/{first.Id}/default", new { version = "1", isDefault = true });
        Assert.Equal(HttpStatusCode.OK, selected.StatusCode);
        using (var json = JsonDocument.Parse(await selected.Content.ReadAsStringAsync()))
        {
            Assert.True(json.RootElement.GetProperty("isDefault").GetBoolean());
            Assert.Equal("2", json.RootElement.GetProperty("version").GetString());
            Assert.Equal("1", json.RootElement.GetProperty("currentRevisionNumber").GetString());
        }
        await AssertProblemAsync(await scenario.Owner.PutAsJsonAsync($"/api/resumes/{first.Id}/default", new { version = "2" }), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        await AssertProblemAsync(await scenario.Owner.PutAsJsonAsync($"/api/resumes/{first.Id}/default", new { version = "2", isDefault = (bool?)null }), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        var unchangedDefault = await scenario.Owner.GetFromJsonAsync<JsonElement>($"/api/resumes/{first.Id}");
        Assert.True(unchangedDefault.GetProperty("isDefault").GetBoolean());
        Assert.Equal("2", unchangedDefault.GetProperty("version").GetString());
        await AssertProblemAsync(await scenario.Other.PutAsJsonAsync($"/api/resumes/{first.Id}/default", new { version = "2", isDefault = false }), HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND");
        await AssertProblemAsync(await scenario.Owner.PutAsJsonAsync($"/api/resumes/{first.Id}/default", new { version = "1", isDefault = false }), HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT");

        var switched = await scenario.Owner.PutAsJsonAsync($"/api/resumes/{second.Id}/default", new { version = "1", isDefault = true });
        Assert.Equal(HttpStatusCode.OK, switched.StatusCode);
        var previous = await scenario.Owner.GetFromJsonAsync<JsonElement>($"/api/resumes/{first.Id}");
        Assert.False(previous.GetProperty("isDefault").GetBoolean());
        Assert.Equal("3", previous.GetProperty("version").GetString());

        var cleared = await scenario.Owner.PutAsJsonAsync($"/api/resumes/{second.Id}/default", new { version = "2", isDefault = false });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        using var clearedJson = JsonDocument.Parse(await cleared.Content.ReadAsStringAsync());
        Assert.False(clearedJson.RootElement.GetProperty("isDefault").GetBoolean());
        Assert.Equal("3", clearedJson.RootElement.GetProperty("version").GetString());
        var noOp = await scenario.Owner.PutAsJsonAsync($"/api/resumes/{second.Id}/default", new { version = "3", isDefault = false });
        using var noOpJson = JsonDocument.Parse(await noOp.Content.ReadAsStringAsync());
        Assert.Equal("3", noOpJson.RootElement.GetProperty("version").GetString());

        var reselected = await scenario.Owner.PutAsJsonAsync($"/api/resumes/{first.Id}/default", new { version = "3", isDefault = true });
        using var reselectedJson = JsonDocument.Parse(await reselected.Content.ReadAsStringAsync());
        Assert.Equal("4", reselectedJson.RootElement.GetProperty("version").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await scenario.Owner.DeleteAsync($"/api/resumes/{first.Id}?version=4")).StatusCode);
        var active = await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/resumes");
        Assert.DoesNotContain(active.EnumerateArray(), item => item.GetProperty("isDefault").GetBoolean());
    }

    private static async Task<(Guid Id, string Version)> CreateAsync(HttpClient client, string name, string text)
    {
        using var upload = ResumeApiScenario.Upload(TestPdf.Create(text), name: name);
        var response = await client.PostAsync("/api/resumes", upload);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (json.RootElement.GetProperty("id").GetGuid(), json.RootElement.GetProperty("version").GetString()!);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        Assert.Equal(status, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(errorCode, json.RootElement.GetProperty("errorCode").GetString());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("traceId").GetString()));
    }
}
