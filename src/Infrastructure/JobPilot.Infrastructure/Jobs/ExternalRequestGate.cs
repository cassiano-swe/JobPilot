namespace JobPilot.Infrastructure.Jobs;

public sealed class ExternalRequestGate : IExternalRequestGate, IDisposable
{
    private readonly SemaphoreSlim gate = new(2, 2);

    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await operation(cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose() => gate.Dispose();
}
