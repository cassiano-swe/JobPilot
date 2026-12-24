namespace JobPilot.Infrastructure.Jobs;

public sealed class JobRetryDelay : IJobRetryDelay
{
    public static readonly TimeSpan MaximumRetryAfter = TimeSpan.FromSeconds(5);

    public async Task<bool> WaitAsync(
        int retryNumber,
        TimeSpan? retryAfter,
        TimeSpan remainingBudget,
        CancellationToken cancellationToken)
    {
        if (retryAfter > MaximumRetryAfter) return false;
        var delay = retryAfter ?? TimeSpan.FromMilliseconds(
            (250 * (1 << (retryNumber - 1))) + Random.Shared.Next(0, 126));
        if (delay > remainingBudget) return false;
        await Task.Delay(delay, cancellationToken);
        return true;
    }
}
