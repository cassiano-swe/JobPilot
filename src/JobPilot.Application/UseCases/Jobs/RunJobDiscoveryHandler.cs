using JobPilot.Application.Abstractions.Jobs;

namespace JobPilot.Application.UseCases.Jobs;

public sealed class RunJobDiscoveryHandler(
    IJobProvider provider,
    RunJobSourceDiscoveryHandler sourceHandler,
    IJobDiscoveryTelemetry telemetry)
{
    public async Task<int> HandleAsync(Guid owner, CancellationToken cancellationToken)
    {
        var result = JobDiscoveryRunResult.Empty;
        foreach (var board in provider.Boards)
        {
            using var scope = telemetry.BeginSource(owner, board, "manual");
            var started = TimeProvider.System.GetTimestamp();
            var sourceResult = await sourceHandler.HandleAsync(owner, board, cancellationToken);
            telemetry.Record(owner, board, "manual", sourceResult, TimeProvider.System.GetElapsedTime(started));
            result = result.Add(sourceResult);
        }

        if (result.Failed > 0) throw new JobProviderException();
        return result.Received;
    }
}
