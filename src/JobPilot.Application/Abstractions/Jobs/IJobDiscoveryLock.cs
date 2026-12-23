namespace JobPilot.Application.Abstractions.Jobs;

public interface IJobDiscoveryLock
{
    Task<IJobDiscoveryLease?> TryAcquireAsync(
        Guid owner,
        string provider,
        string source,
        CancellationToken cancellationToken);

    Task<IJobDiscoveryLease?> TryAcquireScheduledAsync(Guid owner, string provider, string source, CancellationToken cancellationToken) =>
        TryAcquireAsync(owner, provider, source, cancellationToken);
}
