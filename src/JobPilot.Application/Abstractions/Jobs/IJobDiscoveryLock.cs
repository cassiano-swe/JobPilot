namespace JobPilot.Application.Abstractions.Jobs;

public interface IJobDiscoveryLock
{
    Task<IJobDiscoveryLease?> TryAcquireAsync(
        Guid owner,
        string provider,
        string source,
        CancellationToken cancellationToken);
}
