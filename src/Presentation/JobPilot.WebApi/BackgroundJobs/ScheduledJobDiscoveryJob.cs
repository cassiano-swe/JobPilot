using Hangfire;
using JobPilot.Application.UseCases.Jobs;

namespace JobPilot.WebApi.BackgroundJobs;

public sealed class ScheduledJobDiscoveryJob(
    RunScheduledJobDiscoveryHandler handler,
    ILogger<ScheduledJobDiscoveryJob> logger)
{
    [AutomaticRetry(Attempts = 0)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var started = TimeProvider.System.GetTimestamp();
        var result = await handler.HandleAsync(cancellationToken);
        logger.LogInformation(
            "Scheduled discovery completed in {ElapsedMilliseconds} ms: {Processed} processed, {Busy} busy, {Inactive} inactive, {Failed} failed, {Received} received.",
            TimeProvider.System.GetElapsedTime(started).TotalMilliseconds,
            result.Processed,
            result.Busy,
            result.Inactive,
            result.Failed,
            result.Received);
    }
}
