using System.Net;
using System.Text;
using JobPilot.Application.UseCases.Jobs;
using JobPilot.Infrastructure.Jobs;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace JobPilot.Infrastructure.UnitTests;

public sealed class GreenhouseJobProviderTests
{
    private const string Valid = """{"jobs":[{"id":123,"title":" Engineer ","absolute_url":"https://example.test/jobs/123","content":"Hello &amp; welcome"}]}""";

    [Fact]
    public async Task Fetch_ValidResponse_NormalizesAndKeepsUnknownMetadataNull()
    {
        var provider = Create(HttpStatusCode.OK, Valid);
        var job = Assert.Single(await provider.FetchAsync("example", default));
        Assert.Equal("123", job.ExternalId);
        Assert.Equal("Engineer", job.Title);
        Assert.Equal("Hello & welcome", job.Description);
        Assert.Null(job.Remote);
        Assert.Null(job.Company);
        Assert.Null(job.PublishedAt);
        Assert.Null(job.Salary);
        Assert.Equal(64, job.ContentHash.Length);
    }

    [Fact]
    public async Task Fetch_ExplicitJobFields_NormalizesWithoutInferringEligibilityFromOffice()
    {
        const string body = """{"jobs":[{"id":1,"title":"Developer","absolute_url":"https://example.test/1","location":{"name":"São Paulo"},"workplace_type":"remote","published_at":"2026-01-01T00:00:00Z","salary":{"min":5000,"max":7000,"currency":"usd","period":"month"}}]}""";
        var job = Assert.Single(await Create(HttpStatusCode.OK, body).FetchAsync("example", default));
        Assert.Equal("São Paulo", job.Normalized!.Location);
        Assert.Null(job.Normalized.HiringEligibility);
        Assert.True(job.Remote);
        Assert.Equal("USD", job.Normalized.SalaryCurrency);
        Assert.Equal(5000, job.Normalized.SalaryMin);
        Assert.Equal(7000, job.Normalized.SalaryMax);
        Assert.Null(job.Salary);
        Assert.NotNull(job.PublishedAt);
    }

    [Fact]
    public async Task Fetch_ChangesOnlyLocation_ChangesHash()
    {
        const string first = """{"jobs":[{"id":1,"title":"Developer","absolute_url":"https://example.test/1","location":{"name":"Brazil"}}]}""";
        var second = first.Replace("Brazil", "Canada", StringComparison.Ordinal);
        var one = Assert.Single(await Create(HttpStatusCode.OK, first).FetchAsync("example", default));
        var two = Assert.Single(await Create(HttpStatusCode.OK, second).FetchAsync("example", default));
        Assert.NotEqual(one.ContentHash, two.ContentHash);
    }

    [Fact]
    public async Task Fetch_ExplicitEligibilityAndMalformedSalary_RemainsConservative()
    {
        const string body = """{"jobs":[{"id":1,"title":"Developer","absolute_url":"https://example.test/1","workplace_type":"hybrid","published_at":"2026-01-01T00:00:00","salary":{"min":7000,"max":5000,"currency":"$","period":"week"},"hiring_eligibility":["US"],"hiring_eligibility_exclusive":true}]}""";
        var job = Assert.Single(await Create(HttpStatusCode.OK, body).FetchAsync("example", default));
        Assert.Null(job.Remote);
        Assert.Null(job.PublishedAt);
        Assert.True(job.Normalized!.PublishedAtObserved);
        Assert.Null(job.Normalized.SalaryCurrency);
        Assert.Null(job.Normalized.SalaryPeriod);
        Assert.Null(job.Normalized.SalaryMin);
        Assert.Equal(new[] { "US" }, job.Normalized.HiringEligibility);
        Assert.True(job.Normalized.HiringEligibilityExclusive);
    }

    [Fact]
    public async Task Fetch_InvalidExplicitEligibility_DoesNotPreservePriorEvidence()
    {
        const string body = """{"jobs":[{"id":1,"title":"Developer","absolute_url":"https://example.test/1","hiring_eligibility":["US",12],"published_at":"not-a-date","workplace_type":"remote","onsite_required":true}]}""";
        var job = Assert.Single(await Create(HttpStatusCode.OK, body).FetchAsync("example", default));
        Assert.True(job.Normalized!.EligibilityObserved);
        Assert.Null(job.Normalized.HiringEligibility);
        Assert.True(job.Normalized.PublishedAtObserved);
        Assert.Null(job.PublishedAt);
        Assert.True(job.Normalized.RemoteObserved);
        Assert.Null(job.Remote);
    }

    [Fact]
    public async Task Fetch_DuplicateConflictingJobFields_DoNotInventEvidence()
    {
        const string body = """{"jobs":[{"id":1,"title":"Developer","absolute_url":"https://example.test/1","workplace_type":"remote","workplace_type":"onsite","published_at":"2026-01-01T00:00:00Z","published_at":"2025-01-01T00:00:00Z","salary":{"amount":5000,"currency":"USD","currency":"EUR","period":"month"},"hiring_eligibility":["US"],"hiring_eligibility":["BR"]}]}""";
        var job = Assert.Single(await Create(HttpStatusCode.OK, body).FetchAsync("example", default));
        Assert.Null(job.Remote);
        Assert.Null(job.PublishedAt);
        Assert.Null(job.Normalized!.SalaryCurrency);
        Assert.Null(job.Normalized.HiringEligibility);
        Assert.True(job.Normalized.RemoteObserved);
        Assert.True(job.Normalized.PublishedAtObserved);
        Assert.True(job.Normalized.SalaryCurrencyObserved);
        Assert.True(job.Normalized.EligibilityObserved);
    }

