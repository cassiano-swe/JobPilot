using JobPilot.Application.Abstractions.Jobs;

namespace JobPilot.Application.UseCases.Jobs;

public sealed class RunScheduledJobDiscoveryHandler(
    IJobProvider provider,
    IJobDiscoveryOwnerRepository owners,
    RunJobSourceDiscoveryHandler sourceHandler,
    IJobDiscoveryTelemetry telemetry)
{
    private const int PageSize = 100;

    public async Task<JobDiscoveryRunResult> HandleAsync(CancellationToken cancellationToken)
    {
        var result = JobDiscoveryRunResult.Empty;
        Guid? after = null;

        while (true)
        {
            var page = await owners.ListActiveAsync(after, PageSize, cancellationToken);
            foreach (var owner in page)
                foreach (var board in provider.Boards)
                {
                    using var scope = telemetry.BeginSource(owner, board, "scheduled");
                    var started = TimeProvider.System.GetTimestamp();
                    var sourceResult = await sourceHandler.HandleAsync(owner, board, cancellationToken, scheduled: true);
                    telemetry.Record(owner, board, "scheduled", sourceResult, TimeProvider.System.GetElapsedTime(started));
                    result = result.Add(sourceResult);
                }

            if (page.Count < PageSize) return result;
            after = page[^1];
        }
    }
}
