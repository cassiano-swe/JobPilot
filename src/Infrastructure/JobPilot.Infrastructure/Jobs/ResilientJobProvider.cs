using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;

namespace JobPilot.Infrastructure.Jobs;

public sealed class ResilientJobProvider(
    IJobProvider provider,
    IExternalRequestGate requestGate,
    IJobRetryDelay retryDelay,
    TimeProvider timeProvider) : IJobProvider
{
    private const int MaximumAttempts = 3;
    public static readonly TimeSpan RetryTimeBudget = TimeSpan.FromSeconds(10);

    public IReadOnlyList<string> Boards => provider.Boards;

    public async Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken)
    {
        var started = timeProvider.GetTimestamp();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await requestGate.RunAsync(
                    token => provider.FetchAsync(board, token),
                    cancellationToken);
            }
            catch (JobProviderException exception) when (exception.IsTransient && attempt < MaximumAttempts)
            {
                var remaining = RetryTimeBudget - timeProvider.GetElapsedTime(started);
                if (remaining <= TimeSpan.Zero ||
                    !await retryDelay.WaitAsync(attempt, exception.RetryAfter, remaining, cancellationToken))
                    throw;
            }
        }
    }
}