    [Theory]
    [InlineData("remote", true, null)]
    [InlineData("onsite", false, null)]
    [InlineData("hybrid", true, false)]
    [InlineData("hybrid", false, null)]
    public async Task Fetch_ContradictoryOrConditionalModality_RemainsUnknown(string workplace, bool attendance, bool? expected)
    {
        var body = "{\"jobs\":[{\"id\":1,\"title\":\"Developer\",\"absolute_url\":\"https://example.test/1\",\"workplace_type\":\"" + workplace + "\",\"onsite_required\":" + attendance.ToString().ToLowerInvariant() + "}]}";
        var job = Assert.Single(await Create(HttpStatusCode.OK, body).FetchAsync("example", default));
        Assert.Equal(expected, job.Remote);
        Assert.True(job.Normalized!.RemoteObserved);
    }

    [Theory]
    [InlineData("US residents only", true)]
    [InlineData("US", false)]
    public async Task Fetch_Eligibility_OnlyExplicitRestrictionsAreExclusive(string label, bool expectedExclusive)
    {
        var body = "{\"jobs\":[{\"id\":1,\"title\":\"Developer\",\"absolute_url\":\"https://example.test/1\",\"hiring_eligibility\":[\"" + label + "\"]}]}";
        var job = Assert.Single(await Create(HttpStatusCode.OK, body).FetchAsync("example", default));
        Assert.Equal(new[] { "US" }, job.Normalized!.HiringEligibility);
        Assert.Equal(expectedExclusive, job.Normalized.HiringEligibilityExclusive == true);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.InternalServerError, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.Redirect, false)]
    public async Task Fetch_ProviderFailure_ReturnsSafeClassifiedException(HttpStatusCode status, bool transient)
    {
        var exception = await Assert.ThrowsAsync<JobProviderException>(() => Create(status, "sensitive").FetchAsync("example", default));
        Assert.DoesNotContain("sensitive", exception.Message);
        Assert.Equal(transient, exception.IsTransient);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"jobs\":[],\"jobs\":[]}")]
    [InlineData("{\"jobs\":[] , \"other\":")]
    [InlineData("{\"jobs\":[{\"id\":1}]}")]
    [InlineData("{\"jobs\":[{\"id\":1,\"id\":2,\"title\":\"a\",\"absolute_url\":\"https://example.test\"}]}")]
    [InlineData("{\"jobs\":[{\"id\":1,\"title\":\"a\",\"absolute_url\":\"http://example.test\"}]}")]
    [InlineData("{\"jobs\":[{\"id\":1,\"title\":\"a\",\"absolute_url\":\"https://example.test\",\"content\":42}]}")]
    [InlineData("{\"jobs\":[{\"id\":1,\"title\":\"a\",\"absolute_url\":\"https://example.test\",\"content\":\"\\u0000\"}]}")]
    public async Task Fetch_MalformedResponse_RejectsWholeResponse(string body)
    {
        await Assert.ThrowsAsync<JobProviderException>(() => Create(HttpStatusCode.OK, body).FetchAsync("example", default));
    }

    [Fact]
    public async Task Fetch_OversizedResponse_IsRejected()
    {
        await Assert.ThrowsAsync<JobProviderException>(() => Create(HttpStatusCode.OK, new string('x', 5 * 1024 * 1024 + 1)).FetchAsync("example", default));
    }

    [Fact]
    public async Task Fetch_Cancelled_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create(HttpStatusCode.OK, Valid).FetchAsync("example", cancellation.Token));
    }

    [Fact]
    public async Task Fetch_InFlightCancellation_StopsRequest()
    {
        var handler = new BlockingHandler();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Greenhouse:AuthorizedBoards:0"] = "example" }).Build();
        var provider = new GreenhouseJobProvider(new HttpClient(handler), configuration);
        using var cancellation = new CancellationTokenSource();
        var request = provider.FetchAsync("example", cancellation.Token);
        await handler.Started.Task;
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
    }

    [Fact]
    public async Task Fetch_UnconfiguredBoard_IsRejectedWithoutRequest()
    {
        await Assert.ThrowsAsync<JobProviderException>(() => Create(HttpStatusCode.OK, Valid).FetchAsync("other", default));
    }

    private static GreenhouseJobProvider Create(HttpStatusCode status, string body)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Greenhouse:AuthorizedBoards:0"] = "example" }).Build();
        return new GreenhouseJobProvider(new HttpClient(new FakeHandler(status, body)), configuration);
    }

    private sealed class FakeHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("boards-api.greenhouse.io", request.RequestUri!.Host);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private sealed class BlockingHandler : HttpMessageHandler
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException();
        }
    }
}
