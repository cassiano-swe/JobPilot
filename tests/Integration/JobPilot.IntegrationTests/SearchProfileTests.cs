using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace JobPilot.IntegrationTests;

public sealed class SearchProfileTests
{
    [Theory]
    [InlineData("remoteOnly", false)]
    [InlineData("remoteOnly", true)]
    [InlineData("minimumScore", false)]
    [InlineData("minimumScore", true)]
    public async Task CreateAndUpdate_MissingOrNullRequiredCriteria_RejectWithoutMutation(string field, bool explicitNull)
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var resume = await CreateResumeAsync(scenario.Owner, "Primary");
        var create = JsonSerializer.SerializeToNode(Request(resume.Id))!.AsObject();
        if (explicitNull) create[field] = null;
        else create.Remove(field);

        await AssertProblemAsync(await scenario.Owner.PostAsJsonAsync("/api/search-profiles", create), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        Assert.Empty((await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/search-profiles")).EnumerateArray());

        var profile = await CreateProfileAsync(scenario.Owner, resume.Id, "Original", true);
        var update = JsonSerializer.SerializeToNode(Update("1", resume.Id, "Changed"))!.AsObject();
        if (explicitNull) update[field] = null;
        else update.Remove(field);

        await AssertProblemAsync(await scenario.Owner.PutAsJsonAsync($"/api/search-profiles/{profile.Id}", update), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        var after = await scenario.Owner.GetFromJsonAsync<JsonElement>($"/api/search-profiles/{profile.Id}");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(profile.Json.GetRawText()), JsonNode.Parse(after.GetRawText())));
    }

    [Fact]
    public async Task CreateAndUpdate_ExplicitFalseAndZero_AreAccepted()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var resume = await CreateResumeAsync(scenario.Owner, "Primary");
        var create = JsonSerializer.SerializeToNode(Request(resume.Id))!.AsObject();
        create["remoteOnly"] = false;
        create["minimumScore"] = 0;
        var created = await scenario.Owner.PostAsJsonAsync("/api/search-profiles", create);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var profile = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(profile.GetProperty("remoteOnly").GetBoolean());
        Assert.Equal(0, profile.GetProperty("minimumScore").GetInt32());

        var update = JsonSerializer.SerializeToNode(Update("1", resume.Id, "Changed"))!.AsObject();
        update["remoteOnly"] = false;
        update["minimumScore"] = 0;
        var updated = await scenario.Owner.PutAsJsonAsync($"/api/search-profiles/{profile.GetProperty("id").GetGuid()}", update);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var result = await updated.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(result.GetProperty("remoteOnly").GetBoolean());
        Assert.Equal(0, result.GetProperty("minimumScore").GetInt32());
        Assert.Equal("Changed", result.GetProperty("targetTitles")[0].GetString());
    }

