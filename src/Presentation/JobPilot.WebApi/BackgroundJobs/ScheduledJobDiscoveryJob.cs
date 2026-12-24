using Hangfire;
using Hangfire.Server;
using JobPilot.Application.UseCases.Jobs;

namespace JobPilot.WebApi.BackgroundJobs;

public sealed class ScheduledJobDiscoveryJob(
    RunScheduledJobDiscoveryHandler handler,
    ILogger<ScheduledJobDiscoveryJob> logger)
{
    // Retain the original entrypoint for jobs persisted before this signature changed.
    [AutomaticRetry(Attempts = 0)]
    public Task RunAsync(CancellationToken cancellationToken) => RunAsync(null, cancellationToken);

    [AutomaticRetry(Attempts = 0)]
    public async Task RunAsync(PerformContext? context, CancellationToken cancellationToken)
    {
        using var scope = logger.BeginScope(new Dictionary<string, object>
        {
            ["BackgroundJobId"] = context?.BackgroundJob.Id ?? "unknown"
        });
        var started = TimeProvider.System.GetTimestamp();
        JobDiscoveryRunResult result;
        try { result = await handler.HandleAsync(cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            logger.LogError("Scheduled discovery failed due to an infrastructure error.");
            throw new InvalidOperationException("Scheduled discovery failed.");
        }
        logger.LogInformation(
            "Scheduled discovery completed in {ElapsedMilliseconds} ms: {Processed} processed, {Busy} busy, {Inactive} inactive, {Failed} failed, {Received} received.",
            TimeProvider.System.GetElapsedTime(started).TotalMilliseconds,
            result.Processed,
            result.Busy,
            result.Inactive,
            result.Failed,
            result.Received);
        if (result.Failed > 0 && result.Processed == 0)
            throw new InvalidOperationException("Scheduled discovery failed for all attempted sources.");
    }
}
