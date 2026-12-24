namespace JobPilot.Infrastructure.Jobs;

public interface IExternalRequestGate
{
    Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken);
}
