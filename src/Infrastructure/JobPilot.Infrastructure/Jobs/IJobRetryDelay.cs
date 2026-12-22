namespace JobPilot.Infrastructure.Jobs;

public interface IJobRetryDelay
{
    Task<bool> WaitAsync(int retryNumber, TimeSpan? retryAfter, TimeSpan remainingBudget, CancellationToken cancellationToken);
}
