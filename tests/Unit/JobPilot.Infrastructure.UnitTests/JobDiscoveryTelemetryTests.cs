using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using JobPilot.Infrastructure.Jobs;
using Microsoft.Extensions.Logging;
using Xunit;

namespace JobPilot.Infrastructure.UnitTests;

public sealed class JobDiscoveryTelemetryTests
{
    [Theory]
    [InlineData("TraceIdentifier", "manual")]
    [InlineData("BackgroundJobId", "scheduled")]
    public async Task RetryLogs_IncludeCorrelationSourceAttemptAndSafeOutcome(string correlationField, string trigger)
    {
        var sink = new CaptureProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(sink).SetMinimumLevel(LogLevel.Information));
        var telemetry = new JobDiscoveryTelemetry(factory.CreateLogger<JobDiscoveryTelemetry>());
        var owner = Guid.NewGuid();
        using var correlation = factory.CreateLogger("correlation").BeginScope(new Dictionary<string, object> { [correlationField] = "correlation-123" });
        using var source = telemetry.BeginSource(owner, "board", trigger);
        var provider = new ResilientJobProvider(new RetryOnceProvider(), new ExternalRequestGate(), new NoDelay(), TimeProvider.System,
            factory.CreateLogger<ResilientJobProvider>());

        await provider.FetchAsync("board", default);
        telemetry.Record(owner, "board", trigger, new JobSourceDiscoveryResult(JobSourceDiscoveryStatus.LeaseLost, 0), TimeSpan.Zero);

        Assert.Equal(3, sink.Entries.Count);
        Assert.All(sink.Entries, entry =>
        {
            Assert.Equal("correlation-123", entry[correlationField]);
            Assert.Equal(owner, entry["OwnerId"]);
            Assert.Equal("board", entry["Source"]);
            Assert.Equal(trigger, entry["Trigger"]);
        });
        Assert.Equal(1, sink.Entries[0]["Attempt"]);
        Assert.Equal("transient", sink.Entries[0]["FailureCategory"]);
        Assert.Equal(2, sink.Entries[1]["Attempt"]);
        Assert.Equal("success", sink.Entries[1]["Outcome"]);
        Assert.Equal(JobSourceDiscoveryStatus.LeaseLost, sink.Entries[2]["Outcome"]);
        Assert.DoesNotContain("sensitive-marker", System.Text.Json.JsonSerializer.Serialize(sink.Entries), StringComparison.OrdinalIgnoreCase);
    }

    private sealed class RetryOnceProvider : IJobProvider
    {
        private int calls;
        public IReadOnlyList<string> Boards => ["board"];
        public Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken) =>
            ++calls == 1 ? Task.FromException<IReadOnlyList<ProviderJob>>(new JobProviderException(true)) :
                Task.FromResult<IReadOnlyList<ProviderJob>>([new("1", "Title", null, "sensitive-marker", null, null, null, "https://example.test/1", new string('A', 64))]);
    }

    private sealed class NoDelay : IJobRetryDelay
    {
        public Task<bool> WaitAsync(int retryNumber, TimeSpan? retryAfter, TimeSpan remainingBudget, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class CaptureProvider : ILoggerProvider, ISupportExternalScope
    {
        private IExternalScopeProvider scopes = new LoggerExternalScopeProvider();
        public List<Dictionary<string, object>> Entries { get; } = [];
        public ILogger CreateLogger(string categoryName) => new CaptureLogger(this);
        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => scopes = scopeProvider;
        public void Dispose() { }

        private sealed class CaptureLogger(CaptureProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => owner.scopes.Push(state);
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var values = new Dictionary<string, object>();
                static void Add(object? item, Dictionary<string, object> target)
                {
                    if (item is IEnumerable<KeyValuePair<string, object?>> pairs)
                        foreach (var pair in pairs) if (pair.Value is not null) target[pair.Key] = pair.Value;
                }
                owner.scopes.ForEachScope(Add, values);
                Add(state, values);
                owner.Entries.Add(values);
            }
        }
    }
}
