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
        var infrastructureFailed = false;
        foreach (var board in provider.Boards)
        {
            using var scope = telemetry.BeginSource(owner, board, "manual");
            var started = TimeProvider.System.GetTimestamp();
            var sourceResult = await sourceHandler.HandleAsync(owner, board, cancellationToken);
            infrastructureFailed |= sourceResult.Status is JobSourceDiscoveryStatus.InfrastructureFailed or JobSourceDiscoveryStatus.LeaseLost;
            telemetry.Record(owner, board, "manual", sourceResult, TimeProvider.System.GetElapsedTime(started));
            result = result.Add(sourceResult);
        }

        if (infrastructureFailed) throw new JobDiscoverySourceException();
        if (result.Failed > 0) throw new JobProviderException();
        return result.Received;
    }
}
