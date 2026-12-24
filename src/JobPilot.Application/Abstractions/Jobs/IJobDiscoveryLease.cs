namespace JobPilot.Application.Abstractions.Jobs;

public interface IJobDiscoveryLease : IAsyncDisposable
{
    CancellationToken ConnectionLost { get; }
}