    [Fact]
    public async Task CrudValidationOwnershipPaginationAndConcurrency_AreEnforced()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await scenario.Anonymous.GetAsync("/api/search-profiles")).StatusCode);
        var resume = await CreateResumeAsync(scenario.Owner, "Primary");
        var otherResume = await CreateResumeAsync(scenario.Other, "Other");

        await AssertProblemAsync(await scenario.Owner.PostAsJsonAsync("/api/search-profiles", Request(Guid.Empty)), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        await AssertProblemAsync(await scenario.Owner.PostAsJsonAsync("/api/search-profiles", Request(otherResume.Id)), HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND");
        await AssertProblemAsync(await scenario.Owner.PostAsJsonAsync("/api/search-profiles", Request(resume.Id, isActive: null)), HttpStatusCode.BadRequest, "VALIDATION_ERROR");

        var first = await CreateProfileAsync(scenario.Owner, resume.Id, " Engineer ", true);
        var second = await CreateProfileAsync(scenario.Owner, resume.Id, "Architect", false);
        Assert.Equal("Engineer", first.Json.GetProperty("targetTitles")[0].GetString());
        Assert.Equal("USD", first.Json.GetProperty("salaryCurrency").GetString());
        Assert.Equal("year", first.Json.GetProperty("salaryPeriod").GetString());
        Assert.Equal("1", first.Json.GetProperty("version").GetString());
        Assert.Empty((await scenario.Other.GetFromJsonAsync<JsonElement>("/api/search-profiles")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Other.GetAsync($"/api/search-profiles/{first.Id}")).StatusCode);

        var page = await scenario.Owner.GetFromJsonAsync<JsonElement>("/api/search-profiles?limit=1&offset=0");
        Assert.Single(page.EnumerateArray());
        Assert.Equal(second.Id, page[0].GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.BadRequest, (await scenario.Owner.GetAsync("/api/search-profiles?limit=101")).StatusCode);

        var updated = await scenario.Owner.PutAsJsonAsync($"/api/search-profiles/{first.Id}", Update("1", resume.Id, "Platform Engineer"));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var updatedJson = JsonDocument.Parse(await updated.Content.ReadAsStringAsync());
        Assert.Equal("2", updatedJson.RootElement.GetProperty("version").GetString());
        Assert.Equal("Platform Engineer", updatedJson.RootElement.GetProperty("targetTitles")[0].GetString());

        await AssertProblemAsync(await scenario.Owner.PutAsJsonAsync($"/api/search-profiles/{first.Id}", Update("1", resume.Id, "Stale")), HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT");
        await AssertProblemAsync(await scenario.Owner.PutAsJsonAsync($"/api/search-profiles/{first.Id}", Update("2", otherResume.Id, "Leaked")), HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND");
        var unchanged = await scenario.Owner.GetFromJsonAsync<JsonElement>($"/api/search-profiles/{first.Id}");
        Assert.Equal("2", unchanged.GetProperty("version").GetString());
        Assert.Equal(resume.Id, unchanged.GetProperty("resumeId").GetGuid());

        var deactivated = await scenario.Owner.PutAsJsonAsync($"/api/search-profiles/{first.Id}/active", new { version = "2", isActive = false });
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        using var deactivatedJson = JsonDocument.Parse(await deactivated.Content.ReadAsStringAsync());
        Assert.Equal("3", deactivatedJson.RootElement.GetProperty("version").GetString());
        Assert.False(deactivatedJson.RootElement.GetProperty("isActive").GetBoolean());
        var noOp = await scenario.Owner.PutAsJsonAsync($"/api/search-profiles/{first.Id}/active", new { version = "3", isActive = false });
        using var noOpJson = JsonDocument.Parse(await noOp.Content.ReadAsStringAsync());
        Assert.Equal("3", noOpJson.RootElement.GetProperty("version").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await scenario.Owner.DeleteAsync($"/api/search-profiles/{first.Id}?version=3")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Owner.GetAsync($"/api/search-profiles/{first.Id}")).StatusCode);
        await using var retained = scenario.Source.CreateCommand("SELECT version, is_active, deleted_at IS NOT NULL, resume_id FROM search_profiles WHERE id = @id");
        retained.Parameters.AddWithValue("id", first.Id);
        await using var reader = await retained.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(4, reader.GetInt64(0));
        Assert.False(reader.GetBoolean(1));
        Assert.True(reader.GetBoolean(2));
        Assert.Equal(resume.Id, reader.GetGuid(3));
    }

    [Fact]
    public async Task ResumeDeletion_DeactivatesSharedProfilesRetainsAssociationsAndNeverSubstitutesDefault()
    {
        await using var scenario = await ResumeApiScenario.CreateAsync();
        var linkedResume = await CreateResumeAsync(scenario.Owner, "Linked");
        var defaultResume = await CreateResumeAsync(scenario.Owner, "Default");
        Assert.Equal(HttpStatusCode.OK, (await scenario.Owner.PutAsJsonAsync($"/api/resumes/{defaultResume.Id}/default", new { version = "1", isDefault = true })).StatusCode);
        var first = await CreateProfileAsync(scenario.Owner, linkedResume.Id, "Engineer", true);
        var second = await CreateProfileAsync(scenario.Owner, linkedResume.Id, "Architect", true);

        Assert.Equal(HttpStatusCode.NoContent, (await scenario.Owner.DeleteAsync($"/api/resumes/{linkedResume.Id}?version=1")).StatusCode);
        var firstAfter = await scenario.Owner.GetFromJsonAsync<JsonElement>($"/api/search-profiles/{first.Id}");
        var secondAfter = await scenario.Owner.GetFromJsonAsync<JsonElement>($"/api/search-profiles/{second.Id}");
        Assert.False(firstAfter.GetProperty("isActive").GetBoolean());
        Assert.False(secondAfter.GetProperty("isActive").GetBoolean());
        Assert.Equal("2", firstAfter.GetProperty("version").GetString());
        Assert.Equal("2", secondAfter.GetProperty("version").GetString());
        Assert.Equal(linkedResume.Id, firstAfter.GetProperty("resumeId").GetGuid());
        Assert.NotEqual(defaultResume.Id, firstAfter.GetProperty("resumeId").GetGuid());

        await AssertProblemAsync(await scenario.Owner.PutAsJsonAsync($"/api/search-profiles/{first.Id}/active", new { version = "2", isActive = true }), HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND");
        await AssertProblemAsync(await scenario.Owner.PostAsJsonAsync("/api/search-profiles", Request(linkedResume.Id)), HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND");

        var reassigned = await scenario.Owner.PutAsJsonAsync($"/api/search-profiles/{first.Id}", Update("2", defaultResume.Id, "Engineer"));
        Assert.Equal(HttpStatusCode.OK, reassigned.StatusCode);
        var activated = await scenario.Owner.PutAsJsonAsync($"/api/search-profiles/{first.Id}/active", new { version = "3", isActive = true });
        Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
        using var activatedJson = JsonDocument.Parse(await activated.Content.ReadAsStringAsync());
        Assert.True(activatedJson.RootElement.GetProperty("isActive").GetBoolean());
        Assert.Equal(defaultResume.Id, activatedJson.RootElement.GetProperty("resumeId").GetGuid());
    }

    private static object Request(Guid resumeId, string title = "Engineer", bool? isActive = true) => new
    {
        resumeId,
        targetTitles = new[] { title },
        requiredSkills = new[] { "C#" },
        location = " Brazil ",
        remoteOnly = true,
        minimumSalary = 100000m,
        salaryCurrency = "usd",
        salaryPeriod = "YEAR",
        minimumScore = 70,
        maximumAgeDays = 30,
        isActive
    };

    private static object Update(string version, Guid resumeId, string title) => new
    {
        version,
        resumeId,
        targetTitles = new[] { title },
        requiredSkills = new[] { "C#" },
        location = "Brazil",
        remoteOnly = true,
        minimumSalary = 100000m,
        salaryCurrency = "USD",
        salaryPeriod = "year",
        minimumScore = 70,
        maximumAgeDays = 30
    };

    private static async Task<(Guid Id, JsonElement Json)> CreateProfileAsync(HttpClient client, Guid resumeId, string title, bool isActive)
    {
        var response = await client.PostAsJsonAsync("/api/search-profiles", Request(resumeId, title, isActive));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (json.RootElement.GetProperty("id").GetGuid(), json.RootElement.Clone());
    }

    private static async Task<(Guid Id, string Version)> CreateResumeAsync(HttpClient client, string name)
    {
        using var upload = ResumeApiScenario.Upload(TestPdf.Create(name + " text"), name: name);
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
