using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using Microsoft.Extensions.Logging;

namespace JobPilot.Infrastructure.Jobs;

public sealed class JobDiscoveryTelemetry(ILogger<JobDiscoveryTelemetry> logger) : IJobDiscoveryTelemetry
{
    public IDisposable? BeginSource(Guid owner, string board, string trigger) =>
        logger.BeginScope(new Dictionary<string, object> { ["OwnerId"] = owner, ["Source"] = board, ["Trigger"] = trigger });

    public void Record(
        Guid owner,
        string board,
        string trigger,
        JobSourceDiscoveryResult result,
        TimeSpan elapsed)
    {
        logger.LogInformation(
            "Job discovery source completed for owner {OwnerId}, provider {Provider}, source {Source}, trigger {Trigger}, outcome {Outcome}, received {Received}, duration {ElapsedMilliseconds} ms.",
            owner,
            "greenhouse",
            board,
            trigger,
            result.Status,
            result.Received,
            elapsed.TotalMilliseconds);
    }
}
