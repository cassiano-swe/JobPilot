namespace JobPilot.Application.Abstractions.Jobs;

public interface IJobDiscoveryOwnerRepository
{
    Task<IReadOnlyList<Guid>> ListActiveAsync(Guid? after, int limit, CancellationToken cancellationToken);
}
