using JobPilot.Application.Abstractions.Jobs;

namespace JobPilot.Application.UseCases.Jobs;

public sealed class RunJobSourceDiscoveryHandler(
    IJobProvider provider,
    IJobRepository repository,
    IJobDiscoveryLock discoveryLock)
{
    private const string ProviderName = "greenhouse";

    public async Task<JobSourceDiscoveryResult> HandleAsync(
        Guid owner,
        string board,
        CancellationToken cancellationToken,
        bool scheduled = false)
    {
        try { return await HandleCoreAsync(owner, board, scheduled, cancellationToken); }
        catch (JobDiscoverySourceException) { return new(JobSourceDiscoveryStatus.InfrastructureFailed, 0); }
    }

    private async Task<JobSourceDiscoveryResult> HandleCoreAsync(
        Guid owner,
        string board,
        bool scheduled,
        CancellationToken cancellationToken)
    {
        await using var lease = scheduled
            ? await discoveryLock.TryAcquireScheduledAsync(owner, ProviderName, board, cancellationToken)
            : await discoveryLock.TryAcquireAsync(owner, ProviderName, board, cancellationToken);
        if (lease is null) return new(JobSourceDiscoveryStatus.Busy, 0);

        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            lease.ConnectionLost);
        var processingToken = linkedCancellation.Token;

        try
        {
            var attempt = await repository.BeginDiscoveryAsync(owner, board, processingToken);
            if (attempt is null) return new(JobSourceDiscoveryStatus.Inactive, 0);
            var jobs = await provider.FetchAsync(board, processingToken);
            processingToken.ThrowIfCancellationRequested();
            if (!await repository.ImportAsync(owner, board, attempt.Value, jobs, processingToken))
                return new(JobSourceDiscoveryStatus.Inactive, 0);
            return new(JobSourceDiscoveryStatus.Processed, jobs.Count);
        }
        catch (JobProviderException)
        {
            return new(JobSourceDiscoveryStatus.ProviderFailed, 0);
        }
        catch (OperationCanceledException) when (lease.ConnectionLost.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return new(JobSourceDiscoveryStatus.LeaseLost, 0);
        }
    }
}
